using Printman.Core.Abstractions;
using Printman.Core.Models;

namespace Printman.Services;

/// <summary>
/// Print policy decorator. It reads the saved policy on every job, so a settings change
/// applies at once with no restart. When Force black and white is on, it changes
/// <see cref="PrintColorMode.Default"/> and <see cref="PrintColorMode.Color"/> to
/// <see cref="PrintColorMode.Monochrome"/>. A per-job request never beats an active policy.
/// </summary>
/// <remarks>
/// v1 uses the global flag only. <c>printing.printerOverrides</c> is stored but not resolved yet.
/// </remarks>
public sealed class MonochromePolicyPrintService(IPrintService inner, SettingsService settings) : IPrintService
{
    public const string OverrideWarning =
        "Black and white printing is on in Printman settings. Printing in black and white.";

    private readonly IPrintService _inner = inner;
    private readonly SettingsService _settings = settings;

    /// <summary>True when the saved policy forces black and white for every job.</summary>
    public static bool IsForced(SettingsService settings) => settings.Current.Printing.ForceMonochrome;

    /// <summary>
    /// The warning to show when the policy overrides a request for color, or null when there is
    /// nothing to warn about. Only an explicit color request warns. Default does not.
    /// </summary>
    public static string? GetOverrideWarning(SettingsService settings, PrintJobRequest request) =>
        request.ColorMode == PrintColorMode.Color && IsForced(settings) ? OverrideWarning : null;

    public Task<PrintJobResult> PrintAsync(PrintJobRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (IsForced(_settings) && request.ColorMode != PrintColorMode.Monochrome)
        {
            request = request with { ColorMode = PrintColorMode.Monochrome };
        }

        return _inner.PrintAsync(request, progress, cancellationToken);
    }
}
