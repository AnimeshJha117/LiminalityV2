using System;
using CommunityToolkit.Mvvm.ComponentModel;
using LiminalityV2.App;
using LiminalityV2.Core;

namespace LiminalityV2.Desktop.ViewModels;

public sealed class SearchHitItem : ObservableObject
{
    private bool _isActive;

    public SearchHitItem(MessageSearchHit hit, string senderName, string query, bool isMine, bool isDateMarkerVisible)
    {
        Id = hit.Id;
        Cursor = hit.Cursor;
        SenderName = senderName;
        IsMine = isMine;

        LocalDate = hit.Cursor.SentAt.ToLocalTime().Date;
        DateMarkerText = $"— {LocalDate:dd MMM} —";
        IsDateMarkerVisible = isDateMarkerVisible;
        DateText = hit.Cursor.SentAt.ToLocalTime().ToString("HH:mm");
        IsFile = hit.Kind == MessageKind.File;
        IsText = !IsFile;

        if (IsFile && FileAttachment.TryParse(hit.Text, out var attachment))
        {
            FileDisplayName = FileNames.Sanitize(attachment.Name);
            FileSizeText = FormatSize(attachment.Size);
            Snippet = "";
        }
        else
        {
            FileDisplayName = "";
            FileSizeText = "";
            Snippet = NotificationPreview.Around(hit.Text, query, 80);
        }
    }

    public Guid Id { get; }
    public MessageCursor Cursor { get; }
    public string SenderName { get; }
    public bool IsMine { get; }
    public DateTime LocalDate { get; }
    public string DateMarkerText { get; }
    public bool IsDateMarkerVisible { get; }
    public string DateText { get; }
    public bool IsFile { get; }
    public bool IsText { get; }
    public string Snippet { get; }
    public string FileDisplayName { get; }
    public string FileSizeText { get; }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        var kb = bytes / 1024.0;
        return kb < 1024 ? $"{kb:0.#} KB" : $"{kb / 1024.0:0.#} MB";
    }
}