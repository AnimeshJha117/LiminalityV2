namespace LiminalityV2.App;

public enum FileTransferState { Downloading, Completed, Failed }

// The latest known state of one file download. `Error` is text the window can show.
public sealed record FileTransferStatus(string Sha256, FileTransferState State, long BytesDone, long TotalBytes, string? Error = null);