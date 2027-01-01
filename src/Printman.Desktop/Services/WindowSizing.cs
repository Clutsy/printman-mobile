namespace Printman.Desktop.Services;

/// <summary>The size, minimum size, and top-left position a window gets on a given screen. All values are DIPs.</summary>
public readonly record struct WindowFit(double Width, double Height, double MinWidth, double MinHeight, double X, double Y);

/// <summary>
/// Pure sizing rules for the main window. The window never opens larger than the screen working area
/// (minus a margin for title bar, shadow, and taskbar rounding). On a small screen the minimum size shrinks
/// with the window, so the page scrolls instead of the window running off screen.
/// </summary>
public static class WindowSizing
{
    /// <summary>Space kept free around the window inside the working area, per axis.</summary>
    public const double DefaultMargin = 24;

    public static WindowFit Fit(
        double desiredWidth, double desiredHeight,
        double minWidth, double minHeight,
        double workX, double workY, double workWidth, double workHeight,
        double margin = DefaultMargin)
    {
        var maxWidth = Math.Max(1, workWidth - margin);
        var maxHeight = Math.Max(1, workHeight - margin);
        var width = Math.Min(desiredWidth, maxWidth);
        var height = Math.Min(desiredHeight, maxHeight);
        return new WindowFit(
            width,
            height,
            Math.Min(minWidth, width),
            Math.Min(minHeight, height),
            workX + (workWidth - width) / 2,
            workY + (workHeight - height) / 2);
    }
}
