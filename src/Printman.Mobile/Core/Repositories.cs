using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Android.Content;
using Android.Runtime;
using Android.Security.Keystore;
using Android.Util;
using Javax.Crypto;
using Javax.Crypto.Spec;
using JKeyStore = Java.Security.KeyStore;

namespace Printman.Mobile.Core;

/// <summary>Encrypts the pairing PIN at rest with an Android Keystore AES-GCM key (API 23+).</summary>
public static class SecureStore
{
    private const string KeyAlias = "printman_master_key";
    private const string KeyStoreName = "AndroidKeyStore";
    private const int IvLength = 12;

    [System.Runtime.Versioning.SupportedOSPlatform("android23.0")]
    public static string Encrypt(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        try
        {
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(CipherMode.EncryptMode, GetOrCreateKey());
            var iv = cipher.GetIV() ?? Array.Empty<byte>();
            var ciphertext = cipher.DoFinal(Encoding.UTF8.GetBytes(plain)) ?? Array.Empty<byte>();
            var combined = new byte[iv.Length + ciphertext.Length];
            Buffer.BlockCopy(iv, 0, combined, 0, iv.Length);
            Buffer.BlockCopy(ciphertext, 0, combined, iv.Length, ciphertext.Length);
            return Base64.EncodeToString(combined, Base64Flags.NoWrap);
        }
        catch (Exception)
        {
            // Never store the PIN in clear text. An empty value asks for the PIN again.
            return "";
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android23.0")]
    public static string Decrypt(string stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        try
        {
            var data = Base64.Decode(stored, Base64Flags.NoWrap);
            if (data == null || data.Length <= IvLength) return "";
            var iv = new byte[IvLength];
            var ciphertext = new byte[data.Length - IvLength];
            Buffer.BlockCopy(data, 0, iv, 0, IvLength);
            Buffer.BlockCopy(data, IvLength, ciphertext, 0, ciphertext.Length);
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            var spec = new GCMParameterSpec(128, iv);
            cipher.Init(CipherMode.DecryptMode, GetOrCreateKey(), spec);
            var plain = cipher.DoFinal(ciphertext) ?? Array.Empty<byte>();
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static ISecretKey GetOrCreateKey()
    {
        var keyStore = JKeyStore.GetInstance(KeyStoreName)!;
        keyStore.Load((Java.Security.KeyStore.ILoadStoreParameter?)null);
        if (keyStore.GetKey(KeyAlias, null) is ISecretKey existing) return existing;

        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, KeyStoreName)!;
        var spec = new KeyGenParameterSpec.Builder(KeyAlias,
                KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .SetKeySize(256)!
            .Build()!;
        generator.Init(spec);
        return generator.GenerateKey()!;
    }
}

public sealed class ServerRepository
{
    private readonly ISharedPreferences _prefs;
    private readonly object _lock = new();

    public ServerRepository(Context context)
    {
        _prefs = context.ApplicationContext!.GetSharedPreferences("printman_servers", FileCreationMode.Private)!;
    }

    public List<ServerConfig> All()
    {
        lock (_lock) return ReadAll();
    }

    public ServerConfig? GetById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return All().FirstOrDefault(s => s.Id == id);
    }

    public ServerConfig? DefaultServer()
    {
        var servers = All();
        return servers.FirstOrDefault(s => s.IsDefault) ?? servers.FirstOrDefault();
    }

    public ServerConfig? FindByUrl(string url) =>
        All().FirstOrDefault(s => s.Url.Equals(url, StringComparison.OrdinalIgnoreCase));

    public ServerConfig Save(ServerConfig server, bool makeDefault)
    {
        lock (_lock)
        {
            var servers = ReadAll();
            var index = servers.FindIndex(s => s.Id == server.Id);
            if (index >= 0) servers[index] = server; else servers.Add(server);

            var shouldBeDefault = makeDefault || servers.Count(s => s.IsDefault) == 0;
            var normalized = servers.Select(item => item.Id == server.Id
                ? item with { IsDefault = shouldBeDefault }
                : item with { IsDefault = shouldBeDefault ? false : item.IsDefault }).ToList();
            if (normalized.Count > 0 && normalized.All(s => !s.IsDefault))
                normalized[0] = normalized[0] with { IsDefault = true };
            WriteAll(normalized);
            return normalized.First(s => s.Id == server.Id);
        }
    }

    public void Delete(string id)
    {
        lock (_lock)
        {
            var remaining = ReadAll().Where(s => s.Id != id).ToList();
            if (remaining.Count > 0 && remaining.All(s => !s.IsDefault))
                remaining[0] = remaining[0] with { IsDefault = true };
            WriteAll(remaining);
        }
    }

    public void SetDefault(string id)
    {
        lock (_lock)
        {
            var updated = ReadAll().Select(s => s with { IsDefault = s.Id == id }).ToList();
            if (updated.Any(s => s.IsDefault)) WriteAll(updated);
        }
    }

    public string NewId() => Guid.NewGuid().ToString();

    private List<ServerConfig> ReadAll()
    {
        var raw = _prefs.GetString("servers", null);
        if (string.IsNullOrEmpty(raw)) return new List<ServerConfig>();
        try
        {
            var array = JsonNode.Parse(raw) as JsonArray;
            if (array == null) return new List<ServerConfig>();
            var result = new List<ServerConfig>();
            foreach (var node in array)
            {
                if (node is not JsonObject o) continue;
                var id = o["id"]?.GetValue<string>() ?? "";
                var url = o["url"]?.GetValue<string>() ?? "";
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(url)) continue;
                var pinEnc = o["pinEnc"]?.GetValue<string>() ?? "";
                result.Add(new ServerConfig(
                    Id: id,
                    Name: o["name"]?.GetValue<string>() ?? "Printman",
                    Url: url,
                    Pin: SecureStore.Decrypt(pinEnc),
                    IsDefault: o["isDefault"]?.GetValue<bool>() ?? false,
                    AddedAt: o["addedAt"]?.GetValue<long>() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            }
            return result;
        }
        catch (Exception)
        {
            return new List<ServerConfig>();
        }
    }

    private void WriteAll(List<ServerConfig> servers)
    {
        var array = new JsonArray();
        foreach (var server in servers)
        {
            array.Add(new JsonObject
            {
                ["id"] = server.Id,
                ["name"] = server.Name,
                ["url"] = server.Url,
                ["pinEnc"] = SecureStore.Encrypt(server.Pin),
                ["isDefault"] = server.IsDefault,
                ["addedAt"] = server.AddedAt,
            });
        }
        _prefs.Edit()!.PutString("servers", array.ToJsonString())!.Apply();
    }
}

public sealed class SettingsRepository
{
    private readonly ISharedPreferences _prefs;

    public SettingsRepository(Context context)
    {
        _prefs = context.ApplicationContext!.GetSharedPreferences("printman_settings", FileCreationMode.Private)!;
    }

    public string ThemeMode
    {
        get => _prefs.GetString("theme", "system") ?? "system";
        set => _prefs.Edit()!.PutString("theme", value)!.Apply();
    }

    public string LanguageTag
    {
        get => _prefs.GetString("language", "system") ?? "system";
        set => _prefs.Edit()!.PutString("language", value)!.Apply();
    }

    public bool RememberSettings
    {
        get => _prefs.GetBoolean("remember", true);
        set => _prefs.Edit()!.PutBoolean("remember", value)!.Apply();
    }

    public SavedPrintOptions? LoadOptions(string serverId, string printerName)
    {
        var raw = _prefs.GetString($"opts_{serverId}_{printerName}", null);
        if (string.IsNullOrEmpty(raw)) return null;
        try
        {
            if (JsonNode.Parse(raw) is not JsonObject o) return null;
            string? paper = null;
            if (o["paper"] is JsonValue pv && pv.TryGetValue<string>(out var ps)) paper = ps;
            return new SavedPrintOptions(
                Copies: Math.Clamp(o["copies"]?.GetValue<int>() ?? 1, 1, 99),
                Pages: o["pages"]?.GetValue<string>() ?? "all",
                Paper: paper,
                Orientation: o["orientation"]?.GetValue<string>() ?? "auto",
                Duplex: o["duplex"]?.GetValue<string>() ?? "default",
                Color: o["color"]?.GetValue<string>() ?? "default",
                Remember: o["remember"]?.GetValue<bool>() ?? true);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void SaveOptions(string serverId, string printerName, SavedPrintOptions options)
    {
        var o = new JsonObject
        {
            ["copies"] = Math.Clamp(options.Copies, 1, 99),
            ["pages"] = options.Pages,
            ["paper"] = options.Paper,
            ["orientation"] = options.Orientation,
            ["duplex"] = options.Duplex,
            ["color"] = options.Color,
            ["remember"] = options.Remember,
        };
        _prefs.Edit()!.PutString($"opts_{serverId}_{printerName}", o.ToJsonString())!.Apply();
    }

    public void ClearOptions(string serverId, string printerName)
    {
        _prefs.Edit()!.Remove($"opts_{serverId}_{printerName}")!.Apply();
    }
}

public sealed class ActivityLogRepository
{
    private readonly ISharedPreferences _prefs;
    private readonly object _lock = new();
    private const int MaxEntries = 200;

    public event Action? Updated;

    public ActivityLogRepository(Context context)
    {
        _prefs = context.ApplicationContext!.GetSharedPreferences("printman_activity_log", FileCreationMode.Private)!;
    }

    public List<LogEntry> Snapshot()
    {
        lock (_lock) return ReadAll();
    }

    public LogEntry Add(string type, string message, string? printer = null, string? serverId = null, string source = "app")
    {
        var entry = new LogEntry(Guid.NewGuid().ToString(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            type, message, printer, serverId, source);
        lock (_lock)
        {
            var entries = ReadAll();
            entries.Insert(0, entry);
            if (entries.Count > MaxEntries) entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
            WriteAll(entries);
        }
        Updated?.Invoke();
        return entry;
    }

    public void Clear()
    {
        lock (_lock)
        {
            _prefs.Edit()!.Remove("entries")!.Apply();
        }
        Updated?.Invoke();
    }

    public string FormatAllForCopy(IReadOnlyList<LogEntry> entries)
    {
        var builder = new StringBuilder();
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var entry = entries[i];
            if (builder.Length > 0) builder.Append('\n');
            var time = DateTimeOffset.FromUnixTimeMilliseconds(entry.Timestamp).ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            var printerPart = string.IsNullOrWhiteSpace(entry.Printer) ? "" : $" [{entry.Printer}]";
            builder.Append(time).Append(' ').Append(entry.Type.ToUpperInvariant()).Append(printerPart)
                .Append(' ').Append(entry.Message);
        }
        return builder.ToString();
    }

    private List<LogEntry> ReadAll()
    {
        var raw = _prefs.GetString("entries", null);
        if (string.IsNullOrEmpty(raw)) return new List<LogEntry>();
        try
        {
            var array = JsonNode.Parse(raw) as JsonArray;
            if (array == null) return new List<LogEntry>();
            var result = new List<LogEntry>();
            foreach (var node in array)
            {
                if (node is not JsonObject o) continue;
                string? printer = null;
                if (o["printer"] is JsonValue pv && pv.TryGetValue<string>(out var ps)) printer = ps;
                string? serverId = null;
                if (o["serverId"] is JsonValue sv && sv.TryGetValue<string>(out var ss)) serverId = ss;
                result.Add(new LogEntry(
                    Id: o["id"]?.GetValue<string>() ?? "",
                    Timestamp: o["timestamp"]?.GetValue<long>() ?? 0,
                    Type: o["type"]?.GetValue<string>() ?? "info",
                    Message: o["message"]?.GetValue<string>() ?? "",
                    Printer: printer,
                    ServerId: serverId,
                    Source: o["source"]?.GetValue<string>() ?? "app"));
            }
            return result;
        }
        catch (Exception)
        {
            return new List<LogEntry>();
        }
    }

    private void WriteAll(List<LogEntry> entries)
    {
        var array = new JsonArray();
        foreach (var entry in entries)
        {
            array.Add(new JsonObject
            {
                ["id"] = entry.Id,
                ["timestamp"] = entry.Timestamp,
                ["type"] = entry.Type,
                ["message"] = entry.Message,
                ["printer"] = entry.Printer,
                ["serverId"] = entry.ServerId,
                ["source"] = entry.Source,
            });
        }
        _prefs.Edit()!.PutString("entries", array.ToJsonString())!.Apply();
    }
}

public sealed class PrintServiceStore
{
    private readonly ISharedPreferences _prefs;
    private readonly object _lock = new();

    public PrintServiceStore(Context context)
    {
        _prefs = context.ApplicationContext!.GetSharedPreferences("printman_print_service", FileCreationMode.Private)!;
    }

    public List<PersistedPrintJob> LoadJobs()
    {
        lock (_lock)
        {
            var raw = _prefs.GetString("jobs", null);
            if (string.IsNullOrEmpty(raw)) return new List<PersistedPrintJob>();
            try
            {
                var array = JsonNode.Parse(raw) as JsonArray;
                if (array == null) return new List<PersistedPrintJob>();
                var result = new List<PersistedPrintJob>();
                foreach (var node in array)
                {
                    if (node is not JsonObject o) continue;
                    var id = o["printJobId"]?.GetValue<string>() ?? "";
                    var serverId = o["serverId"]?.GetValue<string>() ?? "";
                    var printer = o["printerName"]?.GetValue<string>() ?? "";
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(serverId) || string.IsNullOrWhiteSpace(printer))
                        continue;
                    string? batchId = null;
                    if (o["batchId"] is JsonValue bv && bv.TryGetValue<string>(out var bs) && !string.IsNullOrWhiteSpace(bs))
                        batchId = bs;
                    result.Add(new PersistedPrintJob
                    {
                        PrintJobId = id,
                        ServerId = serverId,
                        PrinterName = printer,
                        ClientRequestId = o["clientRequestId"]?.GetValue<string>() ?? $"printjob-{id}",
                        BatchId = batchId,
                        FileName = o["fileName"]?.GetValue<string>() ?? "document.pdf",
                        CreatedAt = o["createdAt"]?.GetValue<long>() ?? 0,
                    });
                }
                return result;
            }
            catch (Exception)
            {
                return new List<PersistedPrintJob>();
            }
        }
    }

    public PersistedPrintJob? GetJob(string printJobId) => LoadJobs().FirstOrDefault(j => j.PrintJobId == printJobId);

    public void PutJob(PersistedPrintJob job)
    {
        lock (_lock)
        {
            var jobs = LoadJobs().Where(j => j.PrintJobId != job.PrintJobId).ToList();
            jobs.Add(job);
            SaveJobs(jobs);
        }
    }

    public void RemoveJob(string printJobId)
    {
        lock (_lock)
        {
            var jobs = LoadJobs().Where(j => j.PrintJobId != printJobId).ToList();
            if (jobs.Count == 0) _prefs.Edit()!.Remove("jobs")!.Apply();
            else SaveJobs(jobs);
        }
    }

    private void SaveJobs(List<PersistedPrintJob> jobs)
    {
        var array = new JsonArray();
        foreach (var item in jobs)
        {
            array.Add(new JsonObject
            {
                ["printJobId"] = item.PrintJobId,
                ["serverId"] = item.ServerId,
                ["printerName"] = item.PrinterName,
                ["clientRequestId"] = item.ClientRequestId,
                ["batchId"] = item.BatchId,
                ["fileName"] = item.FileName,
                ["createdAt"] = item.CreatedAt,
            });
        }
        _prefs.Edit()!.PutString("jobs", array.ToJsonString())!.Apply();
    }

    public void SavePrinters(string serverId, IReadOnlyList<Printer> printers)
    {
        lock (_lock)
        {
            var array = new JsonArray();
            foreach (var printer in printers)
            {
                var papers = new JsonArray();
                foreach (var paper in printer.PaperSizes)
                {
                    var p = new JsonObject
                    {
                        ["name"] = paper.Name,
                        ["widthMm"] = paper.WidthMm,
                        ["heightMm"] = paper.HeightMm,
                    };
                    if (paper.Keyword != null) p["keyword"] = paper.Keyword;
                    if (paper.RawKind != null) p["rawKind"] = paper.RawKind;
                    papers.Add(p);
                }
                array.Add(new JsonObject
                {
                    ["name"] = printer.Name,
                    ["isDefault"] = printer.IsDefault,
                    ["status"] = printer.Status,
                    ["portName"] = printer.PortName,
                    ["driverName"] = printer.DriverName,
                    ["supportsColor"] = printer.SupportsColor,
                    ["canDuplex"] = printer.CanDuplex,
                    ["supportedPaperSizes"] = papers,
                });
            }
            _prefs.Edit()!.PutString($"printers_{serverId}", array.ToJsonString())!.Apply();
        }
    }

    public List<Printer> LoadPrinters(string serverId)
    {
        lock (_lock)
        {
            var raw = _prefs.GetString($"printers_{serverId}", null);
            if (string.IsNullOrEmpty(raw)) return new List<Printer>();
            try
            {
                using var doc = JsonDocument.Parse(raw);
                return JsonParsers.ParsePrinters(doc.RootElement);
            }
            catch (Exception)
            {
                return new List<Printer>();
            }
        }
    }
}
