using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Core.Models;
using Printman.Desktop.Services;
using Printman.Desktop.Views;
using Printman.Services;

namespace Printman.Desktop.Tests;

/// <summary>
/// Renders the main window to PNG files for a visual check. It runs only when the
/// PRINTMAN_SHOTS_DIR environment variable names an output folder. Otherwise it reports Inconclusive.
/// </summary>
[TestClass]
public sealed class ScreenshotTests
{
    private static HeadlessUnitTestSession Session =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ScreenshotTests).Assembly);

    private static readonly string[] Names = ["HP LaserJet Pro M404", "Canon PIXMA G3020", "Brother QL-800 Labels", "Microsoft Print to PDF", "Epson EcoTank L3250"];

    private static ServerRuntimeInfo RunningInfo() => new()
    {
        WebUiEnabled = true,
        WebPort = 5050,
        RequireAuth = true,
        Pin = "482913",
        LocalUrl = "http://localhost:5050/",
        LanUrls = ["http://192.168.1.20:5050/"],
        LanIps = ["192.168.1.20"],
        SharingEnabled = true,
        IppPort = 8631,
        MdnsActive = true,
        SharedPrinters = Names.Select(n => new SharedPrinterEndpoint
        {
            SystemName = n,
            DisplayName = "Printman - " + n,
            ResourcePath = "printers/" + n.ToLowerInvariant().Replace(' ', '-'),
            IppUrls = [$"ipp://192.168.1.20:8631/printers/{n.ToLowerInvariant().Replace(' ', '-')}"]
        }).ToList()
    };

    [TestMethod]
    public async Task RenderMainWindow_LightAndDark_StoppedAndRunning()
    {
        var dir = TestApp.ScreenshotDirectory;
        if (string.IsNullOrEmpty(dir))
        {
            Assert.Inconclusive("Set PRINTMAN_SHOTS_DIR to render screenshots.");
            return;
        }
        Directory.CreateDirectory(dir);

        await Session.Dispatch(() =>
        {
            foreach (var (variantName, variant) in new[] { ("light", ThemeVariant.Light), ("dark", ThemeVariant.Dark) })
            {
                foreach (var running in new[] { false, true })
                {
                    var serverManager = new DesktopServerManager();
                    typeof(DesktopServerManager)
                        .GetProperty(nameof(DesktopServerManager.InstalledPrinters))!
                        .GetSetMethod(nonPublic: true)!
                        .Invoke(serverManager, [Names.Select((n, i) => new PrinterInfo { Name = n, IsDefault = i == 0 }).ToList()]);
                    var settings = new Settings
                    {
                        Sharing = new SharingSettings { Enabled = true, SelectedPrinters = Names.ToList() },
                        WebUi = new WebUiSettings { Enabled = true, Port = 5050, RequirePin = true, Pin = "482913" },
                        General = new GeneralSettings { StartMinimized = true }
                    };
                    var window = new MainWindow(serverManager, new WebUiPresenter(), new SettingsService(settings))
                    {
                        RequestedThemeVariant = variant
                    };
                    window.Show();
                    try
                    {
                        if (running)
                        {
                            window.PreviewConnectionInfo(RunningInfo());
                        }
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        Dispatcher.UIThread.RunJobs();
                        var name = $"main-{variantName}-{(running ? "running" : "stopped")}";
                        window.CaptureRenderedFrame()!.Save(Path.Combine(dir, name + ".png"));

                        foreach (var page in new[] { "Connect", "Activity", "Settings", "Home" })
                        {
                            window.FindControl<Avalonia.Controls.Button>(page + "Button")!.RaiseEvent(
                                new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                            Dispatcher.UIThread.RunJobs();
                            window.UpdateLayout();
                            window.CaptureRenderedFrame()!.Save(Path.Combine(dir, $"{name}-{page}.png"));
                        }

                        if (!running)
                        {
                            window.FindControl<Avalonia.Controls.Button>("ConnectButton")!.RaiseEvent(
                                new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                            window.FindControl<Avalonia.Controls.ToggleSwitch>("EnableWebUiCheckBox")!.IsChecked = false;
                            Dispatcher.UIThread.RunJobs();
                            window.UpdateLayout();
                            window.CaptureRenderedFrame()!.Save(Path.Combine(dir, $"main-{variantName}-browser-off.png"));
                        }
                        else
                        {
                            // Tall window gives the printer list more room.
                            window.Width = 1380;
                            window.Height = 1300;
                            Dispatcher.UIThread.RunJobs();
                            window.UpdateLayout();
                            window.CaptureRenderedFrame()!.Save(Path.Combine(dir, $"main-{variantName}-running-tall-1380x1300.png"));

                            var about = new AboutWindow { RequestedThemeVariant = variant };
                            about.Show(window);
                            Dispatcher.UIThread.RunJobs();
                            about.UpdateLayout();
                            about.CaptureRenderedFrame()!.Save(Path.Combine(dir, $"about-{variantName}.png"));
                            about.Close();

                            // Smallest allowed window.
                            window.Width = window.MinWidth;
                            window.Height = window.MinHeight;
                            Dispatcher.UIThread.RunJobs();
                            window.UpdateLayout();
                            window.CaptureRenderedFrame()!.Save(Path.Combine(dir, $"main-{variantName}-running-min-size.png"));
                            window.PreviewConnectionInfo(RunningInfo() with
                            {
                                Firewall = new FirewallReport(["[FIREWALL] test"], true, true),
                                Warnings = ["[FIREWALL] test"]
                            });
                            Dispatcher.UIThread.RunJobs();
                            window.UpdateLayout();
                            window.CaptureRenderedFrame()!.Save(Path.Combine(dir, $"firewall-{variantName}.png"));
                        }
                    }
                    finally
                    {
                        window.MarkQuitting();
                        window.Close();
                        serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    }
                }
            }
        }, CancellationToken.None);
    }
}
