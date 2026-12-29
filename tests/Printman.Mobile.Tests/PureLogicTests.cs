using Printman.Mobile.Core;
using Printman.Mobile.Print;
using Xunit;

namespace Printman.Mobile.Tests;

public class PairUrlParserTests
{
    [Theory]
    [InlineData("http://host:5000/?pin=1234")]
    [InlineData("host:5000/?pin=1234")]
    [InlineData("https://print.example.com/path?pin=abcd")]
    [InlineData("192.168.1.10:5000")]
    public void AcceptsValidUrls(string input)
    {
        var result = PairUrlParser.Parse(input);
        Assert.True(result.Success);
        Assert.NotNull(result.Parsed);
        Assert.Equal(PairUrlError.None, result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://host :5000")]
    [InlineData("ftp://host:5000")]
    [InlineData("http://host:99999")]
    [InlineData("http://host:5000/?pin=has space")]
    public void RejectsInvalidUrls(string input)
    {
        var result = PairUrlParser.Parse(input);
        Assert.False(result.Success);
        Assert.Equal(PairUrlError.InvalidUrl, result.Error);
    }

    [Theory]
    [InlineData("http://host:5000/?pin=12")]
    [InlineData("http://host:5000/?pin=123456789")]
    [InlineData("http://host:5000/?pin=has%20space")]
    public void RejectsInvalidPins(string input)
    {
        var result = PairUrlParser.Parse(input);
        Assert.False(result.Success);
        Assert.Equal(PairUrlError.InvalidPin, result.Error);
    }

    [Fact]
    public void NormalizesUrlAndExtractsPin()
    {
        var result = PairUrlParser.Parse("host:5000/anything?pin=1234");
        Assert.True(result.Success);
        Assert.Equal("http://host:5000", result.Parsed!.Url);
        Assert.Equal("1234", result.Parsed.Pin);
    }

    [Fact]
    public void AcceptsSixDigitServerPin()
    {
        var result = PairUrlParser.Parse("http://host:5000/?pin=123456");
        Assert.True(result.Success);
        Assert.Equal("http://host:5000", result.Parsed!.Url);
        Assert.Equal("123456", result.Parsed.Pin);
    }

    [Fact]
    public void NestedPairUrlOverridesPin()
    {
        var nested = Uri.EscapeDataString("http://host:5000/?pin=1111");
        var result = PairUrlParser.Parse($"printman://pair?url={nested}&pin=2222");
        Assert.True(result.Success);
        Assert.Equal("http://host:5000", result.Parsed!.Url);
        Assert.Equal("2222", result.Parsed.Pin);
    }

    [Fact]
    public void PairUrlWithoutNestedUrlFails()
    {
        var result = PairUrlParser.Parse("printman://pair?pin=1234");
        Assert.False(result.Success);
        Assert.Equal(PairUrlError.InvalidUrl, result.Error);
    }

    [Theory]
    [InlineData("1234", true)]
    [InlineData("abcd", true)]
    [InlineData("12345678", true)]
    [InlineData("123", false)]
    [InlineData("has space", false)]
    public void ValidPinCheck(string pin, bool expected)
    {
        Assert.Equal(expected, PairUrlParser.IsValidPin(pin));
    }
}

public class PrintmanNsdParserTests
{
    private static Dictionary<string, string> Txt(params (string Key, string Value)[] pairs)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in pairs) map[pair.Key] = pair.Value;
        return map;
    }

    [Fact]
    public void ResolvesDesktopServiceWithAdminUrl()
    {
        var txt = Txt(
            ("ty", "Printman Microsoft Print to PDF"),
            ("product", "(Printman Microsoft Print to PDF)"),
            ("adminurl", "http://desktop-printman.local:5000/"));
        var server = PrintmanNsdParser.FromTxt(txt, "192.168.1.52", "Microsoft Print to PDF");
        Assert.NotNull(server);
        Assert.Equal("http://192.168.1.52:5000", server!.Url);
        Assert.Equal("Printman · Microsoft Print to PDF", server.Name);
        Assert.Equal("Microsoft Print to PDF", server.PrinterName);
        Assert.Equal("192.168.1.52", server.Host);
        Assert.Equal(5000, server.Port);
    }

    [Fact]
    public void FallsBackToAdvertisedMdnsHost()
    {
        var txt = Txt(
            ("ty", "Printman Desk"),
            ("adminurl", "http://desktop-printman.local:5000/"));
        var server = PrintmanNsdParser.FromTxt(txt, null, "Desk");
        Assert.NotNull(server);
        Assert.Equal("http://desktop-printman.local:5000", server!.Url);
    }

    [Fact]
    public void IgnoresServicesWithoutPrintmanMarkerOrAdminUrl()
    {
        var otherPrinter = Txt(("ty", "HP LaserJet"), ("adminurl", "http://printer.local/"));
        Assert.Null(PrintmanNsdParser.FromTxt(otherPrinter, "192.168.1.20", "HP LaserJet"));
        var noAdminUrl = Txt(("ty", "Printman Desk"), ("product", "(Printman Desk)"));
        Assert.Null(PrintmanNsdParser.FromTxt(noAdminUrl, "192.168.1.52", "Desk"));
        Assert.Null(PrintmanNsdParser.FromTxt(Txt(), "192.168.1.52", "Desk"));
    }

    [Fact]
    public void HandlesScopedIpv6Host()
    {
        var txt = Txt(("ty", "Printman Desk"), ("adminurl", "http://desktop-printman.local:5000/"));
        var server = PrintmanNsdParser.FromTxt(txt, "fe80::1%wlan0", "Desk");
        Assert.NotNull(server);
        Assert.Equal("http://[fe80::1]:5000", server!.Url);
    }

    [Fact]
    public void UsesServiceNameWhenTypeHasNoPrinter()
    {
        var txt = Txt(("product", "(Printman)"), ("adminurl", "http://desk.local:5050/"));
        var server = PrintmanNsdParser.FromTxt(txt, "10.0.0.5", "Printman - Desk");
        Assert.NotNull(server);
        Assert.Equal("http://10.0.0.5:5050", server!.Url);
        Assert.Equal("Printman - Desk", server.PrinterName);
    }
}

public class PageRangeValidatorTests
{
    [Theory]
    [InlineData("all")]
    [InlineData("")]
    [InlineData("5")]
    [InlineData("1,3,5")]
    [InlineData("2-5")]
    [InlineData(":4")]
    [InlineData("1:")]
    [InlineData("3-1")]
    [InlineData("1-3,6,8-")]
    [InlineData("50000")]
    public void AcceptsValidExpressions(string expression)
    {
        Assert.True(PageRangeValidator.IsValid(expression));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1--3")]
    [InlineData("1:3:5")]
    [InlineData("50001")]
    [InlineData("1-20000")]
    [InlineData("1.5")]
    [InlineData("abc")]
    public void RejectsInvalidExpressions(string expression)
    {
        Assert.False(PageRangeValidator.IsValid(expression));
    }
}

public class PageSelectionTests
{
    [Theory]
    [InlineData(null, "all")]
    [InlineData("all", "all")]
    [InlineData("even", "even")]
    [InlineData("odd", "odd")]
    [InlineData("3", "single")]
    [InlineData("2-5", "range")]
    public void ModeForExpression(string? expression, string expected)
    {
        Assert.Equal(expected, PageSelection.ModeFor(expression));
    }

    [Fact]
    public void EvenOddConvertsToExplicitPages()
    {
        Assert.Equal("2,4,6", PageSelection.EvenOdd(6, true));
        Assert.Equal("1,3,5", PageSelection.EvenOdd(6, false));
        Assert.Equal("", PageSelection.EvenOdd(0, true));
        Assert.Equal("", PageSelection.EvenOdd(1, true));
    }
}

public class PrintServiceMapperTests
{
    [Fact]
    public void PageRangesConvertToServerExpression()
    {
        Assert.Equal("1", PrintServiceMapper.PageRangeString(new[] { (0, 0) }));
        Assert.Equal("1-3", PrintServiceMapper.PageRangeString(new[] { (0, 2) }));
        Assert.Equal("2-4", PrintServiceMapper.PageRangeString(new[] { (1, 3) }));
        Assert.Equal("2-4", PrintServiceMapper.PageRangeString(new[] { (3, 1) }));
        Assert.Equal("1-3,6,8-", PrintServiceMapper.PageRangeString(new[] { (0, 2), (5, 5), (7, int.MaxValue) }));
        Assert.Equal("all", PrintServiceMapper.PageRangeString(null));
        Assert.Equal("all", PrintServiceMapper.PageRangeString(new[] { (0, 2) }, allPages: true));
    }

    [Fact]
    public void ColorAndDuplexMapping()
    {
        Assert.Equal("color", PrintServiceMapper.ColorString(2, 2, 1));
        Assert.Equal("mono", PrintServiceMapper.ColorString(1, 2, 1));
        Assert.Null(PrintServiceMapper.ColorString(0, 2, 1));
        Assert.Equal("simplex", PrintServiceMapper.DuplexString(0, 0, 1, 2));
        Assert.Equal("vertical", PrintServiceMapper.DuplexString(1, 0, 1, 2));
        Assert.Equal("horizontal", PrintServiceMapper.DuplexString(2, 0, 1, 2));
        Assert.Null(PrintServiceMapper.DuplexString(9, 0, 1, 2));
    }

    [Fact]
    public void SafeUploadNameSanitizes()
    {
        Assert.Equal("my_report_2.pdf", PrintServiceMapper.SafeUploadName("my/report:2"));
        Assert.Equal("document.pdf", PrintServiceMapper.SafeUploadName(""));
        Assert.Equal("report.pdf", PrintServiceMapper.SafeUploadName("report.pdf"));
    }

    [Fact]
    public void MatchPaperNameUsesIdOrDimensions()
    {
        var printer = new Printer
        {
            Name = "Test",
            PaperSizes = new[]
            {
                new PaperSize("A4", 210, 297, "iso_a4_210x297mm"),
                new PaperSize("Letter", 215.9, 279.4, "na_letter_8.5x11in"),
            },
        };
        Assert.Equal("A4", PrintServiceMapper.MatchPaperName(printer, "iso_a4_210x297mm", 0, 0));
        Assert.Equal("Letter", PrintServiceMapper.MatchPaperName(printer, "unknown", 8504, 11000));
        Assert.Null(PrintServiceMapper.MatchPaperName(null, "iso_a4_210x297mm", 0, 0));
    }
}

public class QrDecoderTests
{
    private const string Payload = "printman://pair?url=http%3A%2F%2F192.168.1.52%3A58030&pin=123456";

    private static ZXing.Common.BitMatrix Encode()
    {
        var writer = new ZXing.BarcodeWriterGeneric
        {
            Format = ZXing.BarcodeFormat.QR_CODE,
            Options = new ZXing.QrCode.QrCodeEncodingOptions { Width = 420, Height = 420, Margin = 4 },
        };
        return writer.Encode(Payload);
    }

    private static byte[] FrameWithQr(int width, int height)
    {
        var qr = Encode();
        var luma = new byte[width * height];
        Array.Fill(luma, (byte)235);
        var left = (width - qr.Width) / 2;
        var top = (height - qr.Height) / 2;
        for (var y = 0; y < qr.Height; y++)
        {
            for (var x = 0; x < qr.Width; x++)
            {
                if (qr[x, y]) luma[(top + y) * width + left + x] = 20;
            }
        }
        return luma;
    }

    [Fact]
    public void DecodesQrInLandscapePreviewFrame()
    {
        const int width = 1280, height = 720;
        Assert.Equal(Payload, QrDecoder.DecodeLuminance(FrameWithQr(width, height), width, height));
    }

    [Fact]
    public void DecodesQrInRotatedPortraitFrame()
    {
        const int width = 1280, height = 720;
        var landscape = FrameWithQr(width, height);
        var portrait = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                portrait[x * height + (height - 1 - y)] = landscape[y * width + x];
            }
        }
        Assert.Equal(Payload, QrDecoder.DecodeLuminance(portrait, height, width));
    }

    [Fact]
    public void IgnoresBlankFrame()
    {
        var luma = new byte[1280 * 720];
        Array.Fill(luma, (byte)200);
        Assert.Null(QrDecoder.DecodeLuminance(luma, 1280, 720));
    }
}
