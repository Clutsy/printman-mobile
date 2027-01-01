using Printman.Core.Models;
using Printman.Services;
using Printman.Services.Ipp;
using Printman.Tests.Fakes;
using Printman.Tests.Support;

namespace Printman.Tests.Services;

[TestClass]
[DoNotParallelize]
public sealed class MonochromePolicyPrintServiceTests
{
    [TestInitialize]
    public void ResetSeams() => SettingsStore.OverrideConfigDirectory = null;

    [TestCleanup]
    public void ResetSeamsAfter() => SettingsStore.OverrideConfigDirectory = null;

    private static SettingsService Policy(bool forced) =>
        new(new Settings { Printing = new PrintingSettings { ForceMonochrome = forced } });

    private static PrintJobRequest Request(PrintColorMode mode) =>
        new() { FilePath = "doc.pdf", ColorMode = mode, Copies = 3, JobTitle = "Report" };

    [TestMethod]
    [DataRow(PrintColorMode.Default)]
    [DataRow(PrintColorMode.Color)]
    public async Task PrintAsync_Forced_ChangesDefaultAndColorToMonochrome(PrintColorMode requested)
    {
        var inner = new FakePrintService();
        var decorator = new MonochromePolicyPrintService(inner, Policy(forced: true));

        var original = Request(requested);
        var result = await decorator.PrintAsync(original);

        Assert.IsTrue(result.Success);
        Assert.AreEqual(PrintColorMode.Monochrome, inner.Requests.Single().ColorMode);
        Assert.AreEqual(requested, original.ColorMode, "The caller's request must not change.");
    }

    [TestMethod]
    public async Task PrintAsync_Forced_KeepsEveryOtherFieldOfTheRequest()
    {
        var inner = new FakePrintService();
        var decorator = new MonochromePolicyPrintService(inner, Policy(forced: true));

        await decorator.PrintAsync(Request(PrintColorMode.Color));

        var sent = inner.Requests.Single();
        Assert.AreEqual("doc.pdf", sent.FilePath);
        Assert.AreEqual(3, sent.Copies);
        Assert.AreEqual("Report", sent.JobTitle);
    }

    [TestMethod]
    public async Task PrintAsync_ForcedAndAlreadyMonochrome_PassesTheSameRequest()
    {
        var inner = new FakePrintService();
        var decorator = new MonochromePolicyPrintService(inner, Policy(forced: true));
        var request = Request(PrintColorMode.Monochrome);

        await decorator.PrintAsync(request);

        Assert.AreSame(request, inner.Requests.Single());
    }

    [TestMethod]
    [DataRow(PrintColorMode.Default)]
    [DataRow(PrintColorMode.Color)]
    [DataRow(PrintColorMode.Monochrome)]
    public async Task PrintAsync_NotForced_PassesTheRequestUnchanged(PrintColorMode requested)
    {
        var inner = new FakePrintService();
        var decorator = new MonochromePolicyPrintService(inner, Policy(forced: false));
        var request = Request(requested);

        await decorator.PrintAsync(request);

        Assert.AreSame(request, inner.Requests.Single());
    }

    [TestMethod]
    public async Task PrintAsync_ForwardsProgressAndCancellationAndReturnsTheInnerResult()
    {
        var inner = new FakePrintService { Result = PrintJobResult.Succeeded("Office", 4, 2) };
        var decorator = new MonochromePolicyPrintService(inner, Policy(forced: true));
        var reports = new List<string>();

        var result = await decorator.PrintAsync(Request(PrintColorMode.Color), new Progress<string>(reports.Add), CancellationToken.None);

        Assert.AreEqual("Office", result.PrinterUsed);
        Assert.AreEqual(1, inner.ProgressMessages.Count);
    }

    [TestMethod]
    public async Task PrintAsync_ReadsThePolicyLive_AfterAnUpdate()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        var settings = Policy(forced: false);
        var inner = new FakePrintService();
        var decorator = new MonochromePolicyPrintService(inner, settings);

        await decorator.PrintAsync(Request(PrintColorMode.Color));
        settings.Update(s => s.Printing.ForceMonochrome = true);
        await decorator.PrintAsync(Request(PrintColorMode.Color));
        settings.Update(s => s.Printing.ForceMonochrome = false);
        await decorator.PrintAsync(Request(PrintColorMode.Color));

        CollectionAssert.AreEqual(
            new[] { PrintColorMode.Color, PrintColorMode.Monochrome, PrintColorMode.Color },
            inner.Requests.Select(r => r.ColorMode).ToArray());
    }

    [TestMethod]
    public void IsForced_ReflectsTheSavedFlag()
    {
        Assert.IsFalse(MonochromePolicyPrintService.IsForced(Policy(forced: false)));
        Assert.IsTrue(MonochromePolicyPrintService.IsForced(Policy(forced: true)));
    }

    [TestMethod]
    [DataRow(true, PrintColorMode.Color, true)]
    [DataRow(true, PrintColorMode.Default, false)]
    [DataRow(true, PrintColorMode.Monochrome, false)]
    [DataRow(false, PrintColorMode.Color, false)]
    [DataRow(false, PrintColorMode.Default, false)]
    public void GetOverrideWarning_OnlyWhenColorIsRequestedUnderTheForcedPolicy(bool forced, PrintColorMode requested, bool expectWarning)
    {
        var warning = MonochromePolicyPrintService.GetOverrideWarning(Policy(forced), Request(requested));

        if (expectWarning)
        {
            Assert.AreEqual("Black and white printing is on in Printman settings. Printing in black and white.", warning);
        }
        else
        {
            Assert.IsNull(warning);
        }
    }

    [TestMethod]
    public void Policy_ReachesIppAttributesLive_WithoutRebuildingTheBuilder()
    {
        using var dir = new TempDirectory();
        SettingsStore.OverrideConfigDirectory = dir.Path;
        var printer = IppTestMessages.Printer("fake-printer", "Fake Printer");
        var registry = new FakeSharedPrinterRegistry();
        registry.Capabilities[printer.SystemName] = TestData.Printer(supportsColor: true);
        var settings = Policy(forced: false);
        var builder = new IppPrinterAttributeBuilder(
            registry, new IppJobStore(), new IppDocumentFormats([new FakeDocumentRenderer(".pdf")]), new IppServerSettings(), settings);

        bool ColorSupported() =>
            builder.Build(printer, "ipp://host:631/ipp/print/fake-printer", "http://host:5000/", null).Get("color-supported")!.First!.AsBool() == true;

        Assert.IsTrue(ColorSupported());
        settings.Update(s => s.Printing.ForceMonochrome = true);
        Assert.IsFalse(ColorSupported());
        settings.Update(s => s.Printing.ForceMonochrome = false);
        Assert.IsTrue(ColorSupported());
    }

    [TestMethod]
    public void PrintJobRequest_HasValueEqualityAndWithCopySemantics()
    {
        var a = new PrintJobRequest { FilePath = "x.pdf", Copies = 2 };
        var b = a with { };
        var c = a with { ColorMode = PrintColorMode.Monochrome };

        Assert.AreEqual(a, b);
        Assert.AreNotEqual(a, c);
        Assert.AreEqual(PrintColorMode.Default, a.ColorMode);
    }
}
