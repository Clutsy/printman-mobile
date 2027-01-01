using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Desktop.Services;

namespace Printman.Desktop.Tests;

[TestClass]
public sealed class WindowSizingTests
{
    [TestMethod]
    public void BigScreen_KeepsTheDefaultSize_AndCenters()
    {
        var fit = WindowSizing.Fit(1380, 940, 1200, 900, 0, 0, 2560, 1400);
        Assert.AreEqual(1380, fit.Width);
        Assert.AreEqual(940, fit.Height);
        Assert.AreEqual(1200, fit.MinWidth);
        Assert.AreEqual(900, fit.MinHeight);
        Assert.AreEqual(590, fit.X);
        Assert.AreEqual(230, fit.Y);
    }

    [TestMethod]
    public void SmallScreen_ClampsToTheWorkingAreaMinusMargin_AndLowersTheMinimum()
    {
        // A 1366 by 728 laptop working area (768 minus taskbar).
        var fit = WindowSizing.Fit(1380, 940, 1200, 900, 0, 0, 1366, 728);
        Assert.AreEqual(1366 - WindowSizing.DefaultMargin, fit.Width);
        Assert.AreEqual(728 - WindowSizing.DefaultMargin, fit.Height);
        Assert.AreEqual(1200, fit.MinWidth, "The minimum stays when it still fits.");
        Assert.AreEqual(fit.Height, fit.MinHeight, "A short window cannot keep a taller minimum, so the page scrolls.");
        Assert.IsTrue(fit.X >= 0 && fit.Y >= 0);
    }

    [TestMethod]
    public void WorkingAreaOffset_IsRespected_ForSecondMonitorsAndTopTaskbars()
    {
        var fit = WindowSizing.Fit(1380, 940, 1200, 900, -1920, 40, 1920, 1040);
        Assert.AreEqual(1380, fit.Width);
        Assert.AreEqual(940, fit.Height);
        Assert.AreEqual(-1920 + (1920 - 1380) / 2.0, fit.X);
        Assert.AreEqual(40 + (1040 - 940) / 2.0, fit.Y);
    }

    [TestMethod]
    public void Result_NeverExceedsTheWorkingArea()
    {
        foreach (var (w, h) in new[] { (800.0, 600.0), (1024, 768), (1280, 720), (1366, 768), (1920, 1080), (3840, 2160) })
        {
            var fit = WindowSizing.Fit(1380, 940, 1200, 900, 0, 0, w, h);
            Assert.IsTrue(fit.Width <= w - WindowSizing.DefaultMargin && fit.Height <= h - WindowSizing.DefaultMargin, $"{w}x{h}");
            Assert.IsTrue(fit.MinWidth <= fit.Width && fit.MinHeight <= fit.Height, $"{w}x{h} minimum");
        }
    }
}
