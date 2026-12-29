namespace Printman.Mobile.Core;

public sealed record DiscoveredPrintmanServer(
    string Url,
    string Name,
    string Host,
    int Port,
    string? PrinterName = null);

/// <summary>
/// Reads the DNS-SD TXT record that Printman Desktop and the Printman server publish with
/// their _ipp._tcp services: "ty=Printman &lt;printer&gt;" and
/// "adminurl=http://&lt;mdns-host&gt;:&lt;web-port&gt;/". Only those services point to a
/// Printman web API that the app can pair with.
/// </summary>
public static class PrintmanNsdParser
{
    public const string IppServiceType = "_ipp._tcp";

    public static DiscoveredPrintmanServer? FromTxt(IReadOnlyDictionary<string, string> txt,
        string? resolvedHost, string? serviceName)
    {
        if (txt == null || txt.Count == 0) return null;
        var adminUrl = Get(txt, "adminurl");
        if (string.IsNullOrWhiteSpace(adminUrl)) return null;

        var ty = Get(txt, "ty") ?? "";
        var product = Get(txt, "product") ?? "";
        if (!ContainsPrintman(ty) && !ContainsPrintman(product)) return null;

        var admin = PairUrlParser.Parse(adminUrl);
        if (!admin.Success || admin.Parsed == null) return null;
        var adminUri = ParseUri(admin.Parsed.Url);
        if (adminUri == null) return null;

        var host = CleanHost(resolvedHost);
        var authorityHost = !string.IsNullOrEmpty(host) ? host! : adminUri.Host;
        if (string.IsNullOrEmpty(authorityHost)) return null;

        var port = adminUri.Port;
        var hostPart = authorityHost.Contains(':') && !authorityHost.StartsWith('[')
            ? $"[{authorityHost}]"
            : authorityHost;
        var candidate = $"{adminUri.Scheme}://{hostPart}:{port}";
        var normalized = PairUrlParser.Parse(candidate);
        if (!normalized.Success || normalized.Parsed == null) return null;

        var printer = PrinterNameFrom(ty);
        if (printer.Length == 0) printer = PrinterNameFrom(product);
        if (printer.Length == 0) printer = (serviceName ?? "").Trim();
        var name = printer.Length > 0 ? $"Printman · {printer}" : "Printman";
        return new DiscoveredPrintmanServer(normalized.Parsed.Url, name, authorityHost, port,
            printer.Length > 0 ? printer : null);
    }

    private static bool ContainsPrintman(string value) =>
        value.Contains("Printman", StringComparison.OrdinalIgnoreCase);

    private static string PrinterNameFrom(string value)
    {
        var text = value.Trim();
        var index = text.IndexOf("Printman", StringComparison.OrdinalIgnoreCase);
        if (index >= 0) text = text[(index + "Printman".Length)..];
        return text.Trim().Trim('(', ')').Trim();
    }

    private static string? Get(IReadOnlyDictionary<string, string> txt, string key)
    {
        foreach (var pair in txt)
        {
            if (pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) return pair.Value;
        }
        return null;
    }

    private static string? CleanHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return null;
        var value = host.Trim();
        var percent = value.IndexOf('%');
        if (percent >= 0) value = value[..percent];
        value = value.Trim('[', ']');
        return value.Length == 0 ? null : value;
    }

    private static Uri? ParseUri(string url)
    {
        try { return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null; }
        catch (Exception) { return null; }
    }
}
