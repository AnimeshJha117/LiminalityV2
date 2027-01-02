using CommunityToolkit.Mvvm.ComponentModel;

namespace LiminalityV2.Desktop.Models;

public sealed partial class NetworkSettings : ObservableObject
{
    [ObservableProperty]
    private string _relay = "";

    [ObservableProperty]
    private bool _listenOnAllInterfaces;

    public void Normalize() { Relay = Relay?.Trim() ?? ""; }
}