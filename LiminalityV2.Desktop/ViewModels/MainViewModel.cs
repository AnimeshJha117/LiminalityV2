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
        AddContactError = "";
        IsAddContactOpen = true;
    }

    [RelayCommand]
    private void CloseAddContact()
    {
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
    private void AddContact()
    {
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
            if (!NotificationPolicy.ShouldNotify(_isWindowActive, SelectedContact?.UserId, message.SenderId)) return;

            var contact = Contacts.FirstOrDefault(c => c.UserId == message.SenderId);
            if (contact is null) return;

            ItemFor(contact).UnreadCount++;
            OnPropertyChanged(nameof(TotalUnread));

            var preview = NotificationPreview.Of(message.Text);
            _notifier?.Notify(new NotificationInfo(
                contact.UserId, contact.DisplayName, preview.Length > 0 ? preview : "New message"));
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
        LoadConversation();
    }

    private void UpdateSyncState() => IsSyncing = _chat is not null && SelectedContact is not null && _chat.IsSyncing(SelectedContact.UserId);

    private void OnSyncFinished(string contactId, int recovered)
    {
        UpdateSyncState();
        if (recovered > 0 && SelectedContact?.UserId == contactId) LoadConversation();
    }

    private void LoadConversation()
    {
        Messages.Clear();
        SendError = "";
        if (_chat is null || SelectedContact is null) return;

        var undelivered = _chat.GetUndeliveredIds(SelectedContact.UserId);
        foreach (var message in _chat.GetConversation(SelectedContact.UserId))
            Messages.Add(ToItem(message, undelivered));
    }

    private ChatItem ToItem(Message message, HashSet<Guid> undelivered)
    {
        var mine = message.SenderId == _chat!.UserId;
        var status = !mine ? "" : undelivered.Contains(message.Id) ? "sending…" : "delivered";
        return new ChatItem(message.Id, message.Text, message.SentAt.ToLocalTime().ToString("dd MMM HH:mm"), mine, status);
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
}