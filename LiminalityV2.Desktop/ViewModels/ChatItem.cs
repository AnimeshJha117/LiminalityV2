using System;
using Avalonia.Layout;
using CommunityToolkit.Mvvm.ComponentModel;

namespace LiminalityV2.Desktop.ViewModels;

// One row in the conversation. Status is observable so "sending…" can become
// "delivered" on screen without rebuilding the list.
public sealed class ChatItem : ObservableObject
{
    private string _status;

    public ChatItem(Guid id, string text, string time, bool isMine, string status)
    {
        Id = id;
        Text = text;
        Time = time;
        IsMine = isMine;
        _status = status;
    }

    public Guid Id { get; }
    public string Text { get; }
    public string Time { get; }
    public bool IsMine { get; }
    public HorizontalAlignment Alignment => IsMine ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }
}