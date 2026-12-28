using System;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using LiminalityV2.Desktop.ViewModels;
using Avalonia.Threading;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Avalonia.Input;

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
    
    private void ResizeTop_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.North, e);
    private void ResizeBottom_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.South, e);
    private void ResizeLeft_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.West, e);
    private void ResizeRight_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.East, e);
    private void ResizeTopLeft_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.NorthWest, e);
    private void ResizeTopRight_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.NorthEast, e);
    private void ResizeBottomLeft_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.SouthWest, e);
    private void ResizeBottomRight_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.SouthEast, e);
    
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
                Dispatcher.UIThread.Post(() => MessageList.ScrollIntoView(vm.Messages[^1]),
                    DispatcherPriority.Background);
            };

            var baseTitle = Title ?? "LiminalityV2";
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.TotalUnread))
                    Title = vm.TotalUnread > 0 ? $"({vm.TotalUnread}) {baseTitle}" : baseTitle;
            };
        }
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Let title-bar buttons receive their normal click.
        if (e.Source is Button || (e.Source is Visual visual && visual.GetVisualAncestors().Any(ancestor => ancestor is Button)))
        { return; }

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void ToggleMaximize_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void CloseToTray_Click(object? sender, RoutedEventArgs e)
    {
        // App.axaml.cs cancels this close and hides the window to the tray.
        Close();
    }
}