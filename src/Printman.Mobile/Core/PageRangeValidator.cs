using System.Globalization;
using System.Text.RegularExpressions;

namespace Printman.Mobile.Core;

/// <summary>Client-side mirror of the server PageRange rules, used to validate before upload.</summary>
public static class PageRangeValidator
{
    private static readonly Regex Syntax = new(
        @"^(?:(?<start>\d+)\s*[:\-]\s*(?<end>\d+)|(?<single>\d+)|(?<from>\d+)\s*[:\-]|[:\-]\s*(?<to>\d+))$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsValid(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) return true;
        var trimmed = expression.Trim();
        if (trimmed.Equals("all", StringComparison.OrdinalIgnoreCase)) return true;
        var parts = trimmed.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        if (parts.Count == 0) return trimmed.All(c => c == ',' || char.IsWhiteSpace(c));
        foreach (var part in parts)
        {
            var match = Syntax.Match(part);
            if (!match.Success) return false;
            var single = match.Groups["single"].Value;
            var start = match.Groups["start"].Value;
            var end = match.Groups["end"].Value;
            var from = match.Groups["from"].Value;
            var to = match.Groups["to"].Value;
            if (single.Length > 0)
            {
                if (!TryPage(single, out var p) || p > 50000) return false;
            }
            else if (start.Length > 0 && end.Length > 0)
            {
                if (!TryPage(start, out var s) || !TryPage(end, out var e)) return false;
                if (s > 50000 || e > 50000) return false;
                var lo = Math.Min(s, e);
                var hi = Math.Max(s, e);
                if (hi - lo > 10000) return false;
            }
            else if (from.Length > 0)
            {
                if (!TryPage(from, out var f) || f > 50000) return false;
            }
            else if (to.Length > 0)
            {
                if (!TryPage(to, out var t) || t > 50000) return false;
            }
            else
            {
                return false;
            }
        }
        return true;
    }

    private static bool TryPage(string value, out int page)
    {
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out page) && page >= 1) return true;
        page = 0;
        return false;
    }
}
