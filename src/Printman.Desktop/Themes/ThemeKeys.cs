namespace Printman.Desktop.Themes;

/// <summary>
/// Resource keys defined in <c>Themes/AppTheme.axaml</c>. C# code looks brushes up by these keys and never
/// holds a color value, so Light and Dark variants stay in the theme dictionary.
/// </summary>
public static class ThemeKeys
{
    public const string HomeCanvas = "HomeCanvasBrush";
    public const string HomeInk = "HomeInkBrush";
    public const string HomeSurface = "HomeSurfaceBrush";
    public const string HomeAccent = "HomeAccentBrush";
    public const string HomeOnAccent = "HomeOnAccentBrush";
    public const string HomeWash = "HomeWashBrush";
    public const string HomeBorder = "HomeBorderBrush";

    public const string StatusNeutral = "StatusNeutralBrush";
    public const string StatusNeutralForeground = "StatusNeutralForegroundBrush";
    public const string StatusSuccess = "StatusSuccessBrush";
    public const string StatusSuccessForeground = "StatusSuccessForegroundBrush";
    public const string StatusWarning = "StatusWarningBrush";
    public const string StatusWarningForeground = "StatusWarningForegroundBrush";
    public const string StatusError = "StatusErrorBrush";
    public const string StatusErrorForeground = "StatusErrorForegroundBrush";

    public const string AlertInfoBackground = "AlertInfoBackgroundBrush";
    public const string AlertInfoBorder = "AlertInfoBorderBrush";
    public const string AlertInfoForeground = "AlertInfoForegroundBrush";
    public const string AlertWarningBackground = "AlertWarningBackgroundBrush";
    public const string AlertWarningBorder = "AlertWarningBorderBrush";
    public const string AlertWarningForeground = "AlertWarningForegroundBrush";
    public const string AlertErrorBackground = "AlertErrorBackgroundBrush";
    public const string AlertErrorBorder = "AlertErrorBorderBrush";
    public const string AlertErrorForeground = "AlertErrorForegroundBrush";

    /// <summary>Native printing lane accent (blue) and its tint. Browser printing lane accent (green) and its tint.</summary>
    public const string LaneNativeAccent = "LaneNativeAccentBrush";
    public const string LaneNativeTint = "LaneNativeTintBrush";
    public const string LaneWebAccent = "LaneWebAccentBrush";
    public const string LaneWebTint = "LaneWebTintBrush";

    public const string QrBackground = "QrBackgroundBrush";
    public const string QrForeground = "QrForegroundBrush";

    /// <summary>Shared printer card fill and border (Fluent resources, so no literal color).</summary>
    public const string CardBackground = "SystemControlPageBackgroundChromeLowBrush";
    public const string CardBorder = "SystemControlForegroundBaseLowBrush";

    /// <summary>Muted body text (Fluent resource, so no literal color).</summary>
    public const string TextMuted = "SystemControlForegroundBaseMediumBrush";
}
