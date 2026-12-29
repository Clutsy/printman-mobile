using System.Text.RegularExpressions;

namespace Printman.Mobile.Core;

/// <summary>Pure helpers for the page-mode UI. The server accepts "all" or explicit page expressions.</summary>
public static class PageSelection
{
    private static readonly Regex DigitsOnly = new(@"^\d+$", RegexOptions.Compiled);

    public static string ModeFor(string? expression)
    {
        var trimmed = string.IsNullOrWhiteSpace(expression) ? "all" : expression.Trim();
        if (trimmed.Equals("all", StringComparison.OrdinalIgnoreCase)) return "all";
        if (trimmed.Equals("even", StringComparison.OrdinalIgnoreCase)) return "even";
        if (trimmed.Equals("odd", StringComparison.OrdinalIgnoreCase)) return "odd";
        if (DigitsOnly.IsMatch(trimmed)) return "single";
        return "range";
    }

    public static string EvenOdd(int pageCount, bool even)
    {
        if (pageCount <= 0) return "";
        return string.Join(",", Enumerable.Range(1, pageCount).Where(p => (p % 2 == 0) == even));
    }
}
