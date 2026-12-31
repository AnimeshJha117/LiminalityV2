using System;
using Avalonia.Layout;
using CommunityToolkit.Mvvm.ComponentModel;
using LiminalityV2.App;
using LiminalityV2.Core;

namespace LiminalityV2.Desktop.ViewModels;

public sealed class ChatItem : ObservableObject
{
    private string _status;
    private bool _isAvailable;
    private string? _localFilePath;
    private FileTransferStatus? _transferStatus;

    public ChatItem(Message message, string time, bool isMine, string status)
    {
        Message = message;
        Id = message.Id;
        Text = message.Text;
        Time = time;
        IsMine = isMine;
        _status = status;

        if (FileAttachment.TryParse(message.Text, out var attachment))
            Attachment = attachment;
    }

    public Message Message { get; }
    public Guid Id { get; }
    public string Text { get; }
    public string Time { get; }
    public bool IsMine { get; }

    public FileAttachment? Attachment { get; }
    public bool IsFile => Attachment is not null;
    public bool IsNotFile => Attachment is null;
    public string AttachmentDisplayName => Attachment is null ? "" : FileNames.Sanitize(Attachment.Name);
    public bool IsDangerousAttachment => Attachment is not null && FileNames.IsDangerous(Attachment.Name);

    public bool IsAvailable => _isAvailable;
    public string? LocalFilePath => _localFilePath;
    public bool IsImagePreviewVisible => Attachment?.Kind == FileKind.Image && IsAvailable && !string.IsNullOrEmpty(LocalFilePath);
    public bool IsImageAttachment => Attachment?.Kind == FileKind.Image;
    public bool ShowImagePlaceholder => IsImageAttachment && !IsImagePreviewVisible;
    public string FileSizeText => Attachment is null ? "" : FormatSize(Attachment.Size);

    public bool ShowDownloadButton => IsFile && !IsAvailable;
    public bool IsDownloading => _transferStatus?.State == FileTransferState.Downloading;
    public bool IsDownloadEnabled => !IsDownloading;
    public string DownloadButtonText => _transferStatus?.State == FileTransferState.Failed ? "Retry" : "Download";
    public string AttachmentActionText => IsAvailable ? "Save as" : _transferStatus?.State == FileTransferState.Failed ? "Retry" : "Download";

    public double TransferPercent =>
        _transferStatus is { TotalBytes: > 0 } transfer ? Math.Clamp(transfer.BytesDone * 100.0 / transfer.TotalBytes, 0, 100) : 0;

    public string TransferError =>
        _transferStatus?.State == FileTransferState.Failed ? _transferStatus.Error ?? "Transfer failed." : "";

    public bool HasTransferError => _transferStatus?.State == FileTransferState.Failed;
    public HorizontalAlignment Alignment => IsMine ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    private bool _isCopyButtonVisible;
    private bool _isHighlighted;
    public bool IsNotRetryAction => !HasTransferError;

    public bool IsHighlighted
    {
        get => _isHighlighted;
        set => SetProperty(ref _isHighlighted, value);
    }

    public bool IsCopyButtonVisible
    {
        get => _isCopyButtonVisible;
        set => SetProperty(ref _isCopyButtonVisible, value);
    }
    
    private bool _isDateMarkerVisible;

    public string DateMarkerText => $"— {Message.SentAt.ToLocalTime():dd MMM} —";

    public bool IsDateMarkerVisible
    {
        get => _isDateMarkerVisible;
        set => SetProperty(ref _isDateMarkerVisible, value);
    }
    
    public bool IsDelivered => Status == "delivered";
    public bool IsSending => Status == "sending…";
    public string Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(IsDelivered));
                OnPropertyChanged(nameof(IsSending));
            }
        }
    }

    public void SetFileState(bool isAvailable, string? localFilePath, FileTransferStatus? transferStatus)
    {
        SetProperty(ref _isAvailable, isAvailable, nameof(IsAvailable));
        SetProperty(ref _localFilePath, localFilePath, nameof(LocalFilePath));
        SetProperty(ref _transferStatus, transferStatus, nameof(TransferPercent));

        OnPropertyChanged(nameof(IsImagePreviewVisible));
        OnPropertyChanged(nameof(ShowImagePlaceholder));
        OnPropertyChanged(nameof(ShowDownloadButton));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(IsDownloadEnabled));
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(TransferError));
        OnPropertyChanged(nameof(HasTransferError));
        OnPropertyChanged(nameof(AttachmentActionText));
        OnPropertyChanged(nameof(IsNotRetryAction));
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";

        var kb = bytes / 1024.0;
        if (kb < 1024)
            return $"{kb:0.#} KB";

        return $"{kb / 1024.0:0.#} MB";
    }
}