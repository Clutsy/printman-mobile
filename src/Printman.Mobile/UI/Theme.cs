using Application = Avalonia.Application;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Printman.Mobile.UI;

/// <summary>
/// Printman colors. Shared tokens are read from Themes/AppTheme.axaml, the same dictionary used by
/// Printman Desktop. Only tokens that exist only in the mobile design are defined here.
/// </summary>
public sealed class Palette
{
    public IBrush BrandPrimary = null!, BrandOnPrimary = null!, BrandContainer = null!, BrandOnContainer = null!;
    public IBrush LaneWeb = null!, LaneWebContainer = null!, OnLane = null!;
    public IBrush Background = null!, Surface = null!, SurfaceVariant = null!, OnSurface = null!, OnSurfaceVariant = null!;
    public IBrush Outline = null!, OutlineSoft = null!, Wash = null!;
    public IBrush HeroTextPrimary = null!, HeroTextSecondary = null!, HeroTextError = null!;
    public IBrush StatusSuccess = null!, StatusWarning = null!, StatusError = null!, StatusNeutral = null!, BadgeText = null!;
    public IBrush AlertInfoBg = null!, AlertInfoFg = null!, AlertWarningBg = null!, AlertWarningFg = null!;
    public IBrush AlertErrorBg = null!, AlertErrorFg = null!, AlertSuccessBg = null!, AlertSuccessFg = null!;

    private static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));

    private static IBrush Shared(string key, ThemeVariant variant, string fallbackHex)
    {
        var app = Application.Current;
        if (app != null && app.TryFindResource(key, variant, out var value) && value is IBrush brush)
            return brush;
        return B(fallbackHex);
    }

    public static Palette Light() => Build(ThemeVariant.Light, false);
    public static Palette Dark() => Build(ThemeVariant.Dark, true);

    private static Palette Build(ThemeVariant variant, bool dark) => new()
    {
        BrandPrimary = Shared(ThemeKeys.HomeAccent, variant, dark ? "#B6D6FA" : "#3465A1"),
        BrandOnPrimary = Shared(ThemeKeys.HomeOnAccent, variant, dark ? "#112D4E" : "#FFFFFF"),
        BrandContainer = Shared(ThemeKeys.HomeWash, variant, dark ? "#213C5C" : "#E6EFFB"),
        BrandOnContainer = Shared(ThemeKeys.HomeInk, variant, dark ? "#EDF4FC" : "#112D4E"),
        LaneWeb = Shared(ThemeKeys.LaneWebAccent, variant, dark ? "#4FCF93" : "#127A4C"),
        LaneWebContainer = Shared(ThemeKeys.LaneWebTint, variant, dark ? "#183528" : "#E7F6EE"),
        OnLane = B(dark ? "#052E1E" : "#FFFFFF"),
        Background = Shared(ThemeKeys.HomeCanvas, variant, dark ? "#101B29" : "#F5F7FB"),
        Surface = Shared(ThemeKeys.HomeSurface, variant, dark ? "#192B40" : "#FFFFFF"),
        SurfaceVariant = B(dark ? "#233950" : "#EFF4FA"),
        OnSurface = Shared(ThemeKeys.HomeInk, variant, dark ? "#EDF4FC" : "#112D4E"),
        OnSurfaceVariant = B(dark ? "#C2D3E6" : "#485F79"),
        Outline = B(dark ? "#547294" : "#B2C4D9"),
        OutlineSoft = Shared(ThemeKeys.HomeBorder, variant, dark ? "#344B65" : "#D6E1EF"),
        Wash = Shared(ThemeKeys.HomeWash, variant, dark ? "#213C5C" : "#E6EFFB"),
        HeroTextPrimary = Shared(ThemeKeys.HomeInk, variant, dark ? "#EDF4FC" : "#112D4E"),
        HeroTextSecondary = B(dark ? "#C2D3E6" : "#485F79"),
        HeroTextError = B(dark ? "#FF98A2" : "#B42135"),
        StatusSuccess = Shared(ThemeKeys.StatusSuccess, variant, dark ? "#4ADE80" : "#15803D"),
        StatusWarning = Shared(ThemeKeys.StatusWarning, variant, dark ? "#FBBF24" : "#B45309"),
        StatusError = Shared(ThemeKeys.StatusError, variant, dark ? "#F87171" : "#B91C1C"),
        StatusNeutral = Shared(ThemeKeys.StatusNeutral, variant, dark ? "#94A3B8" : "#475569"),
        BadgeText = Shared(ThemeKeys.StatusNeutralForeground, variant, dark ? "#0F172A" : "#FFFFFF"),
        AlertInfoBg = Shared(ThemeKeys.AlertInfoBackground, variant, dark ? "#1E3A8A" : "#DBEAFE"),
        AlertInfoFg = Shared(ThemeKeys.AlertInfoForeground, variant, dark ? "#FFFFFF" : "#1E3A8A"),
        AlertWarningBg = Shared(ThemeKeys.AlertWarningBackground, variant, dark ? "#78350F" : "#FEF3C7"),
        AlertWarningFg = Shared(ThemeKeys.AlertWarningForeground, variant, dark ? "#FFFFFF" : "#78350F"),
        AlertErrorBg = Shared(ThemeKeys.AlertErrorBackground, variant, dark ? "#7F1D1D" : "#FEE2E2"),
        AlertErrorFg = Shared(ThemeKeys.AlertErrorForeground, variant, dark ? "#FFFFFF" : "#7F1D1D"),
        AlertSuccessBg = B(dark ? "#14532D" : "#DCFCE7"),
        AlertSuccessFg = B(dark ? "#FFFFFF" : "#14532D"),
    };
}

public static class AppTheme
{
    private static Palette? _lightPalette;
    private static Palette? _darkPalette;

    public static Palette P => IsDark
        ? _darkPalette ??= Palette.Dark()
        : _lightPalette ??= Palette.Light();

    public static bool IsDark => Application.Current?.ActualThemeVariant == ThemeVariant.Dark;

    public static void SetMode(string mode)
    {
        if (Application.Current == null) return;
        Application.Current.RequestedThemeVariant = mode switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }
}
