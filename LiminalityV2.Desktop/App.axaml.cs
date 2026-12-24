using Avalonia;
using System;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LiminalityV2.Desktop.ViewModels;
using LiminalityV2.Desktop.Views;
using System.Threading.Tasks;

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
            var host = AppHost.Create(desktop.Args ?? Array.Empty<string>());
            desktop.Exit += (_, _) => Task.Run(() => host.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(3));

            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel(host.Chat, host.ListenInfo)
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}