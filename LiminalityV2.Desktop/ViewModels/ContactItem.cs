using CommunityToolkit.Mvvm.ComponentModel;
using LiminalityV2.Core;

namespace LiminalityV2.Desktop.ViewModels;

// A contact as the list shows it: the contact plus how many unread messages it has.
public sealed class ContactItem : ObservableObject
{
    private Contact _contact;
    private int _unreadCount;

    public ContactItem(Contact contact) => _contact = contact;

    public Contact Contact
    {
        get => _contact;
        set
        {
            if (SetProperty(ref _contact, value)) OnPropertyChanged(nameof(DisplayName)); // a rename
        }
    }

    public string UserId => _contact.UserId;
    public string DisplayName => _contact.DisplayName;

    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            if (!SetProperty(ref _unreadCount, value)) return;
            OnPropertyChanged(nameof(HasUnread));
            OnPropertyChanged(nameof(UnreadText));
        }
    }

    public bool HasUnread => _unreadCount > 0;
    public string UnreadText => _unreadCount > 9 ? "9+" : _unreadCount.ToString();
    
    private string? _avatarPath;
    public string? AvatarPath
    {
        get => _avatarPath;
        set => SetProperty(ref _avatarPath, value);
    }
}