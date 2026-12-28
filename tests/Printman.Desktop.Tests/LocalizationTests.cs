using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Core.Models;
using Printman.Desktop.Controls;
using Printman.Desktop.Localization;
using Printman.Desktop.Resources;
using Printman.Desktop.Services;
using Printman.Desktop.Views;
using Printman.Services;

namespace Printman.Desktop.Tests;

[TestClass]
public sealed class LocalizationTests
{
    private static HeadlessUnitTestSession Session =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(LocalizationTests).Assembly);

    private static readonly string Root = ThemeTests.FindDesktopSourceRoot();

    private static Dictionary<string, string> ReadResx()
    {
        var doc = XDocument.Load(Path.Combine(Root, "Resources", "Strings.resx"));
        return doc.Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!, StringComparer.Ordinal);
    }

    private static IEnumerable<string> SourceFiles(params string[] extensions) =>
        Directory.EnumerateFiles(Root, "*.*", SearchOption.AllDirectories)
            .Where(f => extensions.Any(e => f.EndsWith(e, StringComparison.Ordinal)))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    // ---- Catalog integrity ----

    [TestMethod]
    public void StringsClass_MirrorsResx_AndEveryValueIsNonEmpty()
    {
        var resx = ReadResx();
        var props = typeof(Strings).GetProperties(BindingFlags.Public | BindingFlags.Static).ToDictionary(p => p.Name, StringComparer.Ordinal);

        CollectionAssert.AreEquivalent(resx.Keys.ToList(), props.Keys.ToList(),
            "Strings.cs and Strings.resx must list the same keys.");

        foreach (var (key, english) in resx)
        {
            Assert.IsFalse(string.IsNullOrEmpty(english), $"{key} is empty.");
            Assert.AreEqual(english, (string)props[key].GetValue(null)!, $"Strings.{key} does not return the resx text.");
        }
    }

    [TestMethod]
    public void PluralKeys_HaveOtherForm_AndDefaultCultureIsEnglish()
    {
        var resx = ReadResx();
        var bases = resx.Keys.Where(k => k.EndsWith("_One", StringComparison.Ordinal)).Select(k => k[..^4]).ToList();
        Assert.IsGreaterThanOrEqualTo(3, bases.Count);
        foreach (var b in bases)
        {
            Assert.IsTrue(resx.ContainsKey($"{b}_Other"), $"{b}_One needs {b}_Other.");
        }

        Assert.AreEqual("1 printer", Loc.Plural("Shared_Count", 1));
        Assert.AreEqual("0 printers", Loc.Plural("Shared_Count", 0));
        Assert.AreEqual("4 printers", Loc.Plural("Shared_Count", 4));
        Assert.AreEqual("Sharing 1 printer", Loc.Plural("Footer_Sharing", 1));
        Assert.AreEqual("Zero", Loc.PluralCategoryForTests("ar", 0));
        Assert.AreEqual("Two", Loc.PluralCategoryForTests("ar", 2));
        Assert.AreEqual("Few", Loc.PluralCategoryForTests("ar", 7));
        Assert.AreEqual("Many", Loc.PluralCategoryForTests("ar", 15));
        Assert.AreEqual("Other", Loc.PluralCategoryForTests("ar", 100));
    }

    [TestMethod]
    public void EveryResxKey_IsUsedAndEveryUsedKeyExists()
    {
        var resx = ReadResx();
        var code = string.Join("\n", SourceFiles(".axaml", ".cs")
            .Where(f => !f.EndsWith($"{Path.DirectorySeparatorChar}Strings.cs", StringComparison.Ordinal))
            .Select(File.ReadAllText));

        // Keys that XAML references with {loc:Loc Key}.
        var xamlKeys = SourceFiles(".axaml")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\{loc:Loc\s+([A-Za-z0-9_]+)\}").Select(m => m.Groups[1].Value))
            .ToHashSet();
        var missing = xamlKeys.Where(k => !resx.ContainsKey(k)).ToList();
        Assert.AreEqual(0, missing.Count, "XAML uses keys missing from Strings.resx: " + string.Join(", ", missing));

        var unused = resx.Keys.Where(k =>
        {
            if (xamlKeys.Contains(k) || code.Contains($"Strings.{k}", StringComparison.Ordinal)) return false;
            // Plural keys are used through their base name, for example Loc.Plural("Shared_Count", n).
            var plural = Regex.Match(k, "^(.*)_(Zero|One|Two|Few|Many|Other)$");
            return !(plural.Success && code.Contains($"\"{plural.Groups[1].Value}\"", StringComparison.Ordinal));
        }).ToList();
        Assert.AreEqual(0, unused.Count, "Unused keys in Strings.resx: " + string.Join(", ", unused));
    }

    // ---- No literal user text in XAML or C# ----

    private static readonly string[] TextAttributes =
        ["Text", "Content", "Header", "Title", "Watermark", "PlaceholderText", "ToolTip.Tip", "AutomationProperties.Name"];

    [TestMethod]
    public void Xaml_HasNoLiteralUserText()
    {
        // Allowlist: values that hold only digits and glyphs (no letters) are not words, for example Text="5000".
        var letter = new Regex(@"\p{L}");
        var offenders = new List<string>();

        foreach (var file in SourceFiles(".axaml").Where(f => !f.Contains($"{Path.DirectorySeparatorChar}Themes{Path.DirectorySeparatorChar}")))
        {
            var xml = Regex.Replace(File.ReadAllText(file), "<!--.*?-->", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
            foreach (var attr in TextAttributes)
            {
                var pattern = new Regex($@"(?<![\w.]){Regex.Escape(attr)}\s*=\s*""([^""]*)""");
                foreach (Match m in pattern.Matches(xml))
                {
                    var value = m.Groups[1].Value;
                    if (value.StartsWith('{') || !letter.IsMatch(value)) continue;
                    var line = xml[..m.Index].Count(c => c == '\n') + 1;
                    offenders.Add($"{Path.GetFileName(file)}:{line}: {attr}=\"{value}\"");
                }
            }

            // Element text such as <TextBlock>Hello</TextBlock>.
            foreach (Match m in Regex.Matches(xml, @">\s*([^<>{}\s][^<>{}]*?)\s*<"))
            {
                if (!letter.IsMatch(m.Groups[1].Value)) continue;
                var line = xml[..m.Index].Count(c => c == '\n') + 1;
                offenders.Add($"{Path.GetFileName(file)}:{line}: element text \"{m.Groups[1].Value}\"");
            }
        }

        Assert.AreEqual(0, offenders.Count, "Literal text in XAML (use {loc:Loc Key} or {x:Static}):\n" + string.Join("\n", offenders));
    }

    /// <summary>One token of C# source: a comment, a char literal, or a string literal.</summary>
    private static readonly Regex CSharpToken = new(
        @"//[^\n]*|/\*.*?\*/|'(?:[^'\\\n]|\\.)'|\$?""""""(?:.|\n)*?""""""|(?:\$@|@\$?)""(?:[^""]|"""")*""|\$?""(?:[^""\\\n]|\\.)*""",
        RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>
    /// String literals with two or more words that may stay in C#. Each entry names the file, a pattern for the
    /// source line, and the reason. Nothing else may hold a phrase: user text belongs in Strings.resx.
    /// </summary>
    private static readonly (string File, string LinePattern, string Reason)[] LiteralAllowlist =
    [
        ("App.axaml.cs", @"Trace\.WriteLine\(", "Trace output for developers, never shown in the UI."),
        ("AppMetadata.cs", ".*", "Author, copyright, and license names are proper nouns and legal text, not translated."),
        ("DesktopServerManager.cs", @"baseMessage\.Contains\(""address already in use""", "Matches the OS socket error text, not shown to the user."),
        ("MacLaunchAgent.cs", ".*", "Apple property list markup and the LaunchServices tool path. File format, never shown in the UI."),
        ("LinuxAutostartEntry.cs", ".*", "XDG desktop entry markup. File format, never shown in the UI."),
    ];

    private static IEnumerable<string> UiCSharpFiles() =>
        SourceFiles(".cs").Where(f =>
        {
            var relative = Path.GetRelativePath(Root, f);
            var top = relative.Split(Path.DirectorySeparatorChar)[0];
            return top is not ("Resources" or "Localization" or "Themes");
        });

    internal static List<string> FindPhraseLiterals(string file, string source)
    {
        var words = new Regex(@"\p{L}{2,}\s+\p{L}{2,}");
        var single = new[]
        {
            new Regex(@"\b(Text|Content|Header|Title|ToolTipText)\s*=\s*\$?""[^""]*\p{L}{2,}"),
            new Regex(@"TrayMenuIds\.Create\([^,]+,\s*\$?""[^""]*\p{L}{2,}"),
            new Regex(@"AutomationProperties\.SetName\([^,]+,\s*\$?""[^""]*\p{L}{2,}"),
            new Regex(@"ShowNotice\(\$?""[^""]*\p{L}{2,}"),
            new Regex(@"ErrorMessage\s*=\s*\$?""[^""]*\p{L}{2,}"),
        };
        var name = Path.GetFileName(file);
        var lines = source.Split('\n');
        var found = new List<string>();
        var seenLines = new HashSet<int>();

        void Report(int index, string why)
        {
            var line = source[..index].Count(c => c == '\n');
            var text = lines[line].Trim();
            var allowed = LiteralAllowlist.Any(a => a.File == name && Regex.IsMatch(text, a.LinePattern));
            if (!allowed && seenLines.Add(line))
            {
                found.Add($"{name}:{line + 1}: {why}: {text}");
            }
        }

        foreach (Match token in CSharpToken.Matches(source))
        {
            var value = token.Value;
            if (value.StartsWith("//", StringComparison.Ordinal) || value.StartsWith("/*", StringComparison.Ordinal) || value[0] == '\'')
            {
                continue;
            }
            // Drop {interpolations} so "v{version}" and "[{time:HH:mm}]" count as symbols, not words.
            // An interpolation counts as empty, so "Saved {count} files" still reads as two words.
            var text = Regex.Replace(value, @"\{[^{}]*\}", "");
            if (words.IsMatch(text))
            {
                Report(token.Index, "phrase literal");
            }
        }

        // Single words are fine in general, but not when assigned to a text property or accessible name.
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
            var code = Regex.Replace(lines[i], @"\{[^}]*\}", "{}");
            if (single.Any(p => p.IsMatch(code)))
            {
                var offset = string.Join("\n", lines.Take(i)).Length + (i > 0 ? 1 : 0);
                Report(offset, "text property literal");
            }
        }
        return found;
    }

    [TestMethod]
    public void CSharpUi_HasNoLiteralUserText()
    {
        // Scans every .cs file under src/Printman.Desktop except Resources/, Localization/, Themes/, obj/, bin/.
        var offenders = UiCSharpFiles().SelectMany(f => FindPhraseLiterals(f, File.ReadAllText(f))).ToList();
        Assert.AreEqual(0, offenders.Count, "Literal user text in C# (use Strings.* or Loc.Format, or add a reasoned allowlist entry):\n" + string.Join("\n", offenders));
    }

    [TestMethod]
    public void LiteralScanner_FlagsPhrases_AndIgnoresCommentsSymbolsAndAllowedLines()
    {
        const string file = "Fake.cs";
        Assert.AreEqual(1, FindPhraseLiterals(file, "var a = \"Hello world\";").Count, "Plain phrase.");
        Assert.AreEqual(1, FindPhraseLiterals(file, "var a = $\"Saved {count} files\";").Count, "Interpolated phrase.");
        Assert.AreEqual(1, FindPhraseLiterals(file, "var a = @\"Two\nwords here\";").Count, "Verbatim phrase.");
        Assert.AreEqual(1, FindPhraseLiterals(file, "var a = \"\"\"\n  Raw text block\n  \"\"\";").Count, "Raw phrase.");
        Assert.AreEqual(1, FindPhraseLiterals(file, "Label.Text = \"Refresh\";").Count, "Single word in a text property.");
        Assert.AreEqual(0, FindPhraseLiterals(file, "// \"Hello world\" in a comment\nvar a = 5; /* \"two words\" */").Count, "Comments.");
        Assert.AreEqual(0, FindPhraseLiterals(file, "var a = \"http://localhost:5000/\"; var b = $\"v{version}\"; var c = \"ipp\";").Count, "URLs and symbols.");
        Assert.AreEqual(0, FindPhraseLiterals("App.axaml.cs", "Trace.WriteLine($\"Shutdown error: {ex}\");").Count, "Allowlisted Trace line.");
        Assert.AreEqual(1, FindPhraseLiterals("Other.cs", "Trace.WriteLine($\"Shutdown error: {ex}\");").Count, "The allowlist is per file.");
    }

    // ---- Culture switching and RTL ----

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo _previous = Loc.Culture;

        public CultureScope(string culture, Func<string, string> transform)
        {
            Loc.CatalogOverride = (key, c) => c.TwoLetterISOLanguageName == "en" ? null : transform(Loc.English(key));
            Loc.Culture = CultureInfo.GetCultureInfo(culture);
        }

        public void Dispose()
        {
            Loc.Culture = _previous;
            Loc.CatalogOverride = null;
        }
    }

    [TestMethod]
    public async Task EnglishCulture_IsLeftToRight_EvenWhenOsCultureIsRtlWithoutCatalog()
    {
        // Runs on the UI session thread. Culture changes refresh bindings of controls that earlier tests
        // created there, and those bindings throw when another thread raises the event.
        await Session.Dispatch(() =>
        {
            Assert.AreEqual(FlowDirection.LeftToRight, Loc.FlowDirection);
            var previous = Loc.Culture;
            try
            {
                Loc.Culture = CultureInfo.GetCultureInfo("ar");
                Assert.IsFalse(Loc.HasCatalog(Loc.Culture), "No Arabic catalog ships yet.");
                Assert.AreEqual(FlowDirection.LeftToRight, Loc.FlowDirection, "An RTL OS culture without a catalog must not mirror English text.");
            }
            finally
            {
                Loc.Culture = previous;
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task SwitchingToRtlCatalog_UpdatesTextLive_AndMirrorsLayout_WithoutLayoutEdits()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var window = new MainWindow(serverManager, new WebUiPresenter(), new SettingsService(new Settings()));
            window.Show();
            try
            {
                var primary = window.FindControl<Button>("PrimaryActionButton")!;
                Assert.AreEqual(FlowDirection.LeftToRight, window.FlowDirection);
                double ltrX = primary.TranslatePoint(new Point(0, 0), window)!.Value.X;

                using (new CultureScope("ar", english => "ar:" + english))
                {
                    Dispatcher.UIThread.RunJobs();
                    Assert.AreEqual("ar:Stopped", window.FindControl<TextBlock>("StatusBadgeText")!.Text, "Code-set text refreshes on culture change.");
                    Assert.AreEqual("ar:" + Loc.English("Main_WindowTitle"), window.Title);
                    Assert.AreEqual(FlowDirection.RightToLeft, window.FlowDirection);

                    window.UpdateLayout();
                    double rtlX = primary.TranslatePoint(new Point(0, 0), window)!.Value.X;
                    Assert.IsLessThan(window.Bounds.Width / 2, ltrX, "Actions start on the left in LTR.");
                    Assert.IsGreaterThan(window.Bounds.Width / 2, rtlX, "Actions mirror to the right in RTL.");
                }

                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual(FlowDirection.LeftToRight, window.FlowDirection);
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
    public async Task RtlMainWindow_Constructs_AndLatinDataStaysLeftToRight()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            typeof(DesktopServerManager)
                .GetProperty(nameof(DesktopServerManager.InstalledPrinters))!
                .GetSetMethod(nonPublic: true)!
                .Invoke(serverManager, [new List<PrinterInfo> { new() { Name = "Brother HL-L2320D" } }]);
            var window = new MainWindow(serverManager, new WebUiPresenter(),
                new SettingsService(new Settings { Sharing = new SharingSettings { Enabled = true, SelectedPrinters = ["Brother HL-L2320D"] } }));
            window.FlowDirection = FlowDirection.RightToLeft;
            window.Show();
            try
            {
                window.PreviewConnectionInfo(new ServerRuntimeInfo
                {
                    WebUiEnabled = true,
                    WebPort = 5000,
                    RequireAuth = true,
                    Pin = "123456",
                    LocalUrl = "http://localhost:5000/",
                    LanUrls = ["http://192.168.1.25:5000/", "http://10.0.0.7:5000/"],
                    SharingEnabled = true,
                    IppPort = 631,
                    MdnsActive = true,
                    SharedPrinters =
                    [
                        new SharedPrinterEndpoint
                        {
                            SystemName = "Brother HL-L2320D",
                            DisplayName = "Printman - Brother HL-L2320D",
                            ResourcePath = "ipp/print/brother-hl-l2320d",
                            IppUrls = ["ipp://desk-pc.local:631/ipp/print/brother-hl-l2320d", "ipp://192.168.1.25:631/ipp/print/brother-hl-l2320d"]
                        }
                    ]
                });
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.AreEqual(FlowDirection.RightToLeft, window.FlowDirection);
                Assert.AreEqual(FlowDirection.RightToLeft, window.FindControl<Button>("PrimaryActionButton")!.FlowDirection, "Translatable chrome inherits RTL.");
                var pinLabel = window.FindControl<TextBlock>("PinLabelText")!;
                var pinDigits = window.FindControl<TextBlock>("PinDisplayText")!;
                Assert.AreEqual(FlowDirection.RightToLeft, pinLabel.FlowDirection, "The translatable PIN label inherits RTL.");
                Assert.AreEqual("PIN", pinLabel.Text);
                Assert.AreEqual("123456", pinDigits.Text, "The LTR block holds only the PIN digits.");
                var qr = window.FindControl<QrCodeControl>("LanQrCode")!;
                var bypass = typeof(Visual).GetProperty("BypassFlowDirectionPolicies", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!;
                Assert.IsTrue((bool)bypass.GetValue(qr)!, "The QR code is a picture and must never mirror.");

                foreach (var name in new[]
                         {
                             "LanUrlSelector", "SingleLanUrlText",
                             "PinDisplayText", "IppHostSelector", "FooterDomainLinkButton", "LanQrCode"
                         })
                {
                    Assert.AreEqual(FlowDirection.LeftToRight, window.FindControl<Control>(name)!.FlowDirection, $"{name} shows Latin data and must stay LTR.");
                }

                var urlBlocks = window.FindControl<StackPanel>("PrintersListPanel")!
                    .GetVisualDescendants().OfType<SelectableTextBlock>().Where(b => b.IsVisible && !string.IsNullOrEmpty(b.Text)).ToList();
                Assert.IsGreaterThan(0, urlBlocks.Count);
                foreach (var block in urlBlocks)
                {
                    Assert.AreEqual(FlowDirection.LeftToRight, block.FlowDirection, "Shared printer URLs must stay LTR.");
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
    public async Task RtlAboutWindow_Constructs_AndLatinDataStaysLeftToRight()
    {
        await Session.Dispatch(() =>
        {
            var about = new AboutWindow(new WebUiPresenter(), new UpdateChecker());
            about.FlowDirection = FlowDirection.RightToLeft;
            about.Show();
            try
            {
                about.UpdateLayout();
                foreach (var name in new[]
                         {
                             "VersionText", "AuthorLinkButton", "WebsiteLinkButton", "GitHubLinkButton",
                             "SponsorLinkButton", "SupportEmailButton"
                         })
                {
                    Assert.AreEqual(FlowDirection.LeftToRight, about.FindControl<Control>(name)!.FlowDirection, $"{name} shows Latin data and must stay LTR.");
                }
                Assert.AreEqual(FlowDirection.RightToLeft, about.FindControl<Button>("CloseAboutButton")!.FlowDirection);
            }
            finally
            {
                about.Close();
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task CultureChanged_RaisesOnUiThread_WhenCultureIsSetFromAnotherThread()
    {
        await Session.Dispatch(() =>
        {
            Dispatcher.UIThread.RunJobs(); // Drain culture posts left by earlier tests.
            var previous = Loc.Culture;
            int uiThread = Environment.CurrentManagedThreadId;
            var raisedOn = new List<int>();
            void Handler() => raisedOn.Add(Environment.CurrentManagedThreadId);
            Loc.CultureChanged += Handler;
            try
            {
                // Same thread: raised synchronously.
                Loc.Culture = CultureInfo.GetCultureInfo("fr");
                CollectionAssert.AreEqual(new[] { uiThread }, raisedOn);

                // Other thread: not raised there, and posted to the UI thread instead.
                raisedOn.Clear();
                // A dedicated thread: the headless test scheduler can run Task.Run work on the UI thread.
                int workerThread = 0;
                var worker = new Thread(() =>
                {
                    workerThread = Environment.CurrentManagedThreadId;
                    Loc.Culture = CultureInfo.GetCultureInfo("de");
                });
                worker.Start();
                worker.Join();
                Assert.AreNotEqual(uiThread, workerThread, "The test must change the culture off the UI thread.");
                Dispatcher.UIThread.RunJobs();
                CollectionAssert.AreEqual(new[] { uiThread }, raisedOn, "The event runs once, on the UI thread and not on the worker.");
            }
            finally
            {
                Loc.CultureChanged -= Handler;
                Loc.Culture = previous;
                Dispatcher.UIThread.RunJobs();
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public void Slug_DoesNotDependOnCulture()
    {
        var previous = Loc.Culture;
        try
        {
            Loc.Culture = CultureInfo.GetCultureInfo("tr");
            Assert.AreEqual("information", AutomationIds.Slug("INFORMATION"));
        }
        finally
        {
            Loc.Culture = previous;
        }
    }
}
