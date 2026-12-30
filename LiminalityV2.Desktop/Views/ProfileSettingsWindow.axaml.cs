using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using LiminalityV2.Desktop.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace LiminalityV2.Desktop.Views;

public partial class ProfileSettingsWindow : Window
{
    public ProfileSettingsWindow()
    {
        InitializeComponent();
        Closing += (_, _) => (DataContext as ProfileSettingsViewModel)?.CancelChanges();
    }
    
    private void ResizeTop_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.North, e);
    private void ResizeBottom_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.South, e);
    private void ResizeLeft_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.West, e);
    private void ResizeRight_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.East, e);
    private void ResizeTopLeft_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.NorthWest, e);
    private void ResizeTopRight_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.NorthEast, e);
    private void ResizeBottomLeft_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.SouthWest, e);
    private void ResizeBottomRight_PointerPressed(object? sender, PointerPressedEventArgs e) => BeginResizeDrag(WindowEdge.SouthEast, e);
    
    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Button || (e.Source is Visual visual && visual.GetVisualAncestors().Any(ancestor => ancestor is Button)))
        { return; }

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }
    
    private async void CopyMyId_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProfileSettingsViewModel vm && Clipboard is { } clipboard)
            await clipboard.SetTextAsync(vm.Main.MyId);
    }

    private async void ChooseAvatar_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ProfileSettingsViewModel vm) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose profile picture",
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.ImageAll]
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            vm.SetAvatarPath(path);
    }
    
    private async void ChooseBackground_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ProfileSettingsViewModel vm) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose chat background",
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.ImageAll]
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            vm.SetBackgroundImagePath(path);
    }

    private async void ImportTheme_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ProfileSettingsViewModel vm) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import theme preset",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON theme") { Patterns = ["*.json"] }]
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            vm.ImportTheme(path);
    }

    private async void ExportTheme_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ProfileSettingsViewModel vm) return;

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export theme preset",
            SuggestedFileName = $"{vm.ThemeName}.json",
            DefaultExtension = "json",
            FileTypeChoices = [new FilePickerFileType("JSON theme") { Patterns = ["*.json"] }]
        });

        if (file?.TryGetLocalPath() is { } path)
            vm.ExportTheme(path);
    }
    
    private void CloseWindow_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}