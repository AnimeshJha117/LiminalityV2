using CommunityToolkit.Mvvm.ComponentModel;
using LiminalityV2.App;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiminalityV2.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;

namespace LiminalityV2.Desktop.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    public string MyId { get; } = "";
    public string Status { get; } = "";
    private readonly ChatService? _chat;
    public ObservableCollection<Contact> Contacts { get; } = new();

    [ObservableProperty] private string _newContactId = "";
    [ObservableProperty] private string _newContactName = "";
    [ObservableProperty] private string _newContactHost = "";
    [ObservableProperty] private string _newContactPort = "";
    [ObservableProperty] private string _addContactError = "";
    [ObservableProperty] private string _relayStatus = "";
    
    private DispatcherTimer? _statusTimer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedContact))]
    [NotifyPropertyChangedFor(nameof(ChatTitle))]
    [NotifyPropertyChangedFor(nameof(CanType))]
    private Contact? _selectedContact;
    
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanType))]
    private bool _isSyncing;

    public bool CanType => HasSelectedContact && !IsSyncing;

    [ObservableProperty] private string _draftText = "";
    [ObservableProperty] private string _sendError = "";

    public ObservableCollection<ChatItem> Messages { get; } = new();
    public bool HasSelectedContact => SelectedContact is not null;
    public string ChatTitle => SelectedContact?.DisplayName ?? "Select a contact";
    
    public MainViewModel()
    {
        MyId = "design-time id";
    }

    public MainViewModel(ChatService chat, string listenInfo)
    {
        _chat = chat;
        MyId = chat.UserId;
        Status = listenInfo;
        ReloadContacts();

        chat.MessageReceived += OnMessageReceived;
        chat.SyncStarted += _ => Dispatcher.UIThread.Post(UpdateSyncState);
        chat.SyncFinished += (contactId, recovered) => Dispatcher.UIThread.Post(() => OnSyncFinished(contactId, recovered));
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _statusTimer.Tick += (_, _) => RefreshStatuses();
        _statusTimer.Start();
        
        RefreshStatuses();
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

        // The address is optional, but host and port go together.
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
    }

    private void ReloadContacts()
    {
        var selectedId = SelectedContact?.UserId;
        Contacts.Clear();
        if (_chat is null) return;
        foreach (var contact in _chat.GetContacts()) Contacts.Add(contact);

        // Clearing the list drops the selection, so restore it
        SelectedContact = Contacts.FirstOrDefault(c => c.UserId == selectedId);
    }
    
    partial void OnSelectedContactChanged(Contact? value)
    {
        LoadConversation();
        UpdateSyncState();
    }

    private void UpdateSyncState() => IsSyncing = _chat is not null && SelectedContact is not null && _chat.IsSyncing(SelectedContact.UserId);

    private void OnSyncFinished(string contactId, int recovered)
    {
        UpdateSyncState();

        // Restored messages need to show up, so reload the open conversation.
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

    // Called on a background thread by ChatService, so hop to the UI thread first.
    private void OnMessageReceived(Message message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (SelectedContact is null || message.SenderId != SelectedContact.UserId) return;
            if (Messages.Any(i => i.Id == message.Id)) return; // already loaded
            Messages.Add(ToItem(message, new HashSet<Guid>()));
        });
    }

    private void RefreshStatuses()
    {
        if (_chat is null) return;

        RelayStatus = !_chat.HasRelay ? "Relay: not configured" : _chat.RelayConnected ? "Relay connected" : "Relay: connecting…";
        UpdateSyncState();

        if (SelectedContact is null) return;

        var undelivered = _chat.GetUndeliveredIds(SelectedContact.UserId);
        foreach (var item in Messages.Where(i => i.IsMine))
            item.Status = undelivered.Contains(item.Id) ? "sending…" : "delivered";
    }
}
