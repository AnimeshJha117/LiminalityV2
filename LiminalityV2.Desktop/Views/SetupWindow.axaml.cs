using Avalonia.Controls;
using Avalonia.Platform.Storage;
using LiminalityV2.Desktop.ViewModels;
using Avalonia.Interactivity;

namespace LiminalityV2.Desktop.Views;

public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
    }
    
    private async void ChooseDataDirectory_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SetupViewModel vm)
            return;

        var folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = "Choose app data folder",
                AllowMultiple = false
            });

        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            vm.DataDirectoryDraft = path;
    }

    private async void ChooseFilesDirectory_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SetupViewModel vm)
            return;

        var folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = "Choose attachments folder",
                AllowMultiple = false
            });

        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            vm.FilesDirectoryDraft = path;
    }
}