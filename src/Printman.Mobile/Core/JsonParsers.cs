using System.Globalization;
using System.Text.Json;

namespace Printman.Mobile.Core;

/// <summary>Tolerant JSON readers for the Printman HTTP API. Missing fields get safe defaults.</summary>
public static class JsonParsers
{
    public static string? OptStringAny(JsonElement o, string key, string? def = null)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null)
            return def;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => v.ToString(),
        };
    }

    public static int OptIntAny(JsonElement o, string key, int def = 0)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null)
            return def;
        switch (v.ValueKind)
        {
            case JsonValueKind.Number:
                if (v.TryGetInt32(out var i)) return i;
                return (int)v.GetDouble();
            case JsonValueKind.String:
                var trimmed = (v.GetString() ?? "").Trim();
                if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    return parsed;
                return StatusCodeFromName(trimmed) ?? def;
            case JsonValueKind.True:
                return 1;
            case JsonValueKind.False:
                return 0;
            default:
                return def;
        }
    }

    public static long OptLongAny(JsonElement o, string key, long def = 0L)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null)
            return def;
        if (v.ValueKind == JsonValueKind.Number)
        {
            if (v.TryGetInt64(out var l)) return l;
            return (long)v.GetDouble();
        }
        if (v.ValueKind == JsonValueKind.String &&
            long.TryParse((v.GetString() ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        return def;
    }

    public static bool OptBoolAny(JsonElement o, string key, bool def = false)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null)
            return def;
        switch (v.ValueKind)
        {
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Number:
                return v.TryGetInt32(out var n) ? n != 0 : v.GetDouble() != 0;
            case JsonValueKind.String:
                return (v.GetString() ?? "").Trim().ToLowerInvariant() switch
                {
                    "true" or "1" or "yes" => true,
                    "false" or "0" or "no" => false,
                    _ => def,
                };
            default:
                return def;
        }
    }

    public static double OptDoubleAny(JsonElement o, string key, double def = 0.0)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null)
            return def;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        if (v.ValueKind == JsonValueKind.String &&
            double.TryParse((v.GetString() ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        return def;
    }

    private static int? StatusCodeFromName(string name) => name.ToLowerInvariant() switch
    {
        "queued" => 0,
        "spooling" => 1,
        "printing" => 2,
        "paused" => 3,
        "error" => 4,
        "paperjam" or "paper_jam" => 5,
        "paperout" or "paper_out" => 6,
        "offline" => 7,
        "deleting" => 8,
        "completed" => 9,
        "unknown" => 10,
        _ => null,
    };

    public static string DefaultStatusDescription(int code) => code switch
    {
        0 => "Queued",
        1 => "Spooling",
        2 => "Printing",
        3 => "Paused",
        4 => "Error",
        5 => "Paper jam",
        6 => "Out of paper",
        7 => "Offline",
        8 => "Deleting",
        9 => "Completed",
        _ => "Unknown",
    };

    private static bool Has(JsonElement o, string key) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null;

    public static PaperSize ParsePaperSize(JsonElement o)
    {
        var name = OptStringAny(o, "name") ?? OptStringAny(o, "keyword") ?? "A4";
        var widthMm = OptDoubleAny(o, "widthMm");
        var heightMm = OptDoubleAny(o, "heightMm");
        if (widthMm <= 0) widthMm = OptDoubleAny(o, "widthHundredthsInch") * 0.254;
        if (heightMm <= 0) heightMm = OptDoubleAny(o, "heightHundredthsInch") * 0.254;
        if (widthMm <= 0) widthMm = 210.0;
        if (heightMm <= 0) heightMm = 297.0;
        int? rawKind = Has(o, "rawKind") ? OptIntAny(o, "rawKind") : null;
        return new PaperSize(name, widthMm, heightMm, OptStringAny(o, "keyword"), rawKind);
    }

    public static Printer ParsePrinter(JsonElement o)
    {
        var papers = new List<PaperSize>();
        if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty("supportedPaperSizes", out var paperArray) &&
            paperArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in paperArray.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object) papers.Add(ParsePaperSize(item));
            }
        }

        var resolutions = new List<string>();
        if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty("supportedResolutions", out var resArray) &&
            resArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in resArray.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object)
                {
                    var x = OptIntAny(entry, "x");
                    var y = OptIntAny(entry, "y");
                    if (x > 0 && y > 0) resolutions.Add($"{x}x{y}");
                }
                else if (entry.ValueKind == JsonValueKind.String)
                {
                    resolutions.Add(entry.GetString() ?? "");
                }
            }
        }

        return new Printer
        {
            Name = OptStringAny(o, "name") ?? "Printer",
            IsDefault = OptBoolAny(o, "isDefault"),
            Status = OptStringAny(o, "status") ?? "Ready",
            PortName = OptStringAny(o, "portName"),
            DriverName = OptStringAny(o, "driverName"),
            SupportsColor = OptBoolAny(o, "supportsColor"),
            CanDuplex = OptBoolAny(o, "canDuplex"),
            PaperSizes = papers,
            Resolutions = resolutions,
        };
    }

    public static List<Printer> ParsePrinters(JsonElement array)
    {
        var result = new List<Printer>();
        if (array.ValueKind != JsonValueKind.Array) return result;
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object) result.Add(ParsePrinter(item));
        }
        return result;
    }

    public static PrinterStatusInfo ParsePrinterStatus(JsonElement o) => new(
        PrinterName: OptStringAny(o, "printerName") ?? "",
        StatusText: OptStringAny(o, "statusText") ?? "Ready",
        IsOnline: OptBoolAny(o, "isOnline", true),
        HasError: OptBoolAny(o, "hasError"),
        IsPaperJam: OptBoolAny(o, "isPaperJam"),
        IsOutOfPaper: OptBoolAny(o, "isOutOfPaper"),
        IsDoorOpen: OptBoolAny(o, "isDoorOpen"),
        IsBusy: OptBoolAny(o, "isBusy"),
        IsPaused: OptBoolAny(o, "isPaused"),
        QueuedJobCount: OptIntAny(o, "queuedJobCount"));

    public static PrintJob ParsePrintJob(JsonElement o)
    {
        var code = OptIntAny(o, "statusCode");
        return new PrintJob(
            JobId: OptIntAny(o, "jobId"),
            PipelineJobId: (OptStringAny(o, "pipelineJobId") is { Length: > 0 } p && p != "null") ? p : null,
            PrinterName: OptStringAny(o, "printerName"),
            DocumentName: OptStringAny(o, "documentName") ?? "Document",
            UserName: OptStringAny(o, "userName"),
            TotalPages: OptIntAny(o, "totalPages"),
            PagesPrinted: OptIntAny(o, "pagesPrinted"),
            SizeBytes: OptLongAny(o, "sizeBytes"),
            SubmittedAt: OptStringAny(o, "submittedAt"),
            StatusCode: code,
            StatusDescription: OptStringAny(o, "statusDescription") ?? DefaultStatusDescription(code),
            IsPipeline: OptBoolAny(o, "isPrintmanPipelineJob"),
            CanCancel: OptBoolAny(o, "canCancel", true));
    }

    public static QueueSnapshot ParseQueue(JsonElement o)
    {
        var jobs = new List<PrintJob>();
        if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty("jobs", out var jobsArray) &&
            jobsArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in jobsArray.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object) jobs.Add(ParsePrintJob(item));
            }
        }
        PrinterStatusInfo? status = null;
        if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty("status", out var statusObj) &&
            statusObj.ValueKind == JsonValueKind.Object)
        {
            status = ParsePrinterStatus(statusObj);
        }
        return new QueueSnapshot(OptStringAny(o, "printer"), status, jobs);
    }

    public static List<QueueSnapshot> ParseQueues(JsonElement root)
    {
        var list = new List<QueueSnapshot>();
        JsonElement array;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (!root.TryGetProperty("queues", out array) || array.ValueKind != JsonValueKind.Array) return list;
        }
        else if (root.ValueKind == JsonValueKind.Array)
        {
            array = root;
        }
        else
        {
            return list;
        }
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object) list.Add(ParseQueue(item));
        }
        return list;
    }

    public static UploadResponse ParseUpload(JsonElement o) => new(
        FileId: OptStringAny(o, "fileId") ?? "",
        FileName: OptStringAny(o, "fileName") ?? "",
        FileSize: OptLongAny(o, "fileSize"),
        PageCount: OptIntAny(o, "pageCount", 1),
        IsDuplicate: OptBoolAny(o, "isDuplicate"),
        Extension: OptStringAny(o, "extension") ?? "");

    public static (bool Required, bool Authenticated) ParseAuthStatus(JsonElement o) =>
        (OptBoolAny(o, "required"), OptBoolAny(o, "authenticated"));

    public static (bool Success, string Token) ParseVerify(JsonElement o) =>
        (OptBoolAny(o, "success"),
            OptStringAny(o, "token") ?? OptStringAny(o, "sessionToken") ?? "");

    public static bool ParseForceMonochrome(JsonElement o) => OptBoolAny(o, "forceMonochrome");

    public static Capabilities ParseCapabilities(JsonElement o)
    {
        var mb = Math.Max(1, OptIntAny(o, "maxUploadMb", 50));
        var bytes = OptLongAny(o, "maxUploadBytes", mb * 1024L * 1024L);
        if (bytes <= 0) bytes = mb * 1024L * 1024L;

        var extensions = new List<string>();
        if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty("supportedExtensions", out var extArray) &&
            extArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in extArray.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.String) continue;
                var s = (entry.GetString() ?? "").Trim();
                if (s.Length == 0) continue;
                extensions.Add(s.StartsWith('.') ? s.ToLowerInvariant() : "." + s.ToLowerInvariant());
            }
        }

        var features = new Dictionary<string, bool>();
        if (o.ValueKind == JsonValueKind.Object && o.TryGetProperty("features", out var featureObj) &&
            featureObj.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in featureObj.EnumerateObject())
            {
                features[property.Name] = OptBoolAny(featureObj, property.Name);
            }
        }

        return new Capabilities(
            ApiVersion: OptIntAny(o, "apiVersion", 1),
            ServerVersion: OptStringAny(o, "serverVersion") ?? "unknown",
            Platform: OptStringAny(o, "platform") ?? "unknown",
            AuthRequired: OptBoolAny(o, "authRequired"),
            MaxUploadMb: mb,
            MaxUploadBytes: bytes,
            SupportedExtensions: extensions.Count > 0 ? extensions : Capabilities.LegacyExtensions,
            Features: features,
            ExtendedApi: true);
    }

    public static PrintSubmissionResponse ParsePrintResponse(JsonElement o) => new(
        Status: OptStringAny(o, "status") ?? "queued",
        Position: OptIntAny(o, "position", 1),
        Count: OptIntAny(o, "count"),
        BatchId: OptStringAny(o, "batchId") is { Length: > 0 } b ? b : null,
        ClientRequestId: OptStringAny(o, "clientRequestId") is { Length: > 0 } c ? c : null);

    public static BatchStatus ParseBatchStatus(JsonElement o) => new(
        BatchId: OptStringAny(o, "batchId") ?? "",
        ClientRequestId: OptStringAny(o, "clientRequestId") is { Length: > 0 } c ? c : null,
        Printer: OptStringAny(o, "printer") is { Length: > 0 } p ? p : null,
        State: (OptStringAny(o, "state") ?? "pending").ToLowerInvariant(),
        Message: OptStringAny(o, "message") is { Length: > 0 } m ? m : null,
        ItemCount: OptIntAny(o, "itemCount"),
        PagesPrinted: OptIntAny(o, "pagesPrinted"));

    public static PrintEvent ParsePrintEvent(JsonElement o) => new(
        Id: OptStringAny(o, "id"),
        Type: OptStringAny(o, "type") ?? "info",
        BatchId: OptStringAny(o, "batchId") is { Length: > 0 } b ? b : null,
        BatchState: OptStringAny(o, "batchState") is { Length: > 0 } bs ? bs.ToLowerInvariant() : null,
        JobId: OptStringAny(o, "jobId"),
        FileName: OptStringAny(o, "fileName"),
        Printer: OptStringAny(o, "printer"),
        Message: OptStringAny(o, "message") ?? "",
        PagesPrinted: Has(o, "pagesPrinted") ? OptIntAny(o, "pagesPrinted") : null,
        TotalPages: Has(o, "totalPages") ? OptIntAny(o, "totalPages") : null,
        Timestamp: OptStringAny(o, "timestamp"));
}
