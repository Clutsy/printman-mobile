using Printman.Mobile.Core;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Printman.Mobile.Print;

/// <summary>Pure conversion helpers from Android print attributes to Printman API values.</summary>
public static class PrintServiceMapper
{
    public static string PageRangeString(IEnumerable<(int Start, int End)>? ranges, bool allPages = false)
    {
        if (allPages || ranges == null) return "all";
        var list = ranges.ToList();
        if (list.Count == 0) return "all";
        var parts = new List<string>();
        foreach (var (rawStart, rawEnd) in list)
        {
            if (rawStart <= 0 && rawEnd >= int.MaxValue) return "all";
            var start = Math.Min(rawStart, rawEnd);
            var end = Math.Max(rawStart, rawEnd);
            if (end < 0) continue;
            var first = Math.Max(start, 0) + 1;
            if (end >= int.MaxValue)
            {
                parts.Add($"{first}-");
            }
            else
            {
                var last = end + 1;
                parts.Add(first == last ? $"{first}" : $"{first}-{last}");
            }
        }
        return parts.Count == 0 ? "all" : string.Join(",", parts);
    }

    public static string? ColorString(int colorMode, int colorConstant, int monochromeConstant) =>
        colorMode == colorConstant ? "color" : colorMode == monochromeConstant ? "mono" : null;

    public static string? DuplexString(int duplexMode, int noneConstant, int longEdgeConstant, int shortEdgeConstant) =>
        duplexMode == noneConstant ? "simplex" :
        duplexMode == longEdgeConstant ? "vertical" :
        duplexMode == shortEdgeConstant ? "horizontal" : null;

    public static string? MatchPaperName(Printer? printer, string? mediaId, int widthMils, int heightMils)
    {
        if (printer == null || printer.PaperSizes.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(mediaId))
        {
            foreach (var paper in printer.PaperSizes)
            {
                if (paper.Name.Equals(mediaId, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(paper.Keyword) &&
                     paper.Keyword.Equals(mediaId, StringComparison.OrdinalIgnoreCase)))
                    return paper.Name;
            }
        }
        if (widthMils > 0 && heightMils > 0)
        {
            var wMm = widthMils / 1000.0 * 25.4;
            var hMm = heightMils / 1000.0 * 25.4;
            PaperSize? best = null;
            var bestDiff = double.MaxValue;
            foreach (var paper in printer.PaperSizes)
            {
                var direct = Math.Max(Math.Abs(paper.WidthMm - wMm), Math.Abs(paper.HeightMm - hMm));
                var rotated = Math.Max(Math.Abs(paper.WidthMm - hMm), Math.Abs(paper.HeightMm - wMm));
                var diff = Math.Min(direct, rotated);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = paper;
                }
            }
            if (best != null && bestDiff <= 4.0) return best.Name;
        }
        return null;
    }

    private static readonly Regex UnsafeChars = new(@"[^A-Za-z0-9._() \-]", RegexOptions.Compiled);

    public static string SafeUploadName(string? label)
    {
        var value = (label ?? "").Trim();
        if (value.Length == 0) value = "document";
        if (value.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) value = value[..^4];
        value = UnsafeChars.Replace(value, "_").Trim('.', ' ');
        if (value.Length == 0 || !value.Any(char.IsLetterOrDigit)) value = "document";
        if (value.Length > 80) value = value[..80];
        return value + ".pdf";
    }
}
