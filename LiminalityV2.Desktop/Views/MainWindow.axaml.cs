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
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using LiminalityV2.Core;
using LiminalityV2.App;

namespace LiminalityV2.Desktop.Views;

public partial class MainWindow : Window
{
    private ProfileSettingsWindow? _settingsWindow;
    private bool _isRestoringHistoryScroll;
    private ScrollViewer? _messageScrollViewer;
    public string FilesDir { get; set; } = "";

    public MainWindow()
    {
        InitializeComponent();
        
        _copyButtonHideTimer.Tick += (_, _) =>
        {
            _copyButtonHideTimer.Stop();

            if (_hoveredCopyItem is { } item)
            {
                item.IsCopyButtonVisible = false;
                _hoveredCopyItem = null;
            }
        };
        
        Opened += (_, _) =>
        {
            _messageScrollViewer = MessageList.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            if (_messageScrollViewer is { } scroll)
            {
                scroll.ScrollChanged += (_, _) =>
                {
                    if (!_isRestoringHistoryScroll)
                        UpdateJumpToLatestVisibility(scroll);
                    LoadOlderAtTop(scroll);
                    LoadNewerAtBottom(scroll);
                };
            }
        };
        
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
    private ChatItem? _hoveredCopyItem;
    private readonly DispatcherTimer _copyButtonHideTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    
    private async void CopyContactId_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.SelectedContact is { } contact && Clipboard is { } clipboard)
            await clipboard.SetTextAsync(contact.UserId);
    }
    
    private void MessageRow_PointerEntered(object? sender, PointerEventArgs e)
    {
        if ((sender as Control)?.DataContext is not ChatItem item)
            return;

        _copyButtonHideTimer.Stop();

        if (_hoveredCopyItem is { } previous && previous != item)
            previous.IsCopyButtonVisible = false;

        _hoveredCopyItem = item;
        item.IsCopyButtonVisible = true;
    }

    private void MessageRow_PointerExited(object? sender, PointerEventArgs e)
    {
        if ((sender as Control)?.DataContext is ChatItem item &&
            ReferenceEquals(_hoveredCopyItem, item))
        {
            _copyButtonHideTimer.Stop();
            _copyButtonHideTimer.Start();
        }
    }

    private async void CopyMessage_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ChatItem item } &&
            Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(item.Text);
        }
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
            var baseTitle = Title ?? "LiminalityV2";
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(MainViewModel.TotalUnread))
                    Title = vm.TotalUnread > 0 ? $"({vm.TotalUnread}) {baseTitle}" : baseTitle;

                if (args.PropertyName == nameof(MainViewModel.SelectedContact))
                    Dispatcher.UIThread.Post(ScrollToBottom, DispatcherPriority.Background);
            };

            vm.ScrollToMessageRequested += item =>
                Dispatcher.UIThread.Post(() => MessageList.ScrollIntoView(item), DispatcherPriority.Background);

            vm.ScrollToLatestRequested += () => Dispatcher.UIThread.Post(ScrollToBottom, DispatcherPriority.Background);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control) &&
            DataContext is MainViewModel vm && vm.HasSelectedContact)
        {
            vm.OpenSearchCommand.Execute(null);
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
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
    
    private async void AttachFiles_Click(object? sender, RoutedEventArgs e) 
    {
        if (DataContext is not MainViewModel vm || vm.SelectedContact is null)
            return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Attach files",
            AllowMultiple = true
        });

        foreach (var file in files)
        {
            if (file.TryGetLocalPath() is { } path)
                await vm.SendAttachmentAsync(path, ConfirmImageSendAsync);
        }
    }
    
    private void ChatArea_DragOver(object? sender, DragEventArgs e) 
    {
        e.DragEffects = e.DataTransfer.Formats.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }
    
    private async void ChatArea_Drop(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.SelectedContact is null)
            return;

        var files = e.DataTransfer.TryGetFiles();
        if (files is null)
            return;

        foreach (var file in files.OfType<IStorageFile>())
        {
            if (file.TryGetLocalPath() is { } path)
                await vm.SendAttachmentAsync(path, ConfirmImageSendAsync);
        }

        e.Handled = true;
    }

    private async void SaveAttachment_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm ||
            (sender as Control)?.DataContext is not ChatItem item ||
            item.Attachment is not { } attachment)
            return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save attachment as",
            SuggestedFileName = item.AttachmentDisplayName
        });

        if (file?.TryGetLocalPath() is not { } path)
            return;

        try
        {
            await vm.ExportAttachmentAsync(item, path);
        }
        catch (Exception ex)
        {
            vm.SendError = ex.Message;
        }
    }

    private async void OpenAttachment_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm ||
            (sender as Control)?.DataContext is not ChatItem item ||
            item.Attachment is not { } attachment ||
            !item.IsAvailable)
            return;

        var safeName = FileNames.Sanitize(attachment.Name);
        var extension = FileNames.ExtensionOf(safeName);

        if (FileNames.IsDangerous(safeName) && !await ConfirmExecutableOpenAsync(safeName))
            return;

        try
        {
            var openDirectory = Path.Combine(FilesDir, "Files");
            Directory.CreateDirectory(openDirectory);

            // The destination uses the validated hash, not the incoming file name.
            var destination = Path.Combine(
                openDirectory, attachment.Sha256 + extension);

            await vm.ExportAttachmentAsync(item, destination);
            Process.Start(new ProcessStartInfo(destination) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            vm.SendError = ex.Message;
        }
    }
    
    private async Task<bool> ConfirmExecutableOpenAsync(string fileName)
    {
        var dialog = new Window
        {
            Title = "Confirm opening file",
            Width = 440,
            Height = 210,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        var cancel = new Button { Content = "Cancel" };
        var openAnyway = new Button { Content = "Open anyway" };

        cancel.Click += (_, _) => dialog.Close(false);
        openAnyway.Click += (_, _) => dialog.Close(true);

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = $"This program or script can run code on your device:\n\n{fileName}\n\nOnly open it if you trust the sender.",
                    TextWrapping = TextWrapping.Wrap
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, openAnyway }
                } 
            } 
        };

        return await dialog.ShowDialog<bool>(this);
    }
    
    private void LoadOlderAtTop(ScrollViewer scroll)
    {
        if (_isRestoringHistoryScroll || scroll.Offset.Y > 24 || DataContext is not MainViewModel vm || !vm.HasOlderMessages)
            return;

        var oldOffset = scroll.Offset;
        var oldExtentHeight = scroll.Extent.Height;

        _isRestoringHistoryScroll = true;

        try
        {
            if (!vm.LoadOlderMessages())
            {
                _isRestoringHistoryScroll = false;
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                // Prepending increases the extent. Add that increase to the old offset
                // so the same existing messages stay at the same screen position.
                var addedHeight = Math.Max(0, scroll.Extent.Height - oldExtentHeight);
                scroll.Offset = new Vector(oldOffset.X, oldOffset.Y + addedHeight);

                _isRestoringHistoryScroll = false;
                UpdateJumpToLatestVisibility(scroll);
            }, DispatcherPriority.Background);
        }
        catch
        {
            _isRestoringHistoryScroll = false;
            throw;
        }
    }
    
    private void UpdateJumpToLatestVisibility(ScrollViewer scroll)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var bottomOffset = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
        vm.ShowJumpToLatest = bottomOffset - scroll.Offset.Y > 32;
    }

    private void LoadNewerAtBottom(ScrollViewer scroll)
    {
        var bottomOffset = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
        if (_isRestoringHistoryScroll || bottomOffset - scroll.Offset.Y > 24 || DataContext is not MainViewModel vm || !vm.HasNewerMessages)
            return;

        _isRestoringHistoryScroll = true;
        try
        {
            if (!vm.LoadNewerMessages())
            {
                _isRestoringHistoryScroll = false;
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                _isRestoringHistoryScroll = false;
                UpdateJumpToLatestVisibility(scroll);
            }, DispatcherPriority.Background);
        }
        catch
        {
            _isRestoringHistoryScroll = false;
            throw;
        }
    }

    private void ScrollToBottom()
    {
        if (_messageScrollViewer is not { } scroll)
            return;

        var bottomOffset = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
        scroll.Offset = new Vector(scroll.Offset.X, bottomOffset);
        UpdateJumpToLatestVisibility(scroll);
    }
    
    private async void AttachmentAction_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || (sender as Control)?.DataContext is not ChatItem item ||
            item.Attachment is null)
            return;

        if (!item.IsAvailable)
        {
            vm.DownloadAttachmentCommand.Execute(item);
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save attachment as",
            SuggestedFileName = item.AttachmentDisplayName
        });

        if (file?.TryGetLocalPath() is not { } path)
            return;

        try
        { await vm.ExportAttachmentAsync(item, path); }
        catch (Exception ex)
        { vm.SendError = ex.Message; }
    }
    
    private async Task<ImageSendChoice> ConfirmImageSendAsync(OptimizedImage optimized)
    {
        static string Fmt(long bytes) => bytes < 1024 ? $"{bytes} B"
            : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB"
            : $"{bytes / (1024.0 * 1024.0):0.#} MB";

        var dialog = new Window
        {
            Title = "Image optimization",
            Width = 420,
            Height = 190,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        var sendOptimized = new Button { Content = "Send stripped WebP" };
        var sendOriginal = new Button { Content = "Send original" };
        var cancel = new Button { Content = "Cancel" };

        sendOptimized.Click += (_, _) => dialog.Close(ImageSendChoice.SendOptimized);
        sendOriginal.Click += (_, _) => dialog.Close(ImageSendChoice.SendOriginal);
        cancel.Click += (_, _) => dialog.Close(ImageSendChoice.Cancel);

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = $"{optimized.FileName}\n\nOriginal: {Fmt(optimized.OriginalSize)}\nOptimized (metadata stripped): {Fmt(optimized.NewSize)}\n\nSavings were under 10%. How would you like to send it?",
                    TextWrapping = TextWrapping.Wrap
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, sendOriginal, sendOptimized }
                }
            }
        };

        return await dialog.ShowDialog<ImageSendChoice>(this);
    }
}