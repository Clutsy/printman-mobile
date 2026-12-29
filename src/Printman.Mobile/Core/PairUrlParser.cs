using System.Net;
using System.Text.RegularExpressions;

namespace Printman.Mobile.Core;

public enum PairUrlError { None, InvalidUrl, InvalidPin }

public sealed record ParsedPairUrl(string Url, string? Pin = null);

public sealed record PairUrlResult(bool Success, ParsedPairUrl? Parsed, PairUrlError Error)
{
    public static PairUrlResult Ok(ParsedPairUrl parsed) => new(true, parsed, PairUrlError.None);
    public static PairUrlResult Fail(PairUrlError error) => new(false, null, error);
}

/// <summary>Parses a Printman pairing URL or QR payload into a normalized server URL and optional PIN.</summary>
public static class PairUrlParser
{
    private static readonly Regex PinRegex = new(@"^[^\s]{4,8}$", RegexOptions.Compiled);

    public static PairUrlResult Parse(string? rawInput)
    {
        var input = (rawInput ?? "").Trim();
        if (input.Length == 0) return PairUrlResult.Fail(PairUrlError.InvalidUrl);
        if (input.Any(char.IsWhiteSpace)) return PairUrlResult.Fail(PairUrlError.InvalidUrl);

        if (input.StartsWith("printman://", StringComparison.OrdinalIgnoreCase))
        {
            var query = "";
            var q = input.IndexOf('?');
            if (q >= 0)
            {
                query = input[(q + 1)..];
                var hash = query.IndexOf('#');
                if (hash >= 0) query = query[..hash];
            }
            var parameters = ParseQuery(query);
            string? nested = null;
            if (!parameters.TryGetValue("url", out nested) || string.IsNullOrWhiteSpace(nested))
                parameters.TryGetValue("server", out nested);
            if (!string.IsNullOrWhiteSpace(nested))
            {
                var nestedResult = Parse(nested);
                var extraPin = parameters.TryGetValue("pin", out var p) ? p.Trim() : null;
                if (nestedResult.Success && nestedResult.Parsed != null && !string.IsNullOrEmpty(extraPin))
                {
                    if (!PinRegex.IsMatch(extraPin)) return PairUrlResult.Fail(PairUrlError.InvalidPin);
                    return PairUrlResult.Ok(nestedResult.Parsed with { Pin = extraPin });
                }
                return nestedResult;
            }
            return PairUrlResult.Fail(PairUrlError.InvalidUrl);
        }

        if (!input.Contains("://", StringComparison.Ordinal)) input = "http://" + input;

        Uri uri;
        try
        {
            if (!Uri.TryCreate(input, UriKind.Absolute, out uri!))
                return PairUrlResult.Fail(PairUrlError.InvalidUrl);
        }
        catch (Exception)
        {
            return PairUrlResult.Fail(PairUrlError.InvalidUrl);
        }

        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme != "http" && scheme != "https") return PairUrlResult.Fail(PairUrlError.InvalidUrl);
        var host = uri.Host;
        if (string.IsNullOrWhiteSpace(host) || host.Any(char.IsWhiteSpace))
            return PairUrlResult.Fail(PairUrlError.InvalidUrl);

        int? port = null;
        if (!uri.IsDefaultPort)
        {
            int p;
            try { p = uri.Port; }
            catch (Exception) { return PairUrlResult.Fail(PairUrlError.InvalidUrl); }
            if (p < 1 || p > 65535) return PairUrlResult.Fail(PairUrlError.InvalidUrl);
            port = p;
        }

        string rawQuery = uri.Query;
        if (rawQuery.StartsWith('?')) rawQuery = rawQuery[1..];
        var queryParams = ParseQuery(rawQuery);
        var pin = queryParams.TryGetValue("pin", out var rawPin) ? rawPin.Trim() : null;
        if (string.IsNullOrEmpty(pin)) pin = null;
        if (pin != null && !PinRegex.IsMatch(pin)) return PairUrlResult.Fail(PairUrlError.InvalidPin);

        var hostPart = host.Contains(':') && !host.StartsWith('[') ? $"[{host}]" : host;
        var authority = port != null ? $"{hostPart}:{port}" : hostPart;
        return PairUrlResult.Ok(new ParsedPairUrl($"{scheme}://{authority}", pin));
    }

    public static string? NormalizeBaseUrl(string? raw)
    {
        var result = Parse(raw);
        return result.Success ? result.Parsed?.Url : null;
    }

    public static bool IsValidPin(string pin) => pin.Length == 0 || PinRegex.IsMatch(pin);

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (query.Length == 0) return map;
        foreach (var pair in query.Split('&'))
        {
            if (pair.Length == 0) continue;
            var idx = pair.IndexOf('=');
            var rawKey = idx >= 0 ? pair[..idx] : pair;
            var rawValue = idx >= 0 ? pair[(idx + 1)..] : "";
            var key = Decode(rawKey).ToLowerInvariant();
            var value = Decode(rawValue);
            if (!map.ContainsKey(key)) map[key] = value;
        }
        return map;
    }

    private static string Decode(string value)
    {
        try { return WebUtility.UrlDecode(value); }
        catch { return value; }
    }
}
