using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiminalityV2.App;
using LiminalityV2.Core;
using LiminalityV2.Desktop.Models;
using LiminalityV2.Desktop.Services;
using System.Threading.Tasks;
using System.Threading;

namespace LiminalityV2.Desktop.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private const string MaskedIdText = "••••••••••••••••••••••••••••••••";

    public string MyId { get; } = "";
    public string Status { get; } = "";
    public ThemeService? ThemeService { get; }
    public UiStateService? UiStateService { get; }
    [ObservableProperty] private ThemeSettings _theme;
    public UiState UiState { get; }

    private readonly ChatService? _chat;
    private DispatcherTimer? _statusTimer;
    private bool _isFilteringContacts;

    private readonly INotifier? _notifier;
    private readonly Dictionary<string, ContactItem> _items = new(); // UI thread only
    private bool _isWindowActive;

    public ObservableCollection<Contact> Contacts { get; } = new();
    public ObservableCollection<ContactItem> FilteredContacts { get; } = new();

    [ObservableProperty] private string _contactSearchText = "";
    [ObservableProperty] private ContactItem? _selectedListContact;

    public int TotalUnread => _items.Values.Sum(i => i.UnreadCount);

    [ObservableProperty] private string _newContactId = "";
    [ObservableProperty] private string _newContactName = "";
    [ObservableProperty] private string _newContactHost = "";
    [ObservableProperty] private string _newContactPort = "";
    [ObservableProperty] private string _addContactError = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotRenaming))]
    private bool _isRenaming;

    [ObservableProperty] private string _renameText = "";
    [ObservableProperty] private string _renameError = "";

    public bool IsNotRenaming => !IsRenaming;
    [ObservableProperty] private bool _isAddContactOpen;
    [ObservableProperty] private string _relayStatus = "";
    [ObservableProperty] private bool _isRelayConnected;
    [ObservableProperty] private string _relayStatusShort = "Local only";
    
    [ObservableProperty] private string _addressHostDraft = "";
    [ObservableProperty] private string _addressPortDraft = "";
    [ObservableProperty] private string _addressError = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContactDialogTitle))]
    [NotifyPropertyChangedFor(nameof(ContactDialogActionText))]
    private bool _isEditingAddress;
    public string ContactDialogTitle => IsEditingAddress ? "Edit contact address" : "Add contact";
    public string ContactDialogActionText => IsEditingAddress ? "Save" : "Add contact";
    
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLeftPanelExpanded))]
    [NotifyPropertyChangedFor(nameof(LeftPanelWidth))]
    private bool _isLeftPanelCollapsed;

    public bool IsLeftPanelExpanded => !IsLeftPanelCollapsed;
    public double LeftPanelWidth => IsLeftPanelCollapsed ? 68 : 260;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRightPanelVisible))]
    private bool _isRightPanelOpen = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayedContactId))]
    [NotifyPropertyChangedFor(nameof(IsContactIdHidden))]
    [NotifyPropertyChangedFor(nameof(ContactIdRevealTooltip))]
    private bool _isContactIdRevealed;

    public bool IsContactIdHidden => !IsContactIdRevealed;
    public string ContactIdRevealTooltip => IsContactIdRevealed ? "Hide ID" : "Show ID";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedContact))]
    [NotifyPropertyChangedFor(nameof(ChatTitle))]
    [NotifyPropertyChangedFor(nameof(CanType))]
    [NotifyPropertyChangedFor(nameof(IsRightPanelVisible))]
    [NotifyPropertyChangedFor(nameof(DisplayedContactId))]
    [NotifyPropertyChangedFor(nameof(ContactAddressText))]
    [NotifyPropertyChangedFor(nameof(ContactAddedText))]
    [NotifyPropertyChangedFor(nameof(IsSearchPanelVisible))]
    private Contact? _selectedContact;
    
    [ObservableProperty] private string? _selectedContactAvatarPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanType))]
    private bool _isSyncing;

    public bool CanType => HasSelectedContact && !IsSyncing;
    public bool HasSelectedContact => SelectedContact is not null;
    public bool IsRightPanelVisible => HasSelectedContact && IsRightPanelOpen && !IsSearchOpen;
    public string ChatTitle => SelectedContact?.DisplayName ?? "Select a contact";

    public string DisplayedContactId => SelectedContact is null ? "" : IsContactIdRevealed ? SelectedContact.UserId : MaskedIdText;

    public string ContactAddressText => SelectedContact is null ? "" : !string.IsNullOrWhiteSpace(SelectedContact.Host) && SelectedContact.Port is { } port
            ? $"{SelectedContact.Host}:{port}" : "No direct address";

    public string ContactAddedText => SelectedContact is null ? "" : SelectedContact.AddedAt.ToLocalTime().ToString("dd MMM yyyy");

    [ObservableProperty] private string _draftText = "";
    [ObservableProperty] private string _sendError = "";
    [ObservableProperty] private string _attachmentStatus = "";

    public ObservableCollection<ChatItem> Messages { get; } = new();
        private const int MessagesPerPage = 100;
    private const int MaxWindowMessages = 200;
    private bool _hasOlderMessages;
    private bool _hasNewerMessages;
    private bool _isViewingLatest = true;

    public bool HasOlderMessages => _hasOlderMessages;
    public bool HasNewerMessages => _hasNewerMessages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsJumpButtonVisible))]
    private bool _showJumpToLatest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingNewMessages))]
    [NotifyPropertyChangedFor(nameof(PendingNewMessagesText))]
    [NotifyPropertyChangedFor(nameof(IsJumpButtonVisible))]
    private int _pendingNewCount;

    public bool HasPendingNewMessages => PendingNewCount > 0;
    public string PendingNewMessagesText => PendingNewCount == 1 ? "1 new message" : $"{PendingNewCount} new messages";
    public bool IsJumpButtonVisible => ShowJumpToLatest || !_isViewingLatest || PendingNewCount > 0;

    public event Action<ChatItem>? ScrollToMessageRequested;
    public event Action? ScrollToLatestRequested;

    // Search state
    public ObservableCollection<SearchHitItem> SearchResults { get; } = new();
    private CancellationTokenSource? _searchCts;
    private MessageCursor? _searchNextCursor;
    private int _activeSearchIndex = -1;
    private ChatItem? _highlightedItem;
    private DispatcherTimer? _highlightTimer;

    [ObservableProperty] private string _searchQuery = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSearchPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsRightPanelVisible))]
    private bool _isSearchOpen;

    public bool IsSearchPanelVisible => HasSelectedContact && IsSearchOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll))]
    [NotifyPropertyChangedFor(nameof(IsFilterFiles))]
    private MessageKind? _searchKindFilter;

    public bool IsFilterAll => SearchKindFilter is null;
    public bool IsFilterFiles => SearchKindFilter == MessageKind.File;

    [ObservableProperty] private bool _searchHasMore;
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private string _searchStatusText = "";
    [ObservableProperty] private string _searchNotice = "";
    
    [ObservableProperty]
    private NetworkSettings _networkSettings = new();

    public string ActiveRelayAddress { get; } = string.Empty;
    public NetworkSettingsService? NetworkSettingsService { get; }
    public bool RelayCommandLineOverride { get; }
    public bool ListenCommandLineOverride { get; }

    public MainViewModel()
    {
        MyId = "design-time id";
        Theme = ThemeSettings.CreateDefault();
        UiState = UiState.CreateDefault();
        _isLeftPanelCollapsed = UiState.IsLeftPanelCollapsed;
        _isRightPanelOpen = UiState.IsRightPanelOpen;
    }

    public MainViewModel(
        ChatService chat,
        string listenInfo,
        string activeRelayAddress,
        ThemeService? themeService = null,
        UiStateService? uiStateService = null,
        INotifier? notifier = null,
        NetworkSettingsService? networkSettingsService = null,
        NetworkSettings? networkSettings = null,
        bool relayCommandLineOverride = false,
        bool listenCommandLineOverride = false)
    {
        _chat = chat;
        _notifier = notifier;
        MyId = chat.UserId;
        Status = listenInfo;
        ThemeService = themeService;
        UiStateService = uiStateService;
        
        NetworkSettingsService = networkSettingsService;
        ActiveRelayAddress = activeRelayAddress;
        NetworkSettings = networkSettings ?? new NetworkSettings();
        RelayCommandLineOverride = relayCommandLineOverride;
        ListenCommandLineOverride = listenCommandLineOverride;

        Theme = themeService?.Load() ?? ThemeSettings.CreateDefault();
        UiState = uiStateService?.Load() ?? UiState.CreateDefault();
        _isLeftPanelCollapsed = UiState.IsLeftPanelCollapsed;
        _isRightPanelOpen = UiState.IsRightPanelOpen;

        ReloadContacts();

        chat.MessageReceived += OnMessageReceived;
        chat.NewMessage += OnNewMessage;
        chat.SyncStarted += _ => Dispatcher.UIThread.Post(UpdateSyncState);
        chat.SyncFinished += (contactId, recovered) => Dispatcher.UIThread.Post(() => OnSyncFinished(contactId, recovered));
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _statusTimer.Tick += (_, _) => RefreshStatuses();
        _statusTimer.Start();

        RefreshStatuses();
        
        chat.AvatarChanged += OnAvatarChanged;
        if (_chat.GetAvatarPath(MyId) is { } myAvatar)
            UiState.AvatarPath = myAvatar;
        
        chat.FileTransferChanged += OnFileTransferChanged;
    }

    partial void OnContactSearchTextChanged(string value) => ApplyContactFilter();

    partial void OnSelectedListContactChanged(ContactItem? value)
    {
        if (_isFilteringContacts || value is null) return;
        SelectedContact = value.Contact;
    }

    partial void OnIsLeftPanelCollapsedChanged(bool value)
    {
        UiState.IsLeftPanelCollapsed = value;
        UiStateService?.Save(UiState);
    }

    partial void OnIsRightPanelOpenChanged(bool value)
    {
        UiState.IsRightPanelOpen = value;
        UiStateService?.Save(UiState);
    }

    [RelayCommand]
    private void ToggleLeftPanel() => IsLeftPanelCollapsed = !IsLeftPanelCollapsed;

    [RelayCommand]
    private void ToggleRightPanel()
    {
        if (!HasSelectedContact) return;
        IsRightPanelOpen = !IsRightPanelOpen;
    }

    [RelayCommand]
    private void OpenAddContact()
    {
        IsEditingAddress = false;
        NewContactId = "";
        NewContactName = "";
        NewContactHost = "";
        NewContactPort = "";
        AddContactError = "";
        IsAddContactOpen = true;
    }

    [RelayCommand]
    private void CloseAddContact()
    {
        IsEditingAddress = false;
        AddContactError = "";
        IsAddContactOpen = false;
    }

    [RelayCommand]
    private void ToggleContactIdReveal()
    {
        if (!HasSelectedContact) return;
        IsContactIdRevealed = !IsContactIdRevealed;
    }
    
    [RelayCommand]
    private void StartRename()
    {
        if (SelectedContact is null) return;
        RenameText = SelectedContact.DisplayName;
        RenameError = "";
        IsRenaming = true;
    }

    [RelayCommand]
    private void CancelRename()
    {
        IsRenaming = false;
        RenameError = "";
    }

    [RelayCommand]
    private void SaveRename()
    {
        if (_chat is null || SelectedContact is null) return;

        var name = RenameText.Trim();
        if (name.Length is 0 or > 64)
        {
            RenameError = "Enter a name (1-64 characters).";
            return;
        }

        if (name != SelectedContact.DisplayName)
        {
            if (!_chat.RenameContact(SelectedContact.UserId, name))
            {
                RenameError = "Couldn't rename this contact.";
                return;
            }
            ReloadContacts(); // refreshes the list, the title, the profile and the search filter
        }

        IsRenaming = false;
        RenameError = "";
    }
    
    [RelayCommand]
    private void StartAddressEdit()
    {
        if (SelectedContact is null)
            return;

        NewContactId = SelectedContact.UserId;
        NewContactName = SelectedContact.DisplayName;
        NewContactHost = SelectedContact.Host ?? "";
        NewContactPort = SelectedContact.Port?.ToString() ?? "";
        AddContactError = "";
        IsEditingAddress = true;
        IsAddContactOpen = true;
    }

    [RelayCommand]
    private void CancelAddressEdit()
    {
        IsEditingAddress = false;
        AddressError = "";
    }

    [RelayCommand]
    private void SaveAddress()
    {
        if (_chat is null || SelectedContact is null)
            return;

        var host = AddressHostDraft.Trim();
        var portText = AddressPortDraft.Trim();

        if (string.IsNullOrWhiteSpace(host) != string.IsNullOrWhiteSpace(portText))
        {
            AddressError = "Enter both a host and port, or clear both.";
            return;
        }

        int? port = null;
        if (!string.IsNullOrWhiteSpace(host))
        {
            if (!int.TryParse(portText, out var parsed) || parsed is < 1 or > 65535)
            {
                AddressError = "Enter a port from 1 to 65535.";
                return;
            }

            port = parsed;
        }
        else
        {
            host = "";
        }

        try
        {
            if (!_chat.UpdateContactAddress(SelectedContact.UserId, string.IsNullOrEmpty(host) ? null : host, port))
            {
                AddressError = "Couldn't update this contact's address.";
                return;
            }

            ReloadContacts();
            IsEditingAddress = false;
            AddressError = "";
        }
        catch (Exception ex)
        { AddressError = ex.Message; }
    }
    
    private void SaveAddressFromContactDialog()
    {
        if (_chat is null || SelectedContact is null)
            return;

        var host = NewContactHost.Trim();
        var portText = NewContactPort.Trim();
        var name = NewContactName.Trim();
        
        if (name.Length is 0 or > 64)
        {
            AddContactError = "Enter a name (1–64 characters).";
            return;
        }

        if (string.IsNullOrWhiteSpace(host) != string.IsNullOrWhiteSpace(portText))
        {
            AddContactError = "Enter both a host and port, or clear both.";
            return;
        }

        int? port = null;
        if (!string.IsNullOrWhiteSpace(host))
        {
            if (!int.TryParse(portText, out var parsed) || parsed is < 1 or > 65535)
            {
                AddContactError = "Enter a port from 1 to 65535.";
                return;
            }

            port = parsed;
        }
        else
        { host = ""; }

        try
        {
            if (!_chat.UpdateContactDetails(SelectedContact.UserId, name, string.IsNullOrWhiteSpace(host) ? null : host, port))
            {
                AddContactError = "Couldn't update this contact.";
                return;
            }

            ReloadContacts();
            IsEditingAddress = false;
            IsAddContactOpen = false;
            AddContactError = "";
        }
        catch (Exception ex)
        { AddContactError = ex.Message; }
    }

    [RelayCommand]
    private void AddContact()
    {
        if (IsEditingAddress)
        {
            SaveAddressFromContactDialog();
            return;
        }
        
        if (_chat is null) return;

        var id = NewContactId.Trim().ToLowerInvariant();
        var name = NewContactName.Trim();
        var host = NewContactHost.Trim();
        var portText = NewContactPort.Trim();

        if (!Contact.IsValidUserId(id))
        {
            AddContactError = "The ID must be 64 characters.";
            return;
        }
        if (id == _chat.UserId)
        {
            AddContactError = "That is your own ID.";
            return;
        }
        if (name.Length is 0 or > 64)
        {
            AddContactError = "Enter a name.";
            return;
        }

        int? port = null;
        if (host.Length > 0 || portText.Length > 0)
        {
            var validPort = int.TryParse(portText, out var parsed) && parsed is >= 1 and <= 65535;
            if (host.Length == 0 || !validPort)
            {
                AddContactError = "For an address, enter both a host and a port (1-65535).";
                return;
            }
            port = parsed;
        }

        if (!_chat.AddContact(id, name, host.Length > 0 ? host : null, port))
        {
            AddContactError = "Already in your contacts.";
            return;
        }

        ReloadContacts();
        NewContactId = NewContactName = NewContactHost = NewContactPort = AddContactError = "";
        IsAddContactOpen = false;
    }

    private void ReloadContacts()
    {
        var selectedId = SelectedContact?.UserId;
        Contacts.Clear();
        if (_chat is null)
        {
            ApplyContactFilter();
            return;
        }

        foreach (var contact in _chat.GetContacts()) Contacts.Add(contact);

        SelectedContact = Contacts.FirstOrDefault(c => c.UserId == selectedId);
        ApplyContactFilter();
    }

    private void ApplyContactFilter()
    {
        var query = ContactSearchText.Trim();
        var matches = string.IsNullOrEmpty(query) ? Contacts
            : Contacts.Where(c => c.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase));

        _isFilteringContacts = true;
        try
        {
            FilteredContacts.Clear();
            foreach (var contact in matches) FilteredContacts.Add(ItemFor(contact));
            SelectedListContact = SelectedContact is null ? null : FilteredContacts.FirstOrDefault(i => i.UserId == SelectedContact.UserId);
        }
        finally
        {
            _isFilteringContacts = false;
        }
    }
    
    // One list item per contact, reused so its unread count survives list rebuilds.
    private ContactItem ItemFor(Contact contact)
    {
        var avatarPath = _chat?.GetAvatarPath(contact.UserId);

        if (_items.TryGetValue(contact.UserId, out var item))
        {
            item.Contact = contact; // picks up a rename
            item.AvatarPath = avatarPath;
        }
        else
        {
            item = new ContactItem(contact) { AvatarPath = avatarPath };
            _items[contact.UserId] = item;
        }

        return item;
    }

    // Raised on a background thread by ChatService.
    private void OnNewMessage(Message message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!NotificationPolicy.ShouldNotify(
                    _isWindowActive, SelectedContact?.UserId, message.SenderId) && _isViewingLatest && !ShowJumpToLatest)
                return;
            var contact = Contacts.FirstOrDefault(c => c.UserId == message.SenderId);
            if (contact is null) return;

            ItemFor(contact).UnreadCount++;
            OnPropertyChanged(nameof(TotalUnread));

            var preview = FileAttachment.TryParse(message.Text, out var attachment)
                ? $"File: {FileNames.Shorten(FileNames.Sanitize(attachment.Name), 50)}" : NotificationPreview.Of(message.Text);

            _notifier?.Notify(new NotificationInfo(
                contact.UserId,
                contact.DisplayName,
                preview.Length > 0 ? preview : "New message"));
        });
    }

    // Called by the window when it gains or loses focus, or is hidden to the tray.
    public void SetWindowActive(bool active)
    {
        _isWindowActive = active;
        if (active && SelectedContact is not null) ClearUnread(SelectedContact.UserId);
    }

    // Used by the notification popup
    public void OpenContact(string contactId)
    {
        if (ContactSearchText.Length > 0) ContactSearchText = ""; // a search could be hiding them
        SelectedListContact = FilteredContacts.FirstOrDefault(i => i.UserId == contactId);
    }

    private void ClearUnread(string contactId)
    {
        if (!_items.TryGetValue(contactId, out var item) || item.UnreadCount == 0) return;

        item.UnreadCount = 0;
        OnPropertyChanged(nameof(TotalUnread));
    }

    partial void OnSelectedContactChanged(Contact? value)
    {
        IsContactIdRevealed = false;
        if (value is not null && _isWindowActive) ClearUnread(value.UserId);
        IsRenaming = false;
        RenameError = "";
        IsEditingAddress = false;
        AddressError = "";
        SelectedContactAvatarPath = value is null ? null : _chat?.GetAvatarPath(value.UserId);
        CloseSearch();
        LoadConversation();
    }

    private void UpdateSyncState() => IsSyncing = _chat is not null && SelectedContact is not null && _chat.IsSyncing(SelectedContact.UserId);

    private void OnSyncFinished(string contactId, int recovered)
    {
        UpdateSyncState();
        if (recovered <= 0 || SelectedContact?.UserId != contactId) return;

        if (_isViewingLatest)
            LoadConversation();
        else
            PendingNewCount += recovered;
    }

    public bool LoadOlderMessages()
    {
        if (_chat is null || SelectedContact is null || !_hasOlderMessages || Messages.Count == 0)
            return false;

        var page = _chat.GetPage(SelectedContact.UserId, MessageCursor.FromMessage(Messages[0].Message), PageDirection.Older, MessagesPerPage);
        if (page.Count == 0)
        {
            SetHasOlderMessages(false);
            return false;
        }

        var undelivered = _chat.GetUndeliveredIds(SelectedContact.UserId);
        for (var i = page.Count - 1; i >= 0; i--)
            Messages.Insert(0, ToItem(page[i], undelivered));

        SetHasOlderMessages(page.Count == MessagesPerPage);

        // Trim from the bottom so the top scroll anchor never shifts.
        if (Messages.Count > MaxWindowMessages)
        {
            while (Messages.Count > MaxWindowMessages)
                Messages.RemoveAt(Messages.Count - 1);

            SetHasNewerMessages(true);
            SetIsViewingLatest(false);
        }

        RefreshDateMarkers();
        return true;
    }

    public bool LoadNewerMessages()
    {
        if (_chat is null || SelectedContact is null || !_hasNewerMessages || Messages.Count == 0)
            return false;

        var page = _chat.GetPage(SelectedContact.UserId, MessageCursor.FromMessage(Messages[^1].Message), PageDirection.Newer, MessagesPerPage);
        if (page.Count == 0)
        {
            SetHasNewerMessages(false);
            SetIsViewingLatest(true);
            PendingNewCount = 0;
            return false;
        }

        var undelivered = _chat.GetUndeliveredIds(SelectedContact.UserId);
        foreach (var message in page)
            Messages.Add(ToItem(message, undelivered));

        var hasMore = page.Count == MessagesPerPage;
        SetHasNewerMessages(hasMore);
        if (!hasMore)
        {
            SetIsViewingLatest(true);
            PendingNewCount = 0;
        }

        if (Messages.Count > MaxWindowMessages)
        {
            while (Messages.Count > MaxWindowMessages)
                Messages.RemoveAt(0);

            SetHasOlderMessages(true);
        }

        RefreshDateMarkers();
        return true;
    }

    [RelayCommand]
    public void JumpToLatest()
    {
        if (!_isViewingLatest)
            LoadConversation();

        PendingNewCount = 0;
        ScrollToLatestRequested?.Invoke();
    }

    private void SetHasOlderMessages(bool value)
    {
        if (_hasOlderMessages == value) return;
        _hasOlderMessages = value;
        OnPropertyChanged(nameof(HasOlderMessages));
    }

    private void SetHasNewerMessages(bool value)
    {
        if (_hasNewerMessages == value) return;
        _hasNewerMessages = value;
        OnPropertyChanged(nameof(HasNewerMessages));
    }

    private void SetIsViewingLatest(bool value)
    {
        if (_isViewingLatest == value) return;
        _isViewingLatest = value;
        OnPropertyChanged(nameof(IsJumpButtonVisible));
    }

    private void LoadConversation()
    {
        ClearHighlight();
        Messages.Clear();
        SendError = "";
        SetHasOlderMessages(false);
        SetHasNewerMessages(false);
        SetIsViewingLatest(true);
        PendingNewCount = 0;

        if (_chat is null || SelectedContact is null)
            return;

        var page = _chat.GetPage(SelectedContact.UserId, cursor: null, PageDirection.Older, MessagesPerPage);
        var undelivered = _chat.GetUndeliveredIds(SelectedContact.UserId);

        foreach (var message in page)
            Messages.Add(ToItem(message, undelivered));

        RefreshDateMarkers();
        SetHasOlderMessages(page.Count == MessagesPerPage);
    }

    private ChatItem ToItem(Message message, HashSet<Guid> undelivered)
    {
        var mine = message.SenderId == _chat!.UserId;
        var status = !mine ? "" : undelivered.Contains(message.Id) ? "sending…" : "delivered";
        var item = new ChatItem(message, message.SentAt.ToLocalTime().ToString("HH:mm"), mine, status);

        if (item.Attachment is { } file)
        {
            item.SetFileState(
                _chat.IsFileAvailable(file.Sha256),
                _chat.GetStoredFilePath(file.Sha256),
                _chat.GetFileTransfer(file.Sha256));
        }

        return item;
    }

    [RelayCommand]
    private void Send()
    {
        if (_chat is null || SelectedContact is null) return;
        if (string.IsNullOrWhiteSpace(DraftText)) return;
        if (DraftText.Length > ChatService.MaxTextLength)
        {
            SendError = $"Message is too long (limit {ChatService.MaxTextLength} characters).";
            return;
        }

        try
        {
            var message = _chat.Send(SelectedContact.UserId, DraftText);
            
            if (!_isViewingLatest)
                JumpToLatest();
            else
                Messages.Add(ToItem(message, new HashSet<Guid> { message.Id }));
            
            RefreshDateMarkers();
            DraftText = "";
            SendError = "";
        }
        catch (InvalidOperationException ex)
        {
            SendError = ex.Message;
        }
    }

    private void OnMessageReceived(Message message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (SelectedContact is null || message.SenderId != SelectedContact.UserId) return;

            if (!_isViewingLatest)
            {
                PendingNewCount++;
                return;
            }

            if (Messages.Any(i => i.Id == message.Id)) return;
            Messages.Add(ToItem(message, new HashSet<Guid>()));
            RefreshDateMarkers();
        });
    }

    private void RefreshStatuses()
    {
        if (_chat is null) return;

        IsRelayConnected = _chat.HasRelay && _chat.RelayConnected;
        RelayStatusShort = !_chat.HasRelay ? "Local only" : _chat.RelayConnected ? "Relay connected" : "Connecting…";
        RelayStatus = !_chat.HasRelay ? "Relay: not configured" : _chat.RelayConnected ? "Relay connected" : "Relay: connecting…";
        UpdateSyncState();

        if (SelectedContact is null) return;

        var undelivered = _chat.GetUndeliveredIds(SelectedContact.UserId);
        foreach (var item in Messages.Where(i => i.IsMine))
            item.Status = undelivered.Contains(item.Id) ? "sending…" : "delivered";
    }
    
    public async Task SendAttachmentAsync(string path, Func<OptimizedImage, Task<ImageSendChoice>>? confirmSmallSavings = null)
    {
        if (_chat is null || SelectedContact is null)
            return;

        var contactId = SelectedContact.UserId;
        var options = new ImageOptions(UiState.ImageSendMode, UiState.MaxImageEdge, UiState.WebpQuality);
        AttachmentStatus = "";

        try
        {
            var message = await _chat.SendFileAsync(
                contactId,
                path,
                imageOptions: options,
                confirmSmallSavings: confirmSmallSavings,
                onStatus: status => Dispatcher.UIThread.Post(() => AttachmentStatus = status));

            if (SelectedContact?.UserId == contactId)
            {
                if (!_isViewingLatest)
                    JumpToLatest();
                else
                    Messages.Add(ToItem(message, new HashSet<Guid> { message.Id }));
            }

            RefreshDateMarkers();
            SendError = "";
        }
        catch (OperationCanceledException)
        { AttachmentStatus = ""; }
        catch (Exception ex)
        {
            AttachmentStatus = "";
            SendError = ex.Message;
        }
    }

    [RelayCommand]
    private async Task DownloadAttachment(ChatItem item)
    {
        if (_chat is null || item.Attachment is null)
            return;

        try
        { await _chat.DownloadFileAsync(item.Message); }
        catch (Exception ex)
        { SendError = ex.Message; }
    }

    public Task ExportAttachmentAsync(ChatItem item, string destinationPath)
    {
        if (_chat is null || item.Attachment is null)
            throw new InvalidOperationException("This message has no file attachment.");

        return _chat.ExportFileAsync(item.Attachment.Sha256, destinationPath);
    }

    private void OnFileTransferChanged(FileTransferStatus status)
    {
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var item in Messages)
            {
                if (item.Attachment?.Sha256 != status.Sha256)
                    continue;

                var available = _chat?.IsFileAvailable(status.Sha256) ?? false;
                var path = _chat?.GetStoredFilePath(status.Sha256);
                item.SetFileState(available, path, status);
            }
        });
    }
    
        partial void OnSearchQueryChanged(string value)
    {
        SearchNotice = "";
        _searchCts?.Cancel();
        _searchCts = null;

        if (!HasSelectedContact) return;

        var normalized = SearchText.Normalize(value);
        if (normalized.Length == 0)
        {
            ClearSearchResults();
            SearchStatusText = "";
            return;
        }

        IsSearchOpen = true;

        if (normalized.Length < SearchText.MinQueryLength)
        {
            ClearSearchResults();
            SearchStatusText = $"Type at least {SearchText.MinQueryLength} characters.";
            return;
        }

        if (normalized.Length > SearchText.MaxQueryLength)
        {
            ClearSearchResults();
            SearchStatusText = $"Search query is too long (max {SearchText.MaxQueryLength} characters).";
            return;
        }

        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var contactId = SelectedContact!.UserId;
        _ = DebouncedSearchAsync(contactId, value, cts.Token);
    }

    [RelayCommand]
    private void OpenSearch()
    {
        if (!HasSelectedContact) return;
        IsSearchOpen = true;
    }

    [RelayCommand]
    private void CloseSearch()
    {
        _searchCts?.Cancel();
        _searchCts = null;
        IsSearchOpen = false;
        SearchQuery = "";
        ClearSearchResults();
        SearchStatusText = "";
        SearchNotice = "";
    }

    [RelayCommand]
    private void SetSearchFilterAll() => ApplySearchFilter(null);

    [RelayCommand]
    private void SetSearchFilterFiles() => ApplySearchFilter(MessageKind.File);

    private void ApplySearchFilter(MessageKind? filter)
    {
        if (SearchKindFilter == filter) return;
        SearchKindFilter = filter;
        TriggerImmediateSearch();
    }

    private void TriggerImmediateSearch()
    {
        _searchCts?.Cancel();
        _searchCts = null;
        if (!HasSelectedContact) return;

        var normalized = SearchText.Normalize(SearchQuery);
        if (normalized.Length is < SearchText.MinQueryLength or > SearchText.MaxQueryLength) return;

        var cts = new CancellationTokenSource();
        _searchCts = cts;
        _ = ExecuteSearchAsync(SelectedContact!.UserId, SearchQuery, SearchKindFilter, reset: true, cts.Token);
    }

    [RelayCommand]
    private void LoadMoreSearchResults()
    {
        if (_chat is null || SelectedContact is null || !SearchHasMore || _searchNextCursor is null || IsSearching)
            return;

        var cts = new CancellationTokenSource();
        _searchCts?.Cancel();
        _searchCts = cts;
        _ = ExecuteSearchAsync(SelectedContact.UserId, SearchQuery, SearchKindFilter, reset: false, cts.Token);
    }

    private async Task DebouncedSearchAsync(string contactId, string query, CancellationToken ct)
    {
        try
        { await Task.Delay(250, ct); }
        catch (OperationCanceledException)
        { return; }

        await ExecuteSearchAsync(contactId, query, SearchKindFilter, reset: true, ct);
    }

    private async Task ExecuteSearchAsync(
        string contactId,
        string query,
        MessageKind? filter,
        bool reset,
        CancellationToken ct)
    {
        if (_chat is null) return;
        var cursor = reset ? null : _searchNextCursor;

        IsSearching = true;
        try
        {
            var result = await Task.Run(() => _chat.SearchMessages(contactId, query, filter, cursor, limit: 50), ct);
            if (ct.IsCancellationRequested || SelectedContact?.UserId != contactId) return;

            if (reset) ClearSearchResults();

            var contactName = SelectedContact?.DisplayName ?? "Contact";
            var myName = UiState.DisplayName;
            foreach (var hit in result.Hits)
            {
                var senderName = hit.SenderId == MyId ? myName : contactName;
                var localDate = hit.Cursor.SentAt.ToLocalTime().Date;
                var showDateMarker = SearchResults.Count == 0 || SearchResults[^1].LocalDate != localDate;

                SearchResults.Add(new SearchHitItem(hit, senderName, query, hit.SenderId == MyId, showDateMarker));
            }

            SearchHasMore = result.HasMore;
            _searchNextCursor = result.Hits.Count > 0 ? result.Hits[^1].Cursor : null;
            SearchStatusText = SearchResults.Count == 0
                ? "No results" : SearchHasMore ? $"{SearchResults.Count}+ results"
                    : SearchResults.Count == 1 ? "1 result" : $"{SearchResults.Count} results";
        }
        catch (OperationCanceledException)
        {
            // superseded by a newer query
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
                SearchNotice = ex.Message;
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                IsSearching = false;
        }
    }

    private void ClearSearchResults()
    {
        SearchResults.Clear();
        SearchHasMore = false;
        _searchNextCursor = null;
        _activeSearchIndex = -1;
    }

    [RelayCommand]
    private void JumpToSearchHit(SearchHitItem? hit)
    {
        if (_chat is null || SelectedContact is null || hit is null) return;

        var window = _chat.GetAround(SelectedContact.UserId, hit.Cursor, before: 50, after: 50);
        if (!window.TargetFound)
        {
            SearchNotice = "That message could not be found.";
            return;
        }

        SearchNotice = "";
        for (var i = 0; i < SearchResults.Count; i++)
            SearchResults[i].IsActive = SearchResults[i].Id == hit.Id;
        
        _activeSearchIndex = SearchResults.IndexOf(hit);

        ClearHighlight();
        Messages.Clear();
        var undelivered = _chat.GetUndeliveredIds(SelectedContact.UserId);
        ChatItem? targetItem = null;
        foreach (var message in window.Messages)
        {
            var item = ToItem(message, undelivered);
            Messages.Add(item);
            if (message.Id == hit.Id) targetItem = item;
        }
        
        RefreshDateMarkers();
        SetHasOlderMessages(window.HasOlder);
        SetHasNewerMessages(window.HasNewer);
        SetIsViewingLatest(!window.HasNewer);
        if (_isViewingLatest) PendingNewCount = 0;

        if (targetItem is not null)
        {
            ScrollToMessageRequested?.Invoke(targetItem);
            HighlightMessage(targetItem);
        }
    }

    [RelayCommand]
    private void NextSearchHit()
    {
        if (SearchResults.Count == 0) return;
        var next = (_activeSearchIndex + 1) % SearchResults.Count;
        JumpToSearchHit(SearchResults[next]);
    }

    [RelayCommand]
    private void PreviousSearchHit()
    {
        if (SearchResults.Count == 0) return;
        var prev = _activeSearchIndex <= 0 ? SearchResults.Count - 1 : _activeSearchIndex - 1;
        JumpToSearchHit(SearchResults[prev]);
    }

    private void HighlightMessage(ChatItem item)
    {
        ClearHighlight();
        _highlightedItem = item;
        item.IsHighlighted = true;

        _highlightTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _highlightTimer.Stop();
        _highlightTimer.Tick -= OnHighlightTimerTick;
        _highlightTimer.Tick += OnHighlightTimerTick;
        _highlightTimer.Start();
    }

    private void OnHighlightTimerTick(object? sender, EventArgs e) => ClearHighlight();

    private void ClearHighlight()
    {
        _highlightTimer?.Stop();
        if (_highlightedItem is not null)
        {
            _highlightedItem.IsHighlighted = false;
            _highlightedItem = null;
        }
    }
    
    private void RefreshDateMarkers()
    {
        DateTime? previousDate = null;

        foreach (var item in Messages)
        {
            var date = item.Message.SentAt.ToLocalTime().Date;
            item.IsDateMarkerVisible = previousDate != date;
            previousDate = date;
        }
    }
    
    public void SetMyAvatar(string sourcePath)
    {
        if (_chat is null) return;
        _chat.SetMyAvatar(sourcePath);
        UiState.AvatarPath = _chat.GetAvatarPath(MyId) ?? "";
    }

    public void ClearMyAvatar()
    {
        if (_chat is null) return;
        _chat.ClearMyAvatar();
        UiState.AvatarPath = "";
    }

    private void OnAvatarChanged(string userId, string? path)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (userId == MyId)
            {
                UiState.AvatarPath = path ?? "";
                UiStateService?.Save(UiState);
                return;
            }

            if (_items.TryGetValue(userId, out var item))
                item.AvatarPath = path;

            if (SelectedContact?.UserId == userId)
                SelectedContactAvatarPath = path;
        });
    }
}