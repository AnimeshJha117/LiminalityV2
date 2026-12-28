using CommunityToolkit.Mvvm.ComponentModel;

namespace LiminalityV2.Desktop.ViewModels;

public partial class ToastViewModel : ObservableObject
{
    public ToastViewModel(string contactId, string displayName, string text)
    {
        ContactId = contactId;
        _displayName = displayName;
        _text = text;
    }

    public string ContactId { get; }

    [ObservableProperty] private string _displayName;
    [ObservableProperty] private string _text;
}