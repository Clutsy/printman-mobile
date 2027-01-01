using Printman.Services.Renderers;

namespace Printman.Tests.Services;

[TestClass]
public sealed class PdfUnitsTests
{
    [TestMethod]
    public void NaturalSize_A4WidthInDips_Is827HundredthsInch()
    {
        // A4 = 595 pt = 793.7 DIP = 8.27 in
        Assert.AreEqual(826.8f, PdfUnits.NaturalSizeHundredthsInch(793.7), 0.1f);
    }

    [TestMethod]
    public void RenderScale_300Dpi_IsPixelsPerDip()
    {
        Assert.AreEqual(300 / 96.0, PdfUnits.RenderScale(300), 1e-9);
    }

    [TestMethod]
    public void RenderScale_NonPositiveDpi_DefaultsTo300()
    {
        Assert.AreEqual(300 / 96.0, PdfUnits.RenderScale(0), 1e-9);
        Assert.AreEqual(300 / 96.0, PdfUnits.RenderScale(-5), 1e-9);
    }
}
