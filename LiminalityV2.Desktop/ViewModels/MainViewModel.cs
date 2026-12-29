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
    private Contact? _selectedContact;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanType))]
    private bool _isSyncing;

    public bool CanType => HasSelectedContact && !IsSyncing;
    public bool HasSelectedContact => SelectedContact is not null;
    public bool IsRightPanelVisible => HasSelectedContact && IsRightPanelOpen;
    public string ChatTitle => SelectedContact?.DisplayName ?? "Select a contact";

    public string DisplayedContactId => SelectedContact is null ? "" : IsContactIdRevealed ? SelectedContact.UserId : MaskedIdText;

    public string ContactAddressText => SelectedContact is null ? "" : !string.IsNullOrWhiteSpace(SelectedContact.Host) && SelectedContact.Port is { } port
            ? $"{SelectedContact.Host}:{port}" : "No direct address";

    public string ContactAddedText => SelectedContact is null ? "" : SelectedContact.AddedAt.ToLocalTime().ToString("dd MMM yyyy");

    [ObservableProperty] private string _draftText = "";
    [ObservableProperty] private string _sendError = "";

    public ObservableCollection<ChatItem> Messages { get; } = new();
    private const int MessagesPerPage = 100;
    private bool _hasOlderMessages;
    public bool HasOlderMessages => _hasOlderMessages;
    
    [ObservableProperty] private bool _showJumpToLatest;

    public MainViewModel()
    {
        MyId = "design-time id";
        Theme = ThemeSettings.CreateDefault();
        UiState = UiState.CreateDefault();
        _isLeftPanelCollapsed = UiState.IsLeftPanelCollapsed;
        _isRightPanelOpen = UiState.IsRightPanelOpen;
    }

    public MainViewModel(ChatService chat, string listenInfo, ThemeService? themeService = null, UiStateService? uiStateService = null, INotifier? notifier = null)
    {
        _chat = chat;
        _notifier = notifier;
        MyId = chat.UserId;
        Status = listenInfo;
        ThemeService = themeService;
        UiStateService = uiStateService;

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
        if (_items.TryGetValue(contact.UserId, out var item))
            item.Contact = contact; // picks up a rename
        else
            _items[contact.UserId] = item = new ContactItem(contact);
        return item;
    }

    // Raised on a background thread by ChatService.
    private void OnNewMessage(Message message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!NotificationPolicy.ShouldNotify(
                    _isWindowActive, SelectedContact?.UserId, message.SenderId) && !ShowJumpToLatest)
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
        LoadConversation();
    }

    private void UpdateSyncState() => IsSyncing = _chat is not null && SelectedContact is not null && _chat.IsSyncing(SelectedContact.UserId);

    private void OnSyncFinished(string contactId, int recovered)
    {
        UpdateSyncState();
        if (recovered > 0 && SelectedContact?.UserId == contactId) LoadConversation();
    }
    
    public bool LoadOlderMessages()
    {
        if (_chat is null || SelectedContact is null || !_hasOlderMessages || Messages.Count == 0)
            return false;

        var page = _chat.GetMessagesPage(SelectedContact.UserId, Messages[0].Message, MessagesPerPage);

        if (page.Count == 0)
        {
            SetHasOlderMessages(false);
            return false;
        }

        var undelivered = _chat.GetUndeliveredIds(SelectedContact.UserId);

        // Insert from newest to oldest so the resulting collection stays chronological.
        for (var i = page.Count - 1; i >= 0; i--)
            Messages.Insert(0, ToItem(page[i], undelivered));

        SetHasOlderMessages(page.Count == MessagesPerPage);
        return true;
    }

    private void SetHasOlderMessages(bool value)
    {
        if (_hasOlderMessages == value)
            return;

        _hasOlderMessages = value;
        OnPropertyChanged(nameof(HasOlderMessages));
    }

    private void LoadConversation()
    {
        Messages.Clear();
        SendError = "";
        SetHasOlderMessages(false);

        if (_chat is null || SelectedContact is null)
            return;

        var page = _chat.GetMessagesPage(SelectedContact.UserId, before: null, MessagesPerPage);
        var undelivered = _chat.GetUndeliveredIds(SelectedContact.UserId);

        foreach (var message in page)
            Messages.Add(ToItem(message, undelivered));

        SetHasOlderMessages(page.Count == MessagesPerPage);
    }

    private ChatItem ToItem(Message message, HashSet<Guid> undelivered)
    {
        var mine = message.SenderId == _chat!.UserId;
        var status = !mine ? "" : undelivered.Contains(message.Id) ? "sending…" : "delivered";
        var item = new ChatItem(message, message.SentAt.ToLocalTime().ToString("dd MMM HH:mm"), mine, status);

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
            Messages.Add(ToItem(message, new HashSet<Guid> { message.Id }));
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
            if (Messages.Any(i => i.Id == message.Id)) return;
            Messages.Add(ToItem(message, new HashSet<Guid>()));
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
    
    public async Task SendAttachmentAsync(string path)
    {
        if (_chat is null || SelectedContact is null)
            return;

        var contactId = SelectedContact.UserId;

        try
        {
            var message = await _chat.SendFileAsync(contactId, path);

            // The user may have changed contacts while the file was importing.
            if (SelectedContact?.UserId == contactId)
                Messages.Add(ToItem(message, new HashSet<Guid> { message.Id }));

            SendError = "";
        }
        catch (Exception ex)
        {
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
}