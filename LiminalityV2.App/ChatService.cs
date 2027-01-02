using System.Collections.Concurrent;
using System.Net;
using LiminalityV2.Core;
using LiminalityV2.Crypto;
using LiminalityV2.Network;
using LiminalityV2.Storage;
using System.Net.Sockets;
using System.Diagnostics;
using System.Security.Cryptography;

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
    
    // --- Files ---
    private readonly FileStore? _files;
    private readonly FileTransferService? _fileTransfers;
    private readonly SemaphoreSlim _downloadSlots = new(2, 2); // at most two downloads at once
    private readonly ConcurrentDictionary<string, Lazy<Task<FileTransferStatus>>> _running = new();
    private readonly ConcurrentDictionary<string, FileTransferStatus> _transfers = new();
    private readonly ConcurrentDictionary<string, DateTime> _nextAttempt = new(); // automatic retries wait for this

    // Files up to this size download automatically. Larger ones wait for the user.
    public long AutoDownloadLimit { get; set; } = 8L * 1024 * 1024;
    public const long MaxSourceImageSize = 256L * 1024 * 1024;
    private readonly IImageOptimizer? _imageOptimizer;

    // Raised on a background thread when a download starts, progresses, finishes or fails.
    public event Action<FileTransferStatus>? FileTransferChanged;
    private readonly AvatarStore? _avatars;

    // (userId, localImagePathOrNull) — raised on background thread only when an avatar actually changes.
    public event Action<string, string?>? AvatarChanged;

    public ChatService(Identity identity, MessageStore messages, ContactStore contacts, int listenPort, IPAddress? bindAddress = null, TimeSpan? retryInterval = null, RelayEndpoint? relay = null, bool autoSync = true, TimeSpan? syncInterval = null, FileStore? files = null, IImageOptimizer? imageOptimizer = null, AvatarStore? avatars = null)
    {
        _relay = relay;
        _autoSync = autoSync;
        _syncInterval = syncInterval ?? TimeSpan.FromMinutes(5);
        _identity = identity;
        _messages = messages;
        _contacts = contacts;
        _retryInterval = retryInterval ?? TimeSpan.FromSeconds(30);
        _imageOptimizer = imageOptimizer;

        var inbox = new NotifyingInbox(messages, OnLiveReceived);
        var receiver = new MessageReceiver(identity.UserId, new MessageSignatureVerifier(), inbox);
        _listener = new TcpMessageListener(identity, receiver, contacts, listenPort, bindAddress);
        _listener.PeerAuthenticated += OnPeerAuthenticated;
        _sync = new SyncService(identity.UserId, new NotifyingSyncStore(messages, identity.UserId, OnRestored), new MessageSignatureVerifier());
        _sync.Started += OnSyncStarted;
        _sync.Finished += OnSyncFinished;
        _listener.Sync = _sync;

        _avatars = avatars;
        if (_avatars is not null)
            _listener.OnAvatarOffer = HandleAvatarOfferAsync;
        
        _files = files;
        if (files is not null)
        {
            _fileTransfers = new FileTransferService(identity.UserId, files, messages);
            _listener.FileTransfers = _fileTransfers; // serve files over direct and relay connections
        }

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
    
    public bool UpdateContactAddress(string contactId, string? host, int? port)
    {
        var normalizedHost = string.IsNullOrWhiteSpace(host) ? null : host.Trim();

        if ((normalizedHost is null) != (port is null))
            throw new ArgumentException("Enter both a host and port, or clear both.");

        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");

        return _contacts.UpdateAddress(contactId, normalizedHost, port);
    }
    
    public bool UpdateContactDetails(string contactId, string displayName, string? host, int? port)
    {
        var normalizedHost = string.IsNullOrWhiteSpace(host) ? null : host.Trim();

        if ((normalizedHost is null) != (port is null))
            throw new ArgumentException("Enter both a host and port, or clear both.");

        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");

        return _contacts.UpdateDetails(
            contactId, displayName, normalizedHost, port);
    }
    
    public List<Contact> GetContacts() => _contacts.GetAll();
    public bool RenameContact(string contactId, string displayName) => _contacts.UpdateName(contactId, displayName);
    public List<Message> GetMessagesPage(string contactId, Message? before, int limit = 100) =>
        _messages.GetMessagesPage(_identity.UserId, contactId.ToLowerInvariant(), before, limit);
    
    public List<Message> GetPage(string contactId, MessageCursor? cursor, PageDirection direction, int limit = 100) =>
        _messages.GetPage(_identity.UserId, contactId.ToLowerInvariant(), cursor, direction, limit);

    public MessageWindowResult GetAround(string contactId, MessageCursor targetCursor, int before = 50, int after = 50) =>
        _messages.GetAround(_identity.UserId, contactId.ToLowerInvariant(), targetCursor, before, after);

    public MessageSearchResult SearchMessages(
        string contactId,
        string query,
        MessageKind? kindFilter = null,
        MessageCursor? before = null,
        int limit = 50) =>
        _messages.Search(_identity.UserId, contactId.ToLowerInvariant(), query, kindFilter, before, limit);
    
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
    public bool IsFileAvailable(string sha256) => _files?.Contains(sha256) ?? false;
    public string? GetStoredFilePath(string sha256) => _files?.GetStoredPath(sha256);
    // The latest state of a download that was started in this session, if any.
    public FileTransferStatus? GetFileTransfer(string sha256) => _transfers.TryGetValue(sha256, out var status) ? status : null;

    // Copies a file out of the store to a place the user chose ("Save as", "Open").
    public async Task ExportFileAsync(string sha256, string destinationPath, CancellationToken ct = default)
    {
        var files = _files ?? throw new InvalidOperationException("File transfer is not enabled.");

        await using var source = files.OpenRead(sha256);
        await using var target = new FileStream(destinationPath, FileMode.Create, FileAccess.Write,
            FileShare.None, 1024 * 1024, FileOptions.Asynchronous);
        await source.CopyToAsync(target, ct);
    }

        // Imports the file (optimizing/stripping metadata first when enabled), then sends its manifest.
    // Throws OperationCanceledException if cancelled or the user cancels the size confirmation dialog.
    public async Task<Message> SendFileAsync(
        string contactId,
        string path,
        CancellationToken ct = default,
        ImageOptions? imageOptions = null,
        Func<OptimizedImage, Task<ImageSendChoice>>? confirmSmallSavings = null,
        Action<string>? onStatus = null)
    {
        var files = _files ?? throw new InvalidOperationException("File transfer is not enabled.");
        var contact = _contacts.Get(contactId) ?? throw new InvalidOperationException("Unknown contact.");

        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("The file was not found.", path);
        if (info.Length < 1) throw new ArgumentException("The file is empty.");

        var canOptimize = _imageOptimizer is not null && imageOptions is not null;
        var preLimit = canOptimize ? MaxSourceImageSize : FileAttachment.MaxSize;
        if (info.Length > preLimit)
            throw new ArgumentException($"The file is larger than {preLimit / (1024 * 1024)} MB.");
        if (IsSyncing(contact.UserId))
            throw new InvalidOperationException("Syncing messages. Please try again in a moment.");

        OptimizedImage? optimized = null;
        try
        {
            if (canOptimize)
            {
                onStatus?.Invoke("Preparing image…");
                optimized = await _imageOptimizer!.TryOptimizeAsync(path, imageOptions!, ct);
            }

            var sendPath = path;
            var sendName = FileNames.Sanitize(info.Name);
            var sendSize = info.Length;
            string? summary = null;

            if (optimized is not null)
            {
                var choice = ImageSendChoice.SendOptimized;
                if (imageOptions!.Mode == ImageSendMode.Optimized && !optimized.WasMeaningfullySmaller && confirmSmallSavings is not null)
                    choice = await confirmSmallSavings(optimized);

                if (choice == ImageSendChoice.Cancel)
                    throw new OperationCanceledException(ct);

                if (choice == ImageSendChoice.SendOptimized)
                {
                    sendPath = optimized.TempFilePath;
                    sendName = optimized.FileName;
                    sendSize = optimized.NewSize;
                    if (optimized.NewSize < optimized.OriginalSize)
                        summary = $"Optimized {FormatBytes(optimized.OriginalSize)} → {FormatBytes(optimized.NewSize)}";
                }
            }

            if (sendSize > FileAttachment.MaxSize)
                throw new ArgumentException($"The file is larger than {FileAttachment.MaxSize / (1024 * 1024)} MB.");

            if (IsSyncing(contact.UserId))
                throw new InvalidOperationException("Syncing messages. Please try again in a moment.");

            var stored = await files.ImportFileAsync(sendPath, ct);
            var attachment = FileAttachment.Create(sendName, stored.Size, stored.Sha256);
            var message = Send(contact.UserId, attachment.ToText());
            onStatus?.Invoke(summary ?? "");
            return message;
        }
        finally
        {
            if (optimized is not null)
            {
                try { if (File.Exists(optimized.TempFilePath)) File.Delete(optimized.TempFilePath); }
                catch { /* never mask the real error */ }
            }
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        var kb = bytes / 1024.0;
        return kb < 1024 ? $"{kb:0.#} KB" : $"{kb / 1024.0:0.#} MB";
    }

    // Downloads the file a message refers to, from the other person in that conversation.
    // Several requests for the same file share one transfer.
    public async Task<FileTransferStatus> DownloadFileAsync(Message message, CancellationToken ct = default)
    {
        if (_files is null) throw new InvalidOperationException("File transfer is not enabled.");
        if (!FileAttachment.TryParse(message.Text, out var file))
            throw new ArgumentException("Not a file message.", nameof(message));

        if (_files.Contains(file.Sha256))
            return Publish(new FileTransferStatus(file.Sha256, FileTransferState.Completed, file.Size, file.Size));

        // For a file we sent, the other person holds it too (that is how a lost copy is recovered).
        var peerId = message.SenderId == _identity.UserId ? message.RecipientId : message.SenderId;

        // The entry exists before the download starts, so a fast finish can't leave a stale one behind.
        var running = _running.GetOrAdd(file.Sha256,
            _ => new Lazy<Task<FileTransferStatus>>(() => RunDownloadAsync(file, peerId)));
        return await running.Value.WaitAsync(ct); // the caller's token only stops it waiting
    }

    private async Task<FileTransferStatus> RunDownloadAsync(FileAttachment file, string peerId)
    {
        var ct = _cts.Token;
        try
        {
            await _downloadSlots.WaitAsync(ct);
            try
            {
                if (_files!.Contains(file.Sha256))
                    return Publish(new FileTransferStatus(file.Sha256, FileTransferState.Completed, file.Size, file.Size));

                Publish(new FileTransferStatus(file.Sha256, FileTransferState.Downloading,
                    _files.PartialLength(file.Sha256), file.Size));

                var contact = _contacts.Get(peerId);
                if (contact is null) return Fail(file, "Unknown contact.", TimeSpan.FromMinutes(10));

                using var client = await OpenConnectionAsync(contact, ct);
                if (client is null) return Fail(file, "The contact is not reachable.", TimeSpan.FromSeconds(60));

                using var channel = await SecureChannel.ConnectAsync(client.GetStream(), _identity, contact.UserId, ct);
                var progress = new ThrottledProgress(bytes => Publish(new FileTransferStatus(file.Sha256, FileTransferState.Downloading, bytes, file.Size)));

                switch (await _fileTransfers!.DownloadAsync(channel, file.Sha256, file.Size, progress, ct))
                {
                    case FileTransferResult.Completed:
                        _nextAttempt.TryRemove(file.Sha256, out _);
                        return Publish(new FileTransferStatus(file.Sha256, FileTransferState.Completed, file.Size, file.Size));
                    case FileTransferResult.Rejected:
                        return Fail(file, "The contact no longer has this file.", TimeSpan.FromMinutes(10));
                    default:
                        return Fail(file, "The file arrived damaged. Try again.", TimeSpan.FromSeconds(60));
                }
            }
            finally
            {
                _downloadSlots.Release();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new FileTransferStatus(file.Sha256, FileTransferState.Failed, 0, file.Size, "Cancelled.");
        }
        catch (Exception)
        {
            // A dropped connection, a timeout or a misbehaving peer. What already arrived is kept, so it resumes.
            return Fail(file, "The transfer was interrupted. It will resume.", TimeSpan.FromSeconds(30));
        }
        finally
        {
            _running.TryRemove(file.Sha256, out _);
        }
    }

    private FileTransferStatus Publish(FileTransferStatus status)
    {
        _transfers[status.Sha256] = status;
        try { FileTransferChanged?.Invoke(status); }
        catch (Exception) { /* a faulty handler must not break a transfer */ }
        return status;
    }

    private FileTransferStatus Fail(FileAttachment file, string reason, TimeSpan retryAfter)
    {
        _nextAttempt[file.Sha256] = DateTime.UtcNow + retryAfter; // only automatic retries wait
        return Publish(new FileTransferStatus(file.Sha256, FileTransferState.Failed, _files?.PartialLength(file.Sha256) ?? 0, file.Size, reason));
    }

    // Delivers queued messages, then fetches any small files we are missing.
    private async Task MaintainQuietlyAsync(string contactId, CancellationToken ct)
    {
        await FlushQuietlyAsync(contactId, ct);
        await FetchMissingFilesQuietlyAsync(contactId, ct);
    }

    private async Task FetchMissingFilesQuietlyAsync(string contactId, CancellationToken ct)
    {
        if (_files is null) return;

        try
        {
            foreach (var message in _messages.GetFileMessages(_identity.UserId, contactId.ToLowerInvariant()))
            {
                if (ct.IsCancellationRequested) return;
                if (!FileAttachment.TryParse(message.Text, out var file)) continue;
                if (file.Size > AutoDownloadLimit || _files.Contains(file.Sha256) || !MayAttempt(file.Sha256)) continue;

                await DownloadFileAsync(message, ct); // one at a time within a scan
            }
        }
        catch (Exception)
        {
            // Offline or shutting down: the next scan tries again.
        }
    }

    private bool MayAttempt(string sha256) => !_running.ContainsKey(sha256) && (!_nextAttempt.TryGetValue(sha256, out var due) || DateTime.UtcNow >= due);

    // A file message just arrived: fetch it straight away when it is small enough.
    private void AutoFetch(Message message)
    {
        if (_files is null || message.SenderId == _identity.UserId) return;
        if (!FileAttachment.TryParse(message.Text, out var file)) return;
        if (file.Size > AutoDownloadLimit || _files.Contains(file.Sha256)) return;

        _ = DownloadQuietlyAsync(message);
    }

    private async Task DownloadQuietlyAsync(Message message)
    {
        try { await DownloadFileAsync(message, _cts.Token); }
        catch (Exception) { /* the next scan tries again */ }
    }
    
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
        await MaintainQuietlyAsync(contactId, ct);
        _ = PushAvatarQuietlyAsync(contactId, ct);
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
        if (recovered > 0)
        {
            try { _ = FetchMissingFilesQuietlyAsync(peerId, _cts.Token); }
            catch (ObjectDisposedException) { /* shutting down */ }
        }
        try { SyncFinished?.Invoke(peerId, recovered); } catch (Exception) { }
    }
    
    private async Task RetryLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(_retryInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                await Task.WhenAll(_contacts.GetAll().Select(c => MaintainQuietlyAsync(c.UserId, ct)));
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
        AutoFetch(message);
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
        try
        {
            _ = MaintainQuietlyAsync(peerId, _cts.Token); 
            _ = PushAvatarQuietlyAsync(peerId, _cts.Token);
        }
        catch (ObjectDisposedException) { /* shutting down */ }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        
        foreach (var running in _running.Values)
        {
            try { await running.Value.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception) { /* cancelled or failed: nothing left to clean up */ }
        }
        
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
    
    // Download progress arrives with every 256 KiB chunk: pass it on at most ten times a second.
    private sealed class ThrottledProgress : IProgress<long>
    {
        private readonly Action<long> _report;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _lastMs = -1000;

        public ThrottledProgress(Action<long> report) => _report = report;

        public void Report(long bytes)
        {
            var now = _clock.ElapsedMilliseconds;
            if (now - _lastMs < 100) return;
            _lastMs = now;
            _report(bytes);
        }
    }
    
        public string? GetAvatarPath(string userId) => _avatars?.GetImagePath(userId);

    public void SetMyAvatar(string sourceImagePath)
    {
        var avatars = _avatars ?? throw new InvalidOperationException("Avatar storage is not enabled.");
        var (bytes, sha256) = AvatarImageProcessor.NormalizeFile(sourceImagePath);
        var updatedAt = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), (avatars.Get(_identity.UserId)?.UpdatedAtMs ?? -1) + 1);
        var info = AvatarSigner.Create(_identity, sha256, updatedAt);

        if (avatars.TrySave(info, bytes))
        {
            var storedPath = avatars.GetImagePath(_identity.UserId);
            RaiseAvatarChanged(_identity.UserId, storedPath);
            PushAvatarToAllContacts();
        }
    }

    public void ClearMyAvatar()
    {
        var avatars = _avatars ?? throw new InvalidOperationException("Avatar storage is not enabled.");
        var updatedAt = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), (avatars.Get(_identity.UserId)?.UpdatedAtMs ?? -1) + 1);
        var info = AvatarSigner.Create(_identity, "", updatedAt);

        if (avatars.TrySave(info, null))
        {
            RaiseAvatarChanged(_identity.UserId, null);
            PushAvatarToAllContacts();
        }
    }

    private void PushAvatarToAllContacts()
    {
        foreach (var contact in _contacts.GetAll())
            _ = PushAvatarQuietlyAsync(contact.UserId, _cts.Token);
    }
    
    private async Task PushAvatarQuietlyAsync(string contactId, CancellationToken ct)
    {
        if (_avatars is null) return;
        try
        {
            var myInfo = _avatars.Get(_identity.UserId);
            if (myInfo is null) return;

            var contact = _contacts.Get(contactId);
            if (contact is null) return;

            using var client = await OpenConnectionAsync(contact, ct);
            if (client is null) return;

            using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
            window.CancelAfter(TimeSpan.FromSeconds(20));

            using var channel = await SecureChannel.ConnectAsync(client.GetStream(), _identity, contact.UserId, window.Token);
            await channel.SendAsync(WireKind.Prefix(WireKind.AvatarOffer, AvatarCodec.Encode(myInfo)), window.Token);

            var ack = await channel.ReceiveAsync(window.Token);
            if (ack.Length != 2 || ack[0] != WireKind.AvatarAck || ack[1] != 1 || myInfo.IsCleared)
                return;

            var bytes = _avatars.ReadBytes(myInfo.Sha256);
            if (bytes is null) return;

            await channel.SendAsync(WireKind.Prefix(WireKind.AvatarData, bytes), window.Token);
        }
        catch (Exception)
        {
            // Offline or dropped: will retry on next CatchUpAsync / reconnect.
        }
    }

    private async Task HandleAvatarOfferAsync(SecureChannel channel, byte[] body, CancellationToken ct)
    {
        if (_avatars is null) return;

        var info = AvatarCodec.Decode(body);
        if (info is null || info.OwnerId != channel.PeerId || !AvatarSigner.Verify(info))
        {
            await channel.SendAsync([WireKind.AvatarAck, 2], ct);
            return;
        }

        var existing = _avatars.Get(info.OwnerId);
        if (existing is not null && (existing.UpdatedAtMs > info.UpdatedAtMs || (existing.UpdatedAtMs == info.UpdatedAtMs && existing.Sha256 == info.Sha256)))
        {
            await channel.SendAsync([WireKind.AvatarAck, 0], ct);
            return;
        }

        if (info.IsCleared)
        {
            var changed = _avatars.TrySave(info, null);
            await channel.SendAsync([WireKind.AvatarAck, 0], ct);
            if (changed) RaiseAvatarChanged(info.OwnerId, null);
            return;
        }

        await channel.SendAsync([WireKind.AvatarAck, 1], ct);
        var dataPayload = await channel.ReceiveAsync(ct);
        if (dataPayload.Length < 2 || dataPayload[0] != WireKind.AvatarData) return;

        var bytes = dataPayload[1..];
        if (!AvatarImageProcessor.IsValidAvatarWebp(bytes)) return;

        if (_avatars.TrySave(info, bytes))
            RaiseAvatarChanged(info.OwnerId, _avatars.GetImagePath(info.OwnerId));
    }

    private void RaiseAvatarChanged(string userId, string? path)
    {
        try { AvatarChanged?.Invoke(userId, path); }
        catch (Exception) { /* a faulty UI handler must not break sync */ }
    }
}