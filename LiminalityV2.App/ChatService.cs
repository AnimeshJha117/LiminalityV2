using System.Collections.Concurrent;
using System.Net;
using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Network;
using LiminalityV2.Storage;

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

    // Raised on a background thread. The UI must switch to its own thread.
    public event Action<Message>? MessageReceived;

    public string UserId => _identity.UserId;
    public int ListenPort => _listener.Port;

    private readonly RelayEndpoint? _relay;
    private readonly RelayClient? _relayClient;

    public bool RelayConnected => _relayClient?.IsConnected ?? false;
    public bool HasRelay => _relay is not null;

    public ChatService(Identity identity, MessageStore messages, ContactStore contacts, int listenPort, IPAddress? bindAddress = null, TimeSpan? retryInterval = null, RelayEndpoint? relay = null)
    {
        _relay = relay;
        _identity = identity;
        _messages = messages;
        _contacts = contacts;
        _retryInterval = retryInterval ?? TimeSpan.FromSeconds(15);

        var inbox = new NotifyingInbox(messages, OnReceived);
        var receiver = new MessageReceiver(identity.UserId, new MessageSignatureVerifier(), inbox);
        _listener = new TcpMessageListener(identity, receiver, contacts, listenPort, bindAddress);
        _listener.PeerAuthenticated += OnPeerAuthenticated;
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
        foreach (var contact in _contacts.GetAll()) _ = FlushQuietlyAsync(contact.UserId, _cts.Token);
    }

    public bool AddContact(string userId, string displayName, string? host = null, int? port = null)
    {
        var added = _contacts.Add(new Contact(userId, displayName, host, port, DateTimeOffset.UtcNow));
        if (added && (host is not null || _relay is not null))
            _ = FlushQuietlyAsync(userId.ToLowerInvariant(), _cts.Token);
        
        return added;
    }
    
    public List<Contact> GetContacts() => _contacts.GetAll();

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
            return await new Outbox(_messages, transport).FlushAsync(_identity.UserId, contact.UserId, ct);
        }
        finally
        {
            gate.Release();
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
        _cts.Dispose();
    }
    
    private sealed class NotifyingInbox : IMessageInbox
    {
        private readonly IMessageInbox _inner;
        private readonly Action<Message> _onAdded;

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
}