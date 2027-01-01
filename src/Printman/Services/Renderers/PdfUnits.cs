namespace Printman.Services.Renderers;

/// <summary>
/// Unit conversions for Windows.Data.Pdf page sizes. Kept portable (no Windows types)
/// so unit tests run on every platform.
/// </summary>
public static class PdfUnits
{
    /// <summary>Windows.Data.Pdf page sizes are expressed in 1/96 inch units (DIPs), not points.</summary>
    public const double DipsPerInch = 96.0;

    /// <summary>Bitmap pixels per page DIP when rasterizing at <paramref name="dpi"/> (default 300).</summary>
    public static double RenderScale(int dpi) => (dpi > 0 ? dpi : 300) / DipsPerInch;

    /// <summary>Converts a page dimension in DIPs to GDI+ 1/100 inch units.</summary>
    public static float NaturalSizeHundredthsInch(double pageDips) => (float)(pageDips / DipsPerInch * 100.0);
}
