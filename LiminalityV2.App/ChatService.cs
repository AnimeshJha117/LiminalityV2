using System.Collections.Concurrent;
using System.Net;
using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Network;
using LiminalityV2.Storage;
using System.Net.Sockets;

namespace LiminalityV2.App;

public sealed class ChatService : IAsyncDisposable
{
    public const int MaxTextLength = 10_000;

    private readonly Identity _identity;
    private readonly MessageStore _messages;
    private readonly ContactStore _contacts;
    private readonly TcpMessageListener _listener;
    private readonly TimeSpan _retryInterval;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();
    private readonly object _sendLock = new();
    private Task? _retryLoop;
    private bool _started;
    private static readonly TimeSpan SyncCooldown = TimeSpan.FromSeconds(30);
    private readonly SyncService _sync;
    private readonly bool _autoSync;
    private readonly TimeSpan _syncInterval;
    private readonly ConcurrentDictionary<string, int> _syncCount = new();   // syncs running now, per contact
    private readonly ConcurrentDictionary<string, DateTime> _lastSync = new();
    private readonly ConcurrentDictionary<string, byte> _syncClaims = new(); // one attempt at a time per contact
    private readonly ConcurrentDictionary<string, bool> _hadHistory = new(); // per contact, set when a sync starts
    private Task? _syncLoop;

    // Both fire on background threads. Keep handlers light, and hop to the UI thread.
    public event Action<string>? SyncStarted;        // contactId
    public event Action<string, int>? SyncFinished;  // contactId, messages recovered

    // Raised on a background thread. The UI must switch to its own thread.
    public event Action<Message>? MessageReceived;
    public event Action<Message>? NewMessage;

    public string UserId => _identity.UserId;
    public int ListenPort => _listener.Port;

    private readonly RelayEndpoint? _relay;
    private readonly RelayClient? _relayClient;

    public bool RelayConnected => _relayClient?.IsConnected ?? false;
    public bool HasRelay => _relay is not null;

    public ChatService(Identity identity, MessageStore messages, ContactStore contacts, int listenPort, IPAddress? bindAddress = null, TimeSpan? retryInterval = null, RelayEndpoint? relay = null, bool autoSync = true, TimeSpan? syncInterval = null)
    {
        _relay = relay;
        _autoSync = autoSync;
        _syncInterval = syncInterval ?? TimeSpan.FromMinutes(5);
        _identity = identity;
        _messages = messages;
        _contacts = contacts;
        _retryInterval = retryInterval ?? TimeSpan.FromSeconds(30);

        var inbox = new NotifyingInbox(messages, OnLiveReceived);
        var receiver = new MessageReceiver(identity.UserId, new MessageSignatureVerifier(), inbox);
        _listener = new TcpMessageListener(identity, receiver, contacts, listenPort, bindAddress);
        _listener.PeerAuthenticated += OnPeerAuthenticated;
        _sync = new SyncService(identity.UserId, new NotifyingSyncStore(messages, identity.UserId, OnRestored), new MessageSignatureVerifier());
        _sync.Started += OnSyncStarted;
        _sync.Finished += OnSyncFinished;
        _listener.Sync = _sync;
        if (relay is not null)
            _relayClient = new RelayClient(identity, relay, _listener.HandleStreamAsync);
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _listener.Start();
        _relayClient?.Start();
        _retryLoop = RetryLoopAsync(_cts.Token);

        // Deliver anything that queued up while the app was closed.
        if (_autoSync) _syncLoop = SyncLoopAsync(_cts.Token);

        // Catch up with everyone: restore anything missing, then deliver what queued up.
        foreach (var contact in _contacts.GetAll())
            _ = CatchUpAsync(contact.UserId, _cts.Token);
    }

    public bool AddContact(string userId, string displayName, string? host = null, int? port = null)
    {
        var added = _contacts.Add(new Contact(userId, displayName, host, port, DateTimeOffset.UtcNow));
        if (added && (host is not null || _relay is not null))
            _ = CatchUpAsync(userId.ToLowerInvariant(), _cts.Token);
        
        return added;
    }
    
    public List<Contact> GetContacts() => _contacts.GetAll();
    public bool RenameContact(string contactId, string displayName) => _contacts.UpdateName(contactId, displayName);

    public List<Message> GetConversation(string contactId) => _messages.GetConversation(_identity.UserId, contactId.ToLowerInvariant());

    // Saves the message first, then tries to deliver in the background.
    // Returns immediately, so the UI never freezes when the peer is offline.
    public Message Send(string contactId, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Message is empty.", nameof(text));
        if (text.Length > MaxTextLength)
            throw new ArgumentException($"Message is longer than {MaxTextLength} characters.", nameof(text));

        var contact = _contacts.Get(contactId) ?? throw new InvalidOperationException("Unknown contact.");
        
        if (IsSyncing(contact.UserId))
            throw new InvalidOperationException("Syncing messages. Please try again in a moment.");

        Message message;
        lock (_sendLock) // two sends at once must not get the same sequence number
        {
            var sequence = _messages.GetLastSequence(_identity.UserId, contact.UserId) + 1;
            message = MessageSigner.Create(_identity, contact.UserId, sequence, text);
            if (!_messages.Add(message, DeliveryStatus.Pending))
                throw new InvalidOperationException("Message could not be saved.");
        }

        _ = FlushQuietlyAsync(contact.UserId, _cts.Token);
        return message;
    }

    public HashSet<Guid> GetUndeliveredIds(string contactId) => _messages.GetUnacknowledged(_identity.UserId, contactId.ToLowerInvariant()).Select(m => m.Id).ToHashSet();
    
    // Tries to deliver everything still queued for this contact. Returns how many arrived.
    public async Task<int> FlushAsync(string contactId, CancellationToken ct = default)
    {
        var contact = _contacts.Get(contactId);
        if (contact is null) return 0;

        var transport = BuildTransport(contact);
        if (transport is null) return 0; // no address and no relay

        var gate = _gates.GetOrAdd(contact.UserId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            return await new Outbox(_messages, transport, RenumberForConflict).FlushAsync(_identity.UserId, contact.UserId, ct);
        }
        finally
        {
            gate.Release();
        }
    }
    
    private void RenumberForConflict(string senderId, string recipientId, long peerLastSequence)
    {
        lock (_sendLock)
        {
            var pending = _messages.GetUnacknowledged(senderId, recipientId);
            if (pending.Count == 0) return;

            var nextSeq = Math.Max(_messages.GetLastSequence(senderId, recipientId), peerLastSequence) + 1;
            var updated = new List<Message>(pending.Count);
            foreach (var message in pending)
                updated.Add(MessageSigner.Resign(_identity, message, nextSeq++));

            _messages.ReplaceSequences(updated);
        }
    }
    
    // Direct first, then the relay.
    private IMessageTransport? BuildTransport(Contact contact)
    {
        var routes = new List<IMessageTransport>();

        if (contact.Host is not null && contact.Port is not null)
            routes.Add(new TcpMessageTransport(_identity, contact.UserId, contact.Host, contact.Port.Value, _relay is null ? null : TimeSpan.FromSeconds(3)));

        if (_relay is not null)
            routes.Add(new RelayMessageTransport(_identity, contact.UserId, _relay.Host, _relay.Port));

        return routes.Count switch
        {
            0 => null,
            1 => routes[0],
            _ => new FallbackMessageTransport(routes.ToArray())
        };
    }

        public bool IsSyncing(string contactId) =>
        _syncCount.TryGetValue(contactId.ToLowerInvariant(), out var count) && count > 0;

    // Starts a sync with one contact. False means it didn't happen: unreachable,
    // already in progress, or one just finished.
    public async Task<bool> SyncAsync(string contactId, CancellationToken ct = default)
    {
        var contact = _contacts.Get(contactId);
        if (contact is null) return false;

        if (_lastSync.TryGetValue(contact.UserId, out var last) && DateTime.UtcNow - last < SyncCooldown)
            return false;
        if (!_syncClaims.TryAdd(contact.UserId, 0)) return false;

        try
        {
            using var client = await OpenConnectionAsync(contact, ct);
            if (client is null) return false;

            using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
            window.CancelAfter(TimeSpan.FromMinutes(2));

            using var channel = await SecureChannel.ConnectAsync(
                client.GetStream(), _identity, contact.UserId, window.Token);
            await _sync.RunAsInitiatorAsync(channel, window.Token);
            return true;
        }
        finally
        {
            _syncClaims.TryRemove(contact.UserId, out _);
        }
    }

    // Direct first, then the relay, the same order as for messages.
    private async Task<TcpClient?> OpenConnectionAsync(Contact contact, CancellationToken ct)
    {
        if (contact.Host is not null && contact.Port is not null)
        {
            var direct = await PeerConnector.OpenDirectAsync(contact.Host, contact.Port.Value,
                TimeSpan.FromSeconds(_relay is null ? 10 : 3), ct);
            if (direct is not null) return direct;
        }

        return _relay is null
            ? null
            : await PeerConnector.OpenViaRelayAsync(_relay, contact.UserId, TimeSpan.FromSeconds(20), ct);
    }

    // Sync first, so anything we lost is restored before queued messages go out.
    private async Task CatchUpAsync(string contactId, CancellationToken ct)
    {
        if (_autoSync) await SyncQuietlyAsync(contactId, ct);
        await FlushQuietlyAsync(contactId, ct);
    }

    private async Task SyncQuietlyAsync(string contactId, CancellationToken ct)
    {
        try
        {
            await SyncAsync(contactId, ct);
        }
        catch (Exception)
        {
            // Offline, dropped or refused: we'll try again at the next interval.
        }
    }

    private async Task SyncLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(_syncInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                await Task.WhenAll(_contacts.GetAll().Select(c => SyncQuietlyAsync(c.UserId, ct)));
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    private void OnSyncStarted(string peerId)
    {
        _hadHistory[peerId] = _messages.GetSequenceRanges(peerId, _identity.UserId).Count > 0;
        _syncCount.AddOrUpdate(peerId, 1, (_, count) => count + 1);
        try { SyncStarted?.Invoke(peerId); } catch (Exception) { }
    }

    private void OnSyncFinished(string peerId, int recovered, bool succeeded)
    {
        _syncCount.AddOrUpdate(peerId, 0, (_, count) => Math.Max(0, count - 1));
        _lastSync[peerId] = DateTime.UtcNow;
        try { SyncFinished?.Invoke(peerId, recovered); } catch (Exception) { }
    }
    
    private async Task RetryLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(_retryInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                await Task.WhenAll(_contacts.GetAll().Select(c => FlushQuietlyAsync(c.UserId, ct)));
        }
        catch (OperationCanceledException)
        { /*shutting down*/ }
    }

    private async Task FlushQuietlyAsync(string contactId, CancellationToken ct)
    {
        try
        {
            await FlushAsync(contactId, ct);
        }
        catch (Exception)
        {
            // The message stays queued and the retry loop will try again.
        }
    }

    private void OnReceived(Message message)
    {
        try { MessageReceived?.Invoke(message); }
        catch (Exception) { /* a faulty UI handler must not break receiving */ }
    }
    
    private void OnLiveReceived(Message message)
    {
        OnReceived(message);
        RaiseNewMessage(message);
    }

    // Restored by sync: the window always hears about it (so it can refresh), but it only counts as news when we already had history with this contact.
    private void OnRestored(Message message)
    {
        OnReceived(message);
        if (_hadHistory.TryGetValue(message.SenderId, out var hadHistory) && hadHistory)
            RaiseNewMessage(message);
    }

    private void RaiseNewMessage(Message message)
    {
        try { NewMessage?.Invoke(message); }
        catch (Exception) { /* a faulty handler must not break receiving */ }
    }
    
    private void OnPeerAuthenticated(string peerId)
    {
        try { _ = FlushQuietlyAsync(peerId, _cts.Token); }
        catch (ObjectDisposedException) { /* shutting down */ }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_relayClient is not null) await _relayClient.DisposeAsync();
        await _listener.DisposeAsync();
        if (_retryLoop is not null) await _retryLoop;
        if (_syncLoop is not null) await _syncLoop;
        _cts.Dispose();
    }
    
    private sealed class NotifyingInbox : IMessageInbox
    {
        private readonly IMessageInbox _inner;
        private readonly Action<Message> _onAdded;
        public long GetLastSequence(string senderId, string recipientId) => _inner.GetLastSequence(senderId, recipientId);

        public NotifyingInbox(IMessageInbox inner, Action<Message> onAdded)
        {
            _inner = inner;
            _onAdded = onAdded;
        }

        public bool Contains(Guid id) => _inner.Contains(id);

        public bool Add(Message message, DeliveryStatus status)
        {
            var added = _inner.Add(message, status);
            if (added) _onAdded(message);
            return added;
        }
    }
    
    // Wraps the store used by sync, so messages restored from a peer are announced
    // the same way as messages that arrive live.
    private sealed class NotifyingSyncStore : ISyncStore
    {
        private readonly ISyncStore _inner;
        private readonly string _myId;
        private readonly Action<Message> _onReceived;
        public long GetLastSequence(string senderId, string recipientId) => _inner.GetLastSequence(senderId, recipientId);

        public NotifyingSyncStore(ISyncStore inner, string myId, Action<Message> onReceived)
        {
            _inner = inner;
            _myId = myId;
            _onReceived = onReceived;
        }

        public bool Contains(Guid id) => _inner.Contains(id);

        public bool Add(Message message, DeliveryStatus status)
        {
            var added = _inner.Add(message, status);
            // Only messages addressed to us: restoring our own sent messages isn't news.
            if (added && message.RecipientId == _myId) _onReceived(message);
            return added;
        }

        public List<SequenceRange> GetSequenceRanges(string senderId, string recipientId) => _inner.GetSequenceRanges(senderId, recipientId);

        public List<Message> GetMessagesInRanges(string senderId, string recipientId, IReadOnlyList<SequenceRange> ranges, int limit) => _inner.GetMessagesInRanges(senderId, recipientId, ranges, limit);
    }
}