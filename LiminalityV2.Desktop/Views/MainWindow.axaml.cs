using System;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using LiminalityV2.Desktop.ViewModels;
using Avalonia.Threading;

namespace LiminalityV2.Desktop.Views;

public partial class MainWindow : Window
{
    private ProfileSettingsWindow? _settingsWindow;
    public MainWindow()
    {
        InitializeComponent();
        Activated += (_, _) => (DataContext as MainViewModel)?.SetWindowActive(true);
        Deactivated += (_, _) => (DataContext as MainViewModel)?.SetWindowActive(false);
    }
    
    private async void CopyContactId_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.SelectedContact is { } contact && Clipboard is { } clipboard)
            await clipboard.SetTextAsync(contact.UserId);
    }

    private void UserCard_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new ProfileSettingsWindow
        {
            DataContext = new ProfileSettingsViewModel(vm)
        };
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show(this);
    }
    
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel vm)
        {
            vm.Messages.CollectionChanged += (_, _) =>
            {
                if (vm.Messages.Count == 0) return;
                Dispatcher.UIThread.Post(() => MessageList.ScrollIntoView(vm.Messages[^1]), DispatcherPriority.Background);
            };
            
            var baseTitle = Title ?? "LiminalityV2";
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.TotalUnread))
                    Title = vm.TotalUnread > 0 ? $"({vm.TotalUnread}) {baseTitle}" : baseTitle;
            };
        }
    }
}