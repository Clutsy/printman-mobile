using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Core.Models;
using Printman.Desktop.Controls;
using Printman.Desktop.Services;
using Printman.Desktop.Tests;
using Printman.Desktop.Views;
using Printman.Services;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace Printman.Desktop.Tests;

public sealed class TestApp : Avalonia.Application
{
    public override void Initialize()
    {
        Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://printman-desktop/"))
        {
            Source = new Uri("avares://printman-desktop/Themes/Icons.axaml")
        });
        // Same theme dictionary that App.axaml merges (ThemeTests asserts App.axaml includes it).
        Resources.MergedDictionaries.Add(new Avalonia.Markup.Xaml.Styling.ResourceInclude(new Uri("avares://printman-desktop/"))
        {
            Source = new Uri("avares://printman-desktop/Themes/AppTheme.axaml")
        });
    }

    /// <summary>Set to a folder to render real frames (Skia) for <c>ScreenshotTests</c>. Unset, drawing stays off and tests run fast.</summary>
    internal static readonly string? ScreenshotDirectory = Environment.GetEnvironmentVariable("PRINTMAN_SHOTS_DIR");

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<TestApp>();
        if (!string.IsNullOrEmpty(ScreenshotDirectory))
        {
            return builder
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
        }
        return builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true });
    }
}

internal sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(responder(request));
}

[TestClass]
public sealed class MainWindowUiTests
{
    private static string? _tempConfigDir;
    private static readonly char[] DisallowedUiChars = ['\u2014', '\u2013', '\u2022', '\u00B7', '\u25CF', '\u2713'];

    private static HeadlessUnitTestSession Session =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(MainWindowUiTests).Assembly);

    [ClassInitialize]
    public static void ClassInit(TestContext _)
    {
        _tempConfigDir = Path.Combine(Path.GetTempPath(), $"printman-ui-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempConfigDir);
        SettingsStore.OverrideConfigDirectory = _tempConfigDir;
    }

    [ClassCleanup]
    public static void ClassCleanup()
    {
        SettingsStore.OverrideConfigDirectory = null;
        if (_tempConfigDir != null && Directory.Exists(_tempConfigDir))
        {
            try { Directory.Delete(_tempConfigDir, recursive: true); } catch { }
        }
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
            {
                return;
            }
            if (DateTime.UtcNow >= deadline)
            {
                Assert.Fail($"Condition was not met within {timeout.TotalSeconds:0.#}s.");
            }
            Thread.Sleep(15);
        }
    }

    private static void AssertNoDisallowedPunctuation(string? text, string source)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }
        int idx = text.IndexOfAny(DisallowedUiChars);
        Assert.AreEqual(-1, idx, $"Disallowed punctuation character U+{(idx >= 0 ? ((int)text[idx]).ToString("X4") : "")} found in {source}: \"{text}\"");
    }

    [TestMethod]
    public async Task StartRestartStop_InsideMainWindow_DoesNotFreezeAndUpdatesUi()
    {
        int port1 = GetFreeTcpPort();
        int port2 = GetFreeTcpPort();

        await Session.Dispatch(() =>
        {
            Assert.IsNotNull(SynchronizationContext.Current, "Expected Avalonia UI SynchronizationContext.");

            var openedUrls = new List<string>();
            var serverManager = new DesktopServerManager();
            var presenter = new WebUiPresenter(url =>
            {
                openedUrls.Add(url);
                return true;
            });
            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = true },
                WebUi = new WebUiSettings { Enabled = true, Port = port1, RequirePin = true, Pin = "246810" },
                General = new GeneralSettings { AutoStartServer = false }
            };

            var window = new MainWindow(serverManager, presenter, new SettingsService(settings));
            window.Show();

            try
            {
                Assert.AreEqual(AppMetadata.WindowTitle, window.Title);
                Assert.AreEqual(930, window.Width);
                Assert.AreEqual(780, window.Height);
                AssertNoDisallowedPunctuation(window.Title, "MainWindow.Title");

                bool hasQuitButton = window.GetLogicalDescendants()
                    .OfType<Button>()
                    .Any(b => string.Equals(b.Content?.ToString(), "Quit Printman", StringComparison.Ordinal));
                Assert.IsFalse(hasQuitButton, "Main window should not have a Quit Printman button.");

                var refreshTask = serverManager.RefreshEnvironmentAsync();
                WaitUntil(() => refreshTask.IsCompleted, TimeSpan.FromSeconds(10));
                refreshTask.GetAwaiter().GetResult();
                Dispatcher.UIThread.RunJobs();

                var primaryBtn = window.FindControl<Button>("PrimaryActionButton")!;
                var statusText = window.FindControl<TextBlock>("StatusBadgeText")!;
                var footerStatusText = window.FindControl<TextBlock>("FooterStatusText")!;
                var footerDomainBtn = window.FindControl<Button>("FooterDomainLinkButton")!;
                var webPanel = window.FindControl<Border>("WebConnectionPanel")!;
                var pinText = window.FindControl<TextBlock>("PinDisplayText")!;
                var openWebBtn = window.FindControl<Button>("OpenWebUiButton")!;
                var qrControl = window.FindControl<QrCodeControl>("LanQrCode")!;

                Assert.AreEqual("Stopped", statusText.Text);
                StringAssert.Contains(footerStatusText.Text, "Stopped");
                AssertNoDisallowedPunctuation(footerStatusText.Text, "FooterStatusText (Stopped)");
                StringAssert.Contains(window.FindControl<SelectableTextBlock>("SingleLanUrlText")!.Text, "Start sharing");
                Assert.IsFalse(window.FindControl<StackPanel>("PinDisplayBadge")!.IsVisible);

                // Footer domain link opens official website
                footerDomainBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                CollectionAssert.Contains(openedUrls, "https://printman.eslamx.com/");

                // Simulate clicking "Start Sharing" on the UI thread
                primaryBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

                WaitUntil(() => serverManager.State == DesktopServerState.Running && statusText.Text == "Running", TimeSpan.FromSeconds(10));

                Assert.AreEqual("Running", statusText.Text);
                StringAssert.StartsWith(footerStatusText.Text, "Running:");
                AssertNoDisallowedPunctuation(footerStatusText.Text, "FooterStatusText (Running)");
                Assert.AreEqual("Stop Sharing", primaryBtn.Content?.ToString());
                Assert.IsTrue(primaryBtn.IsEnabled);
                window.FindControl<Button>("ConnectButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.IsTrue(webPanel.IsVisible);
                Assert.IsTrue(window.FindControl<StackPanel>("PinDisplayBadge")!.IsVisible);
                Assert.AreEqual("246810", pinText.Text, "The PIN block holds only the digits.");
                Assert.AreEqual("PIN", window.FindControl<TextBlock>("PinLabelText")!.Text);
                Assert.IsTrue(openWebBtn.IsEnabled);
                Assert.IsFalse(string.IsNullOrEmpty(qrControl.Value));

                // Ensure no disallowed punctuation exists in any visible TextBlock/Button in MainWindow
                foreach (var tb in window.GetLogicalDescendants().OfType<TextBlock>())
                {
                    AssertNoDisallowedPunctuation(tb.Text, $"MainWindow.TextBlock({tb.Name})");
                }

                // Open Web UI launches directly in system browser
                openWebBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                CollectionAssert.Contains(openedUrls, serverManager.RuntimeInfo?.LocalUrl);

                // Verify QR control measures and arranges cleanly with the generated matrix
                qrControl.Measure(new Size(200, 200));
                qrControl.Arrange(new Rect(0, 0, 200, 200));
                Assert.AreEqual(200, qrControl.Bounds.Width);
                Assert.AreEqual(200, qrControl.Bounds.Height);

                // Confirm live Web UI endpoint responds
                using var http = new HttpClient();
                var authStatusTask = http.GetStringAsync($"http://127.0.0.1:{port1}/api/auth/status?pin=246810");
                WaitUntil(() => authStatusTask.IsCompleted, TimeSpan.FromSeconds(5));
                StringAssert.Contains(authStatusTask.GetAwaiter().GetResult(), "\"authenticated\":true");

                // Change the port in the settings beside the dashboard, then apply the restart.
                var portBox = window.FindControl<TextBox>("WebPortTextBox")!;
                var restartBar = window.FindControl<Border>("RestartBar")!;
                var applyRestartBtn = window.FindControl<Button>("ApplyRestartButton")!;

                portBox.Text = port2.ToString();
                Dispatcher.UIThread.RunJobs();
                portBox.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(InputElement.LostFocusEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.IsTrue(restartBar.IsVisible);

                applyRestartBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                WaitUntil(
                    () => serverManager.State == DesktopServerState.Running &&
                          serverManager.RuntimeInfo?.WebPort == port2 &&
                          statusText.Text == "Running",
                    TimeSpan.FromSeconds(10));

                var authStatus2Task = http.GetStringAsync($"http://127.0.0.1:{port2}/api/auth/status?pin=246810");
                WaitUntil(() => authStatus2Task.IsCompleted, TimeSpan.FromSeconds(5));
                StringAssert.Contains(authStatus2Task.GetAwaiter().GetResult(), "\"authenticated\":true");

                // Return from the connection page before using the Home action.
                window.FindControl<Button>("HomeButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.IsTrue(primaryBtn.IsEffectivelyVisible);
                primaryBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                WaitUntil(() => serverManager.State == DesktopServerState.Stopped && statusText.Text == "Stopped", TimeSpan.FromSeconds(10));

                Assert.AreEqual("Stopped", statusText.Text);
                StringAssert.Contains(footerStatusText.Text, "Stopped");
                Assert.AreEqual("Start Sharing", primaryBtn.Content?.ToString());
                Assert.IsTrue(primaryBtn.IsEnabled);
                StringAssert.Contains(window.FindControl<SelectableTextBlock>("SingleLanUrlText")!.Text, "Start sharing");
                Assert.IsFalse(window.FindControl<StackPanel>("PinDisplayBadge")!.IsVisible);
                Assert.IsFalse(openWebBtn.IsEnabled);

                // Closing window hides to tray instead of closing permanently
                window.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(window.IsVisible);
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
    public async Task StartSharing_WhenPortIsInUse_ShowsErrorAndRecoversOnRetry()
    {
        using var occupied = new TcpListener(IPAddress.Any, 0);
        occupied.Start();
        int busyPort = ((IPEndPoint)occupied.LocalEndpoint).Port;
        int freePort = GetFreeTcpPort();

        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var presenter = new WebUiPresenter();
            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = false },
                WebUi = new WebUiSettings { Enabled = true, Port = busyPort, RequirePin = false },
                General = new GeneralSettings { AutoStartServer = false }
            };

            var settingsService = new SettingsService(settings);
            var window = new MainWindow(serverManager, presenter, settingsService);
            window.Show();

            try
            {
                var primaryBtn = window.FindControl<Button>("PrimaryActionButton")!;
                var statusText = window.FindControl<TextBlock>("StatusBadgeText")!;
                var alertBanner = window.FindControl<Border>("AlertBanner")!;
                var alertRetryBtn = window.FindControl<Button>("AlertRetryButton")!;

                primaryBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

                WaitUntil(() => serverManager.State == DesktopServerState.Error && statusText.Text == "Error", TimeSpan.FromSeconds(4));

                Assert.AreEqual("Error", statusText.Text);
                Assert.IsTrue(primaryBtn.IsEnabled);
                Assert.IsTrue(alertBanner.IsVisible);
                Assert.IsTrue(alertRetryBtn.IsVisible);

                // Change to a free port and click Retry in the alert banner.
                settingsService.Update(s => s.WebUi.Port = freePort);
                Dispatcher.UIThread.RunJobs();
                alertRetryBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

                WaitUntil(() => serverManager.State == DesktopServerState.Running && statusText.Text == "Running", TimeSpan.FromSeconds(5));
                Assert.AreEqual("Running", statusText.Text, $"State={serverManager.State}, Err={serverManager.ErrorMessage}");
                Assert.IsFalse(alertBanner.IsVisible);
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
                var disposeTask = serverManager.DisposeAsync().AsTask();
                WaitUntil(() => disposeTask.IsCompleted, TimeSpan.FromSeconds(5));
                disposeTask.GetAwaiter().GetResult();
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task StartSharing_WithTooShortPin_IsBlockedAndShowsNotice()
    {
        int port = GetFreeTcpPort();

        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var presenter = new WebUiPresenter();
            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = false },
                WebUi = new WebUiSettings { Enabled = true, Port = port, RequirePin = true, Pin = "12" },
                General = new GeneralSettings { AutoStartServer = false }
            };

            var window = new MainWindow(serverManager, presenter, new SettingsService(settings));
            window.Show();

            try
            {
                var primaryBtn = window.FindControl<Button>("PrimaryActionButton")!;
                var statusText = window.FindControl<TextBlock>("StatusBadgeText")!;
                var alertBanner = window.FindControl<Border>("AlertBanner")!;
                var alertTitle = window.FindControl<TextBlock>("AlertTitleText")!;

                primaryBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();

                Assert.IsTrue(window.FindControl<Border>("WebConnectionPanel")!.IsEffectivelyVisible);
                Assert.AreEqual("Stopped", statusText.Text, "Server must not start with an invalid PIN.");
                Assert.IsTrue(alertBanner.IsVisible);
                Assert.AreEqual("Notice", alertTitle.Text);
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
    public async Task PrinterList_ShowsIppAddressesWhileSharing_AndSwitchesHost()
    {
        if (OperatingSystem.IsWindows())
        {
            var exePath = Path.ChangeExtension(typeof(Printman.Desktop.Program).Assembly.Location, ".exe");
            Assert.IsTrue(File.Exists(exePath), $"Expected desktop executable at {exePath}");
            var exeText = Encoding.ASCII.GetString(File.ReadAllBytes(exePath));
            StringAssert.Contains(
                exeText,
                "8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a",
                "printman-desktop.exe must embed app.manifest with Windows 10/11 supportedOS GUID.");
        }

        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var names = new[] { "Brother HL-L2320D", "HP LaserJet Pro", "Canon PIXMA", "Microsoft Print to PDF" };
            typeof(DesktopServerManager)
                .GetProperty(nameof(DesktopServerManager.InstalledPrinters))!
                .GetSetMethod(nonPublic: true)!
                .Invoke(serverManager, [names.Select(n => new PrinterInfo { Name = n }).ToList()]);
            var presenter = new WebUiPresenter();
            var settings = new Settings
            {
                Sharing = new SharingSettings { Enabled = true, SelectedPrinters = names.ToList() },
                WebUi = new WebUiSettings { Enabled = true, Port = 5000, RequirePin = false },
                General = new GeneralSettings { AutoStartServer = false }
            };

            var window = new MainWindow(serverManager, presenter, new SettingsService(settings));
            window.Show();

            try
            {
                var runtimeInfo = new ServerRuntimeInfo
                {
                    WebUiEnabled = true,
                    WebPort = 5000,
                    RequireAuth = false,
                    LocalUrl = "http://localhost:5000/",
                    LanUrls = ["http://192.168.1.25:5000/"],
                    LanIps = ["192.168.1.25"],
                    SharingEnabled = true,
                    IppPort = 631,
                    MdnsActive = true,
                    MdnsHostName = "desk-pc.local",
                    SharedPrinters =
                    [
                        new SharedPrinterEndpoint
                        {
                            SystemName = "Brother HL-L2320D",
                            DisplayName = "Printman - Brother HL-L2320D",
                            ResourcePath = "ipp/print/brother-hl-l2320d",
                            IppUrls =
                            [
                                "ipp://desk-pc.local:631/ipp/print/brother-hl-l2320d",
                                "ipp://192.168.1.25:631/ipp/print/brother-hl-l2320d"
                            ]
                        },
                        new SharedPrinterEndpoint
                        {
                            SystemName = "HP LaserJet Pro",
                            DisplayName = "Printman - HP LaserJet Pro",
                            ResourcePath = "ipp/print/hp-laserjet-pro",
                            IppUrls =
                            [
                                "ipp://desk-pc.local:631/ipp/print/hp-laserjet-pro",
                                "ipp://192.168.1.25:631/ipp/print/hp-laserjet-pro"
                            ]
                        },
                        new SharedPrinterEndpoint
                        {
                            SystemName = "Canon PIXMA",
                            DisplayName = "Printman - Canon PIXMA",
                            ResourcePath = "ipp/print/canon-pixma",
                            IppUrls =
                            [
                                "ipp://desk-pc.local:631/ipp/print/canon-pixma",
                                "ipp://192.168.1.25:631/ipp/print/canon-pixma"
                            ]
                        },
                        new SharedPrinterEndpoint
                        {
                            SystemName = "Microsoft Print to PDF",
                            DisplayName = "Printman - Microsoft Print to PDF",
                            ResourcePath = "ipp/print/microsoft-print-to-pdf",
                            IppUrls =
                            [
                                "ipp://desk-pc.local:631/ipp/print/microsoft-print-to-pdf",
                                "ipp://192.168.1.25:631/ipp/print/microsoft-print-to-pdf"
                            ]
                        }
                    ]
                };

                window.PreviewConnectionInfo(runtimeInfo);
                Dispatcher.UIThread.RunJobs();

                var linksPanel = window.FindControl<StackPanel>("PrintersListPanel")!;
                var hostPanel = window.FindControl<StackPanel>("IppHostSelectorPanel")!;
                var hostSelector = window.FindControl<ComboBox>("IppHostSelector")!;
                var singleLanUrlBorder = window.FindControl<Border>("SingleLanUrlBorder")!;
                var lanUrlSelector = window.FindControl<ComboBox>("LanUrlSelector")!;

                // One list: four rows, each ticked printer shows its IPP address and a status tag.
                Assert.AreEqual(4, linksPanel.GetLogicalDescendants().OfType<CheckBox>().Count());
                Assert.AreEqual("4 of 4 printers shared", window.FindControl<TextBlock>("PrinterSummaryText")!.Text);
                var tags = linksPanel.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Text == "Shared").ToList();
                Assert.AreEqual(4, tags.Count);
                Assert.IsTrue(hostPanel.IsVisible);
                Assert.IsTrue(singleLanUrlBorder.IsVisible);
                Assert.IsFalse(lanUrlSelector.IsVisible);

                var initialUrls = linksPanel.GetLogicalDescendants().OfType<SelectableTextBlock>().Where(b => b.IsVisible).Select(b => b.Text).ToList();
                Assert.AreEqual(4, initialUrls.Count);
                foreach (var u in initialUrls)
                {
                    StringAssert.Contains(u, "desk-pc.local:631");
                }

                hostSelector.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();

                var switchedUrls = linksPanel.GetLogicalDescendants().OfType<SelectableTextBlock>().Where(b => b.IsVisible).Select(b => b.Text).ToList();
                Assert.AreEqual(4, switchedUrls.Count);
                foreach (var u in switchedUrls)
                {
                    StringAssert.Contains(u, "192.168.1.25:631");
                    Assert.IsFalse(u!.Contains("desk-pc.local:631", StringComparison.Ordinal));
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
    public void DynamicVersion_IsResolvedFromRepoAndNotStaticDefault()
    {
        Assert.AreNotEqual("1.0.0", AppMetadata.Version, "App version must be resolved dynamically rather than staying at 1.0.0.");
        Assert.IsTrue(UpdateChecker.TryParseSemVer(AppMetadata.Version, out var parsed), $"Expected valid SemVer, got '{AppMetadata.Version}'.");
        Assert.IsTrue(parsed.Major >= 2, $"Expected resolved version >= 2.0.0, got '{AppMetadata.Version}'.");
        AssertNoDisallowedPunctuation(AppMetadata.WindowTitle, "AppMetadata.WindowTitle");
        AssertNoDisallowedPunctuation(AppMetadata.Tagline, "AppMetadata.Tagline");
    }

    [TestMethod]
    public async Task UpdateChecker_EvaluatesLatestReleaseAndErrorsProperly()
    {
        const string releaseJson = """
            {
              "tag_name": "v2.10.0",
              "html_url": "https://github.com/EslaMx7/printman/releases/tag/v2.10.0",
              "assets": [
                { "name": "printman-desktop-v2.10.0-win-x64.exe", "browser_download_url": "https://github.com/EslaMx7/printman/releases/download/v2.10.0/printman-desktop-v2.10.0-win-x64.exe" },
                { "name": "printman-desktop-v2.10.0-win-arm64.exe", "browser_download_url": "https://github.com/EslaMx7/printman/releases/download/v2.10.0/printman-desktop-v2.10.0-win-arm64.exe" },
                { "name": "printman-v2.10.0-osx-arm64.dmg", "browser_download_url": "https://github.com/EslaMx7/printman/releases/download/v2.10.0/printman-v2.10.0-osx-arm64.dmg" },
                { "name": "printman-v2.10.0-osx-x64.dmg", "browser_download_url": "https://github.com/EslaMx7/printman/releases/download/v2.10.0/printman-v2.10.0-osx-x64.dmg" },
                { "name": "printman-desktop-v2.10.0-linux-x64", "browser_download_url": "https://github.com/EslaMx7/printman/releases/download/v2.10.0/printman-desktop-v2.10.0-linux-x64" },
                { "name": "printman-desktop-v2.10.0-linux-arm64", "browser_download_url": "https://github.com/EslaMx7/printman/releases/download/v2.10.0/printman-desktop-v2.10.0-linux-arm64" }
              ]
            }
            """;

        using var updateChecker = new UpdateChecker(
            new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
            }),
            () => "2.2.0");

        var updateResult = await updateChecker.CheckForUpdatesAsync();
        Assert.AreEqual(UpdateCheckStatus.UpdateAvailable, updateResult.Status);
        Assert.AreEqual("2.10.0", updateResult.LatestVersion);
        Assert.IsNotNull(updateResult.DownloadUrl);
        StringAssert.Contains(updateResult.Message, "v2.10.0");
        AssertNoDisallowedPunctuation(updateResult.Message, "UpdateChecker.Message");

        using var upToDateChecker = new UpdateChecker(
            new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"tag_name":"v2.10.0","html_url":"https://github.com/EslaMx7/printman/releases/tag/v2.10.0"}""", Encoding.UTF8, "application/json")
            }),
            () => "2.10.0");

        var upToDateResult = await upToDateChecker.CheckForUpdatesAsync();
        Assert.AreEqual(UpdateCheckStatus.UpToDate, upToDateResult.Status);
        StringAssert.Contains(upToDateResult.Message, "up to date");

        using var errorChecker = new UpdateChecker(
            new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)),
            () => "2.1.1");

        var errorResult = await errorChecker.CheckForUpdatesAsync();
        Assert.AreEqual(UpdateCheckStatus.Error, errorResult.Status);
        StringAssert.Contains(errorResult.Message, "rate limit");
    }

    [TestMethod]
    public async Task AboutWindow_DisplaysCreditsLinksSupportEmailAndChecksUpdates()
    {
        await Session.Dispatch(() =>
        {
            var opened = new List<string>();
            var presenter = new WebUiPresenter(url =>
            {
                opened.Add(url);
                return true;
            });

            using var updateChecker = new UpdateChecker(
                new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"tag_name":"v9.9.0","html_url":"https://github.com/EslaMx7/printman/releases/tag/v9.9.0"}""",
                        Encoding.UTF8,
                        "application/json")
                }),
                () => "2.1.1");

            var serverManager = new DesktopServerManager();
            var mainWindow = new MainWindow(serverManager, presenter, new SettingsService(new Settings()), updateChecker);
            var about = new AboutWindow(presenter, updateChecker);
            mainWindow.Show();
            about.Show(mainWindow);

            try
            {
                var allText = about.GetLogicalDescendants()
                    .OfType<TextBlock>()
                    .Select(t => t.Text ?? "")
                    .Concat(about.GetLogicalDescendants().OfType<Button>().Select(b => b.Content?.ToString() ?? ""))
                    .ToList();

                foreach (var text in allText)
                {
                    AssertNoDisallowedPunctuation(text, "AboutWindow");
                }

                Assert.IsTrue(allText.Any(t => t.Contains("Eslam Hamouda", StringComparison.Ordinal)));
                Assert.IsTrue(allText.Any(t => t.Contains("printman.eslamx.com", StringComparison.Ordinal)));
                Assert.IsTrue(allText.Any(t => t.Contains("github.com/EslaMx7/printman", StringComparison.Ordinal)));
                Assert.IsTrue(allText.Any(t => t.Contains("support@eslamx.com", StringComparison.Ordinal)));
                Assert.AreEqual($"v{AppMetadata.Version}", about.FindControl<TextBlock>("VersionText")!.Text);

                var checkUpdatesBtn = about.FindControl<Button>("CheckUpdatesButton")!;
                var openUpdateBtn = about.FindControl<Button>("OpenUpdateButton")!;
                var updateStatusText = about.FindControl<TextBlock>("UpdateStatusText")!;
                var footerUpdateBtn = mainWindow.FindControl<Button>("FooterUpdateButton")!;

                checkUpdatesBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                WaitUntil(() => openUpdateBtn.IsVisible && footerUpdateBtn.IsVisible, TimeSpan.FromSeconds(5));

                StringAssert.Contains(updateStatusText.Text, "v9.9.0");
                StringAssert.Contains(footerUpdateBtn.Content?.ToString(), "v9.9.0");

                openUpdateBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                about.FindControl<Button>("WebsiteLinkButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                about.FindControl<Button>("GitHubLinkButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                about.FindControl<Button>("AuthorLinkButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                about.FindControl<Button>("SponsorLinkButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                about.FindControl<Button>("SupportEmailButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "https://github.com/EslaMx7/printman/releases/tag/v9.9.0",
                        "https://printman.eslamx.com/",
                        "https://github.com/EslaMx7/printman",
                        "https://eslamx.com/",
                        "https://buymeacoffee.com/eslamx7",
                        "mailto:support@eslamx.com"
                    },
                    opened);
            }
            finally
            {
                about.Close();
                mainWindow.MarkQuitting();
                mainWindow.Close();
                serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task ActivityFeed_AppendsSelectableLines_AndClearRestoresEmptyState()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var window = new MainWindow(serverManager, new WebUiPresenter(), new SettingsService(new Settings()));
            window.Show();

            try
            {
                var logPanel = window.FindControl<StackPanel>("ActivityLogPanel")!;
                var emptyText = window.FindControl<TextBlock>("ActivityEmptyText")!;
                var copyButton = window.FindControl<Button>("ActivityCopyButton")!;
                var clearButton = window.FindControl<Button>("ActivityClearButton")!;
                var append = typeof(MainWindow).GetMethod("AppendActivityEvent", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                Assert.IsNotNull(append, "AppendActivityEvent must exist on MainWindow.");

                Assert.IsTrue(emptyText.IsVisible, "The empty placeholder shows before any event.");
                Assert.IsFalse(copyButton.IsEnabled, "Copy is disabled with an empty log.");
                Assert.IsFalse(clearButton.IsEnabled, "Clear is disabled with an empty log.");

                for (int i = 0; i < 3; i++)
                {
                    append.Invoke(window, [new PrintEvent { Type = "completed", Message = $"Job {i} finished" }]);
                }
                Dispatcher.UIThread.RunJobs();

                Assert.AreEqual(3, logPanel.Children.Count);
                Assert.IsFalse(emptyText.IsVisible, "The empty placeholder hides once an event arrives.");
                Assert.IsTrue(copyButton.IsEnabled);
                Assert.IsTrue(clearButton.IsEnabled);

                var lines = logPanel.Children.OfType<SelectableTextBlock>().ToList();
                Assert.AreEqual(3, lines.Count, "Every activity line is selectable text.");
                foreach (var line in lines)
                {
                    Assert.AreEqual(11, line.FontSize);
                    Assert.AreEqual(TextWrapping.Wrap, line.TextWrapping);
                }
                StringAssert.Contains(lines[0].Text!, "Job 0 finished");

                // The feed keeps at most 40 lines.
                for (int i = 3; i < 60; i++)
                {
                    append.Invoke(window, [new PrintEvent { Type = "completed", Message = $"Job {i} finished" }]);
                }
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual(40, logPanel.Children.Count, "The activity feed is capped at 40 lines.");
                window.Height = window.MinHeight;
                window.FindControl<Button>("ActivityButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var feed = window.FindControl<ScrollViewer>("ActivityScrollViewer")!;
                Assert.IsTrue(feed.Extent.Height > feed.Viewport.Height);
                Assert.AreEqual(feed.Extent.Height - feed.Viewport.Height, feed.Offset.Y, 1);
                Assert.IsTrue(clearButton.IsEffectivelyVisible);

                clearButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();

                Assert.AreEqual(0, logPanel.Children.Count, "Clear removes every activity line.");
                Assert.IsTrue(emptyText.IsVisible, "Clear restores the empty placeholder.");
                Assert.IsFalse(copyButton.IsEnabled, "Copy is disabled again after Clear.");
                Assert.IsFalse(clearButton.IsEnabled, "Clear is disabled again after Clear.");

                // A new event after Clear brings the feed back.
                append.Invoke(window, [new PrintEvent { Type = "queued", Message = "Spooling" }]);
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual(1, logPanel.Children.Count);
                Assert.IsFalse(emptyText.IsVisible);
                Assert.IsTrue(clearButton.IsEnabled);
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
    public async Task TrayMenu_UsesOpenPrintman_HidesPinValue_AndIncludesAbout()
    {
        await Session.Dispatch(() =>
        {
            var app = new App();
            var menu = new NativeMenu();
            var info = new ServerRuntimeInfo
            {
                WebUiEnabled = true,
                WebPort = 5000,
                RequireAuth = true,
                Pin = "987654",
                LocalUrl = "http://localhost:5000/?pin=987654",
                LanUrls = ["http://192.168.1.25:5000/?pin=987654"],
                SharingEnabled = true,
                IppPort = 631
            };

            app.PopulateTrayMenu(menu, DesktopServerState.Running, info, []);

            var headers = menu.Items
                .OfType<NativeMenuItem>()
                .Select(i => i.Header ?? "")
                .ToList();

            foreach (var h in headers)
            {
                AssertNoDisallowedPunctuation(h, "TrayMenu");
            }

            CollectionAssert.Contains(headers, "Open Printman");
            CollectionAssert.DoesNotContain(headers, "Settings...");
            CollectionAssert.DoesNotContain(headers, "Open Setup & Status");
            CollectionAssert.Contains(headers, "Copy PIN");
            CollectionAssert.Contains(headers, "Check for Updates");
            CollectionAssert.Contains(headers, "About Printman");
            CollectionAssert.Contains(headers, "Quit Printman");
            Assert.IsFalse(headers.Any(h => h.Contains("987654", StringComparison.Ordinal)), "Tray menu must never display the PIN value.");
        }, CancellationToken.None);
    }

    [TestMethod]
    public void QrCodeGenerator_EncodesUrlsCleanly()
    {
        var matrix = QrCodeGenerator.Encode("http://192.168.1.42:5050/?pin=246810");
        Assert.IsNotNull(matrix);
        Assert.AreEqual(matrix.GetLength(0), matrix.GetLength(1));
        Assert.IsTrue(matrix.GetLength(0) >= 21);

        Assert.IsNull(QrCodeGenerator.Encode(""));
        Assert.IsNull(QrCodeGenerator.Encode(new string('a', 400)));
    }
}
