using Avalonia;
using System;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LiminalityV2.Desktop.ViewModels;
using LiminalityV2.Desktop.Views;
using System.Threading.Tasks;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using LiminalityV2.App;
using LiminalityV2.Crypto;
using LiminalityV2.Desktop.Views;
using LiminalityV2.Desktop.Services;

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
            var args = desktop.Args ?? Array.Empty<string>();
            var store = AppHost.OpenIdentityStore(args);

            // Normal start: use the saved identity. First run, or --new-identity: set one up.
            var existing = args.Contains("--new-identity") ? null : store.Load();
            if (existing is not null)
            {
                ShowMain(desktop, args, existing, show: false);
            }
            else
            {
                var setup = new SetupViewModel(new IdentitySetup(store));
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
        desktop.Exit += (_, _) => Task.Run(() => host.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(5));

        var themeService = new ThemeService(host.DataDir);
        var uiStateService = new UiStateService(host.DataDir);
        var main = new MainWindow { DataContext = new MainViewModel(host.Chat, host.ListenInfo, themeService, uiStateService) };
        desktop.MainWindow = main;
        if (show) main.Show();
    }
}