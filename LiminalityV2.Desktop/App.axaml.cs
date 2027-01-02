using Avalonia;
using System;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LiminalityV2.Desktop.ViewModels;
using LiminalityV2.Desktop.Views;
using System.Threading.Tasks;
using System.Linq;
using Avalonia.Controls;
using LiminalityV2.App;
using LiminalityV2.Crypto;
using LiminalityV2.Desktop.Services;
using LiminalityV2.Desktop.Models;

namespace LiminalityV2.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The app only quits when asked to, not when the last window closes.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var args = desktop.Args ?? Array.Empty<string>();
            var locations = StorageLocations.Resolve(args);
            var store = AppHost.OpenIdentityStore(args);

            // Normal start: use the saved identity. First run, or --new-identity: set one up.
            var existing = args.Contains("--new-identity") ? null : store.Load();
            if (existing is not null)
            {
                ShowMain(desktop, args, existing, show: false);
            }
            else
            {
                var setup = new SetupViewModel(new IdentitySetup(store), locations, new DpapiKeyProtector());
                var setupWindow = new SetupWindow { DataContext = setup };
                setupWindow.Closed += (_, _) =>
                {
                    if (!setup.Completed.IsCompleted) desktop.Shutdown(); // closed without finishing
                };
                
                desktop.MainWindow = setupWindow;
                _ = ContinueAfterSetupAsync(desktop, args, setup, setupWindow);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
    
    private static async Task ContinueAfterSetupAsync(IClassicDesktopStyleApplicationLifetime desktop, string[] args, SetupViewModel setup, Window setupWindow)
    {
        var identity = await setup.Completed;
        ShowMain(desktop, args, identity, show: true);
        setupWindow.Close();
    }

    private static void ShowMain(IClassicDesktopStyleApplicationLifetime desktop, string[] args, Identity identity, bool show)
    {
        var host = AppHost.Create(args, identity);

        var themeService = new ThemeService(host.DataDir);
        var uiStateService = new UiStateService(host.DataDir);
        ISoundPlayer sound = OperatingSystem.IsWindows() ? new NAudioSoundPlayer() : new NoSoundPlayer();
        MainWindow? main = null;
        var toasts = new ToastNotifier(sound, contactId =>
        {
            if (main is null) return;
            RestoreWindow(main);                                         // bring the window back from the tray
            (main.DataContext as MainViewModel)?.OpenContact(contactId); // and jump to that chat
        });

        var networkSettingsService = new NetworkSettingsService(host.DataDir);
        var viewModel = new MainViewModel(host.Chat, host.ListenInfo, host.ActiveRelayAddress, themeService, uiStateService, toasts, networkSettingsService,
            host.NetworkSettings,
            host.RelayCommandLineOverride,
            host.ListenCommandLineOverride);
        
        sound.Volume = viewModel.UiState.NotificationVolumePercent / 100f;

        viewModel.UiState.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(UiState.NotificationVolumePercent))
                return;

            sound.Volume = viewModel.UiState.NotificationVolumePercent / 100f;
        };
        
        main = new MainWindow
        {
            DataContext = viewModel,
            FilesDir = host.FilesDir
        };

        // The X button hides the window to the tray instead of quitting, so the app keeps
        // receiving messages. The tray menu's Exit closes it.
        main.Closing += (_, e) =>
        {
            if (e.CloseReason != WindowCloseReason.WindowClosing) return;
            e.Cancel = true;
            viewModel.SetWindowActive(false);
            main.Hide();
        };
        desktop.MainWindow = main;

        var tray = CreateTrayIcon(desktop, main, viewModel);
        desktop.Exit += (_, _) =>
        {
            tray.Dispose();
            toasts.Dispose();
            sound.Dispose();
            Task.Run(() => host.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(5));
        };

        if (show) main.Show();
    }

    private static void RestoreWindow(Window window)
    {
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private static TrayIcon CreateTrayIcon(IClassicDesktopStyleApplicationLifetime desktop, MainWindow main, MainViewModel viewModel)
    {
        var open = new NativeMenuItem("Open");
        open.Click += (_, _) => RestoreWindow(main);
        var exit = new NativeMenuItem("Exit");
        exit.Click += (_, _) => desktop.Shutdown();

        var tray = new TrayIcon
        {
            Icon = main.Icon,
            ToolTipText = "LiminalityV2",
            Menu = new NativeMenu { open, exit },
            IsVisible = true
        };
        
        tray.Clicked += (_, _) => RestoreWindow(main);
        TrayIcon.SetIcons(Application.Current!, new TrayIcons { tray });

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.TotalUnread)) return;
            tray.ToolTipText = viewModel.TotalUnread > 0
                ? $"LiminalityV2 ({viewModel.TotalUnread} unread)" : "LiminalityV2";
        };
        
        return tray;
    }
}