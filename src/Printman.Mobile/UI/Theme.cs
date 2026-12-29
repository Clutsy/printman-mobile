using Application = Avalonia.Application;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace Printman.Mobile.UI;

/// <summary>Printman 2.6.0 color tokens (same values as src/Printman.Desktop/Themes/AppTheme.axaml).</summary>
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

    public static Palette Light() => new()
    {
        BrandPrimary = B("#3465A1"), BrandOnPrimary = B("#FFFFFF"), BrandContainer = B("#E6EFFB"), BrandOnContainer = B("#112D4E"),
        LaneWeb = B("#127A4C"), LaneWebContainer = B("#E7F6EE"), OnLane = B("#FFFFFF"),
        Background = B("#F5F7FB"), Surface = B("#FFFFFF"), SurfaceVariant = B("#EFF4FA"), OnSurface = B("#112D4E"), OnSurfaceVariant = B("#485F79"),
        Outline = B("#B2C4D9"), OutlineSoft = B("#D6E1EF"), Wash = B("#E6EFFB"),
        HeroTextPrimary = B("#112D4E"), HeroTextSecondary = B("#485F79"), HeroTextError = B("#B42135"),
        StatusSuccess = B("#15803D"), StatusWarning = B("#B45309"), StatusError = B("#B91C1C"), StatusNeutral = B("#475569"), BadgeText = B("#FFFFFF"),
        AlertInfoBg = B("#DBEAFE"), AlertInfoFg = B("#1E3A8A"), AlertWarningBg = B("#FEF3C7"), AlertWarningFg = B("#78350F"),
        AlertErrorBg = B("#FEE2E2"), AlertErrorFg = B("#7F1D1D"), AlertSuccessBg = B("#DCFCE7"), AlertSuccessFg = B("#14532D"),
    };

    public static Palette Dark() => new()
    {
        BrandPrimary = B("#B6D6FA"), BrandOnPrimary = B("#112D4E"), BrandContainer = B("#213C5C"), BrandOnContainer = B("#EDF4FC"),
        LaneWeb = B("#4FCF93"), LaneWebContainer = B("#183528"), OnLane = B("#052E1E"),
        Background = B("#101B29"), Surface = B("#192B40"), SurfaceVariant = B("#233950"), OnSurface = B("#EDF4FC"), OnSurfaceVariant = B("#C2D3E6"),
        Outline = B("#547294"), OutlineSoft = B("#344B65"), Wash = B("#213C5C"),
        HeroTextPrimary = B("#EDF4FC"), HeroTextSecondary = B("#C2D3E6"), HeroTextError = B("#FF98A2"),
        StatusSuccess = B("#4ADE80"), StatusWarning = B("#FBBF24"), StatusError = B("#F87171"), StatusNeutral = B("#94A3B8"), BadgeText = B("#0F172A"),
        AlertInfoBg = B("#1E3A8A"), AlertInfoFg = B("#FFFFFF"), AlertWarningBg = B("#78350F"), AlertWarningFg = B("#FFFFFF"),
        AlertErrorBg = B("#7F1D1D"), AlertErrorFg = B("#FFFFFF"), AlertSuccessBg = B("#14532D"), AlertSuccessFg = B("#FFFFFF"),
    };
}

public static class AppTheme
{
    private static readonly Palette LightPalette = Palette.Light();
    private static readonly Palette DarkPalette = Palette.Dark();

    public static Palette P => Application.Current?.ActualThemeVariant == ThemeVariant.Dark ? DarkPalette : LightPalette;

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
