using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using LiminalityV2.Desktop.Services;
using LiminalityV2.Desktop.ViewModels;

namespace LiminalityV2.Desktop.Views;

public partial class ToastWindow : Window
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(5);

    private readonly ToastViewModel _model;
    private readonly DispatcherTimer _timer = new() { Interval = Lifetime };
    private bool _dismissed;

    public string ContactId => _model.ContactId;
    public event Action<string>? Clicked;

    public ToastWindow() : this(new NotificationInfo("", "Name", "Message")) { } // designer only

    public ToastWindow(NotificationInfo info)
    {
        InitializeComponent();
        _model = new ToastViewModel(info.ContactId, info.DisplayName, info.Text);
        DataContext = _model;

        _timer.Tick += (_, _) => Dismiss();
        Opened += (_, _) => _timer.Start();
        PointerEntered += (_, _) => _timer.Stop();   // while you are reading it, it stays
        PointerExited += (_, _) => RestartTimer();
        PointerPressed += OnPointerPressed;
        CloseButton.Click += (_, _) => Dismiss();
        Closed += (_, _) => _timer.Stop();
    }

    // Another message from the same person: reuse this popup instead of stacking a new one.
    public void Update(NotificationInfo info)
    {
        _model.DisplayName = info.DisplayName;
        _model.Text = info.Text;
        RestartTimer();
    }

    public void Dismiss()
    {
        if (_dismissed) return;
        _dismissed = true;
        _timer.Stop();
        Close();
    }

    private void RestartTimer()
    {
        _timer.Stop();
        if (!IsPointerOver) _timer.Start();
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Clicked?.Invoke(ContactId);
        Dismiss();
    }
}