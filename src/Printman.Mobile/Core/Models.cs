namespace Printman.Mobile.Core;

public sealed record ServerConfig(
    string Id,
    string Name,
    string Url,
    string Pin,
    bool IsDefault,
    long AddedAt);

public sealed record PaperSize(
    string Name,
    double WidthMm,
    double HeightMm,
    string? Keyword = null,
    int? RawKind = null);

public sealed class Printer
{
    public string Name { get; init; } = "Printer";
    public bool IsDefault { get; init; }
    public string Status { get; init; } = "Ready";
    public string? PortName { get; init; }
    public string? DriverName { get; init; }
    public bool SupportsColor { get; init; }
    public bool CanDuplex { get; init; }
    public IReadOnlyList<PaperSize> PaperSizes { get; init; } = Array.Empty<PaperSize>();
    public IReadOnlyList<string> Resolutions { get; init; } = Array.Empty<string>();

    public bool IsOffline =>
        Status.Contains("offline", StringComparison.OrdinalIgnoreCase) ||
        Status.Contains("unavailable", StringComparison.OrdinalIgnoreCase) ||
        Status.Contains("not available", StringComparison.OrdinalIgnoreCase);
}

public sealed record PrinterStatusInfo(
    string PrinterName = "",
    string StatusText = "Ready",
    bool IsOnline = true,
    bool HasError = false,
    bool IsPaperJam = false,
    bool IsOutOfPaper = false,
    bool IsDoorOpen = false,
    bool IsBusy = false,
    bool IsPaused = false,
    int QueuedJobCount = 0)
{
    public PrinterStatusKind Kind =>
        !IsOnline ? PrinterStatusKind.Offline :
        IsPaperJam ? PrinterStatusKind.PaperJam :
        IsOutOfPaper ? PrinterStatusKind.OutOfPaper :
        IsDoorOpen ? PrinterStatusKind.DoorOpen :
        IsPaused ? PrinterStatusKind.Paused :
        HasError ? PrinterStatusKind.Error :
        IsBusy ? PrinterStatusKind.Busy :
        PrinterStatusKind.Ready;
}

public enum PrinterStatusKind { Ready, Offline, Error, PaperJam, OutOfPaper, Paused, Busy, DoorOpen }

public enum JobStatusKind
{
    Queued, Spooling, Printing, Paused, Error, PaperJam, PaperOut, Offline, Deleting, Completed, Unknown
}

public sealed record PrintJob(
    int JobId,
    string? PipelineJobId,
    string? PrinterName,
    string DocumentName,
    string? UserName,
    int TotalPages,
    int PagesPrinted,
    long SizeBytes,
    string? SubmittedAt,
    int StatusCode,
    string StatusDescription,
    bool IsPipeline,
    bool CanCancel)
{
    public string CancelTarget =>
        !string.IsNullOrWhiteSpace(PipelineJobId) ? PipelineJobId! : JobId.ToString();

    public JobStatusKind StatusKind => StatusCode switch
    {
        0 => JobStatusKind.Queued,
        1 => JobStatusKind.Spooling,
        2 => JobStatusKind.Printing,
        3 => JobStatusKind.Paused,
        4 => JobStatusKind.Error,
        5 => JobStatusKind.PaperJam,
        6 => JobStatusKind.PaperOut,
        7 => JobStatusKind.Offline,
        8 => JobStatusKind.Deleting,
        9 => JobStatusKind.Completed,
        _ => JobStatusKind.Unknown,
    };
}

public sealed record QueueSnapshot(
    string? Printer,
    PrinterStatusInfo? Status,
    IReadOnlyList<PrintJob> Jobs);

public sealed record PrintEvent(
    string? Id,
    string Type,
    string? BatchId,
    string? BatchState,
    string? JobId,
    string? FileName,
    string? Printer,
    string Message,
    int? PagesPrinted,
    int? TotalPages,
    string? Timestamp);

public sealed record UploadResponse(
    string FileId,
    string FileName,
    long FileSize,
    int PageCount,
    bool IsDuplicate,
    string Extension);

public sealed record PrintRequestItem(
    string FileId,
    string? Pages,
    int Copies,
    string? PaperSize,
    string? Orientation,
    string? Duplex,
    string? Color);

public sealed record PrintSubmissionResponse(
    string Status,
    int Position,
    int Count,
    string? BatchId,
    string? ClientRequestId);

public sealed record BatchStatus(
    string BatchId,
    string? ClientRequestId,
    string? Printer,
    string State,
    string? Message,
    int ItemCount,
    int PagesPrinted)
{
    public bool IsTerminal => State is "completed" or "failed" or "canceled";
}

public sealed record ServerTestInfo(
    string ServerVersion,
    string Platform,
    int PrinterCount,
    Capabilities Capabilities,
    bool AuthRequired);

public sealed record Capabilities(
    int ApiVersion = 1,
    string ServerVersion = "unknown",
    string Platform = "unknown",
    bool AuthRequired = false,
    int MaxUploadMb = 50,
    long MaxUploadBytes = 50L * 1024L * 1024L,
    IReadOnlyList<string>? SupportedExtensions = null,
    IReadOnlyDictionary<string, bool>? Features = null,
    bool ExtendedApi = false)
{
    public static readonly IReadOnlyList<string> LegacyExtensions = new[]
    {
        ".pdf", ".png", ".jpg", ".jpeg", ".bmp", ".tiff", ".tif",
        ".txt", ".log", ".csv", ".json", ".md", ".pwg", ".urf",
    };

    public IReadOnlyList<string> Extensions => SupportedExtensions ?? LegacyExtensions;
    public IReadOnlyDictionary<string, bool> FeatureMap => Features ?? new Dictionary<string, bool>();

    public bool SupportsExtension(string extension)
    {
        var ext = extension.StartsWith('.') ? extension.ToLowerInvariant() : "." + extension.ToLowerInvariant();
        foreach (var item in Extensions)
        {
            if (item.Equals(ext, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public bool Supports(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        return dot >= 0 && SupportsExtension(fileName[dot..]);
    }

    public bool Feature(string name) => FeatureMap.TryGetValue(name, out var value) && value;

    public static Capabilities Legacy(int maxUploadMb = 50, bool authRequired = false)
    {
        var mb = Math.Max(1, maxUploadMb);
        return new Capabilities(
            ApiVersion: 1,
            ServerVersion: "unknown",
            Platform: "unknown",
            AuthRequired: authRequired,
            MaxUploadMb: mb,
            MaxUploadBytes: mb * 1024L * 1024L,
            SupportedExtensions: LegacyExtensions,
            Features: new Dictionary<string, bool>(),
            ExtendedApi: false);
    }
}

public sealed record SavedPrintOptions(
    int Copies = 1,
    string Pages = "all",
    string? Paper = null,
    string Orientation = "auto",
    string Duplex = "default",
    string Color = "default",
    bool Remember = true);

public sealed record LogEntry(
    string Id,
    long Timestamp,
    string Type,
    string Message,
    string? Printer = null,
    string? ServerId = null,
    string Source = "app");

public sealed class PersistedPrintJob
{
    public string PrintJobId { get; init; } = "";
    public string ServerId { get; init; } = "";
    public string PrinterName { get; init; } = "";
    public string ClientRequestId { get; init; } = "";
    public string? BatchId { get; init; }
    public string FileName { get; init; } = "document.pdf";
    public long CreatedAt { get; init; }
}
