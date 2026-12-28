using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Core.Models;
using Printman.Desktop.Services;
using Printman.Desktop.Themes;
using Printman.Desktop.Views;
using Printman.Services;

namespace Printman.Desktop.Tests;

[TestClass]
public sealed class ThemeTests
{
    private const double AaNormalText = 4.5;

    private static HeadlessUnitTestSession Session =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ThemeTests).Assembly);

    private static readonly ThemeVariant[] Variants = [ThemeVariant.Light, ThemeVariant.Dark];

    /// <summary>Every text brush and the fill it sits on.</summary>
    private static readonly (string Foreground, string Background)[] TextPairs =
    [
        (ThemeKeys.HomeInk, ThemeKeys.HomeSurface),
        (ThemeKeys.HomeInk, ThemeKeys.HomeCanvas),
        (ThemeKeys.HomeInk, ThemeKeys.HomeWash),
        (ThemeKeys.HomeAccent, ThemeKeys.HomeWash),
        (ThemeKeys.HomeOnAccent, ThemeKeys.HomeAccent),
        (ThemeKeys.StatusNeutralForeground, ThemeKeys.StatusNeutral),
        (ThemeKeys.StatusSuccessForeground, ThemeKeys.StatusSuccess),
        (ThemeKeys.StatusWarningForeground, ThemeKeys.StatusWarning),
        (ThemeKeys.StatusErrorForeground, ThemeKeys.StatusError),
        (ThemeKeys.AlertInfoForeground, ThemeKeys.AlertInfoBackground),
        (ThemeKeys.AlertWarningForeground, ThemeKeys.AlertWarningBackground),
        (ThemeKeys.AlertErrorForeground, ThemeKeys.AlertErrorBackground),
        (ThemeKeys.LaneNativeAccent, ThemeKeys.LaneNativeTint),
        (ThemeKeys.LaneWebAccent, ThemeKeys.LaneWebTint),
        (ThemeKeys.QrForeground, ThemeKeys.QrBackground)
    ];

    private static IEnumerable<string> AllKeys() =>
        typeof(ThemeKeys)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.GetRawConstantValue() is string)
            .Select(f => (string)f.GetRawConstantValue()!);

    /// <summary>Keys that point at Fluent theme resources instead of Themes/AppTheme.axaml.</summary>
    private static readonly string[] FluentKeys = [ThemeKeys.TextMuted, ThemeKeys.CardBackground, ThemeKeys.CardBorder];

    private static Color Resolve(string key, ThemeVariant variant)
    {
        Assert.IsTrue(Application.Current!.TryGetResource(key, variant, out var value), $"{key} missing in {variant}.");
        var brush = value as ISolidColorBrush;
        Assert.IsNotNull(brush, $"{key} in {variant} is not a solid color brush.");
        return brush.Color;
    }

    /// <summary>WCAG 2.x relative luminance.</summary>
    internal static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    internal static double ContrastRatio(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    [TestMethod]
    public void ContrastRatio_MatchesWcagReferenceValues()
    {
        Assert.AreEqual(21.0, ContrastRatio(Colors.Black, Colors.White), 0.001);
        Assert.AreEqual(1.0, ContrastRatio(Colors.White, Colors.White), 0.001);
    }

    [TestMethod]
    public async Task EveryThemeKey_ResolvesInLightAndDark()
    {
        await Session.Dispatch(() =>
        {
            var keys = AllKeys().Where(k => !FluentKeys.Contains(k)).ToList();
            Assert.IsGreaterThanOrEqualTo(19, keys.Count);
            foreach (var variant in Variants)
            {
                foreach (var key in keys)
                {
                    Resolve(key, variant);
                }
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task TextAndBackgroundPairs_MeetWcagAaInBothVariants()
    {
        await Session.Dispatch(() =>
        {
            foreach (var variant in Variants)
            {
                foreach (var (fg, bg) in TextPairs)
                {
                    double ratio = ContrastRatio(Resolve(fg, variant), Resolve(bg, variant));
                    Assert.IsGreaterThanOrEqualTo(AaNormalText, ratio,
                        $"{fg} on {bg} in {variant} has contrast {ratio:0.00}:1, below AA {AaNormalText}:1.");
                }
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task StatusAndAlertBrushes_DifferBetweenLightAndDark_QrDoesNot()
    {
        await Session.Dispatch(() =>
        {
            // The info border is one accent blue that already works on both backgrounds, so it stays fixed.
            var themed = AllKeys()
                .Where(k => k.StartsWith("Status", StringComparison.Ordinal) || k.StartsWith("Alert", StringComparison.Ordinal))
                .Where(k => k != ThemeKeys.AlertInfoBorder);
            foreach (var key in themed)
            {
                Assert.AreNotEqual(Resolve(key, ThemeVariant.Light), Resolve(key, ThemeVariant.Dark),
                    $"{key} should differ between Light and Dark.");
            }

            // QR codes stay black on white in every theme so phone scanners keep working.
            Assert.AreEqual(Resolve(ThemeKeys.QrBackground, ThemeVariant.Light), Resolve(ThemeKeys.QrBackground, ThemeVariant.Dark));
            Assert.AreEqual(Resolve(ThemeKeys.QrForeground, ThemeVariant.Light), Resolve(ThemeKeys.QrForeground, ThemeVariant.Dark));

            // Status colors stay distinguishable from each other inside one variant.
            foreach (var variant in Variants)
            {
                var fills = new[] { ThemeKeys.StatusNeutral, ThemeKeys.StatusSuccess, ThemeKeys.StatusWarning, ThemeKeys.StatusError }
                    .Select(k => Resolve(k, variant)).ToList();
                Assert.AreEqual(fills.Count, fills.Distinct().Count(), $"Status fills collide in {variant}.");
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task MainWindow_FollowsThemeVariant_ForStatusBadgeAndAlert()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var window = new MainWindow(serverManager, new WebUiPresenter(), new SettingsService(new Settings()));
            window.Show();
            try
            {
                var badge = window.FindControl<Border>("StatusBadge")!;
                var alert = window.FindControl<Border>("AlertBanner")!;
                var title = window.FindControl<TextBlock>("AlertTitleText")!;

                foreach (var variant in Variants)
                {
                    window.RequestedThemeVariant = variant;
                    window.ShowNotice("Theme check");
                    Dispatcher.UIThread.RunJobs();

                    Assert.AreEqual(Resolve(ThemeKeys.StatusNeutral, variant), ((ISolidColorBrush)badge.Background!).Color, $"Badge fill in {variant}.");
                    Assert.AreEqual(Resolve(ThemeKeys.AlertInfoBackground, variant), ((ISolidColorBrush)alert.Background!).Color, $"Alert fill in {variant}.");
                    Assert.AreEqual(Resolve(ThemeKeys.AlertInfoBorder, variant), ((ISolidColorBrush)alert.BorderBrush!).Color, $"Alert border in {variant}.");
                    Assert.AreEqual(Resolve(ThemeKeys.AlertInfoForeground, variant), ((ISolidColorBrush)title.Foreground!).Color, $"Alert text in {variant}.");
                }
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task LaneChips_FollowThemeVariant()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var window = new MainWindow(serverManager, new WebUiPresenter(), new SettingsService(new Settings()));
            window.Show();
            try
            {
                window.PreviewConnectionInfo(new ServerRuntimeInfo
                {
                    WebUiEnabled = true,
                    WebPort = 5000,
                    LocalUrl = "http://localhost:5000/",
                    SharingEnabled = true,
                    IppPort = 631,
                    SharedPrinters =
                    [
                        new SharedPrinterEndpoint
                        {
                            SystemName = "Brother HL-L2320D",
                            DisplayName = "Printman - Brother HL-L2320D",
                            ResourcePath = "ipp/print/brother-hl-l2320d",
                            IppUrls = ["ipp://192.168.1.25:631/ipp/print/brother-hl-l2320d"]
                        }
                    ]
                });
                Dispatcher.UIThread.RunJobs();

                var card = window.FindControl<Border>("NativeChip")!; // The live chip takes the lane tint and border.

                window.RequestedThemeVariant = ThemeVariant.Light;
                Dispatcher.UIThread.RunJobs();
                var lightBg = ((ISolidColorBrush)card.Background!).Color;
                var lightBorder = ((ISolidColorBrush)card.BorderBrush!).Color;

                window.RequestedThemeVariant = ThemeVariant.Dark;
                Dispatcher.UIThread.RunJobs();
                var darkBg = ((ISolidColorBrush)card.Background!).Color;
                var darkBorder = ((ISolidColorBrush)card.BorderBrush!).Color;

                Assert.AreNotEqual(lightBg, darkBg, "Card fill must follow the theme without a re-render.");
                Assert.AreNotEqual(lightBorder, darkBorder, "Card border must follow the theme without a re-render.");
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public void ColorLiterals_LiveOnlyInThemeDictionary()
    {
        var root = FindDesktopSourceRoot();
        var themeDir = Path.Combine(root, "Themes") + Path.DirectorySeparatorChar;
        // Hex colors (3, 4, 6, 8 digits), Color.Parse or Color.From*, Colors.*, Brushes.*, and named colors in
        // brush attributes. {Binding} and {DynamicResource} start with "{", and Transparent is allowed.
        var literal = new Regex(
            "#(?:[0-9A-Fa-f]{3,4}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})\\b|Color\\.(Parse|From\\w+)\\(|Colors\\.|Brushes\\.\\w+|(Background|Foreground|BorderBrush|Fill|Stroke)=\"(?!\\{|Transparent\")[A-Za-z]+\"",
            RegexOptions.Compiled);

        var offenders = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".axaml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => !f.StartsWith(themeDir, StringComparison.Ordinal))
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (File: f, Line: i + 1, Text: line)))
            .Where(x => literal.IsMatch(x.Text))
            .Select(x => $"{Path.GetRelativePath(root, x.File)}:{x.Line}: {x.Text.Trim()}")
            .ToList();

        Assert.AreEqual(0, offenders.Count, "Color literals outside Themes/:\n" + string.Join("\n", offenders));
    }

    [TestMethod]
    public void AppXaml_MergesTheThemeDictionary()
    {
        var appXaml = File.ReadAllText(Path.Combine(FindDesktopSourceRoot(), "App.axaml"));
        StringAssert.Contains(appXaml, "Themes/AppTheme.axaml");
    }

    internal static string FindDesktopSourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Printman.Desktop");
            if (File.Exists(Path.Combine(candidate, "Printman.Desktop.csproj")))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate src/Printman.Desktop from " + AppContext.BaseDirectory);
    }
}
