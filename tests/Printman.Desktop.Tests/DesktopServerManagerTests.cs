using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Core.Abstractions;
using Printman.Core.Models;
using Printman.Desktop.Services;
using Printman.Services;

namespace Printman.Desktop.Tests;

[TestClass]
public sealed class DesktopServerManagerTests
{
    [TestMethod]
    public async Task BuildServiceProvider_ResolvesTheSharedSettingsService()
    {
        var settingsService = new SettingsService(new Settings());

        await using var manager = new DesktopServerManager(settingsService);
        using var provider = manager.BuildServiceProvider();

        Assert.AreSame(
            settingsService,
            provider.GetRequiredService<SettingsService>(),
            "The provider built by the server manager must resolve the app's single SettingsService.");
    }

    [TestMethod]
    public async Task BuildServiceProvider_WrapsThePlatformPrintServiceWithThePolicy()
    {
        await using var manager = new DesktopServerManager(new SettingsService(new Settings()));
        using var provider = manager.BuildServiceProvider();

        Assert.IsInstanceOfType<MonochromePolicyPrintService>(
            provider.GetRequiredService<IPrintService>(),
            "Every print path must go through the policy decorator. Do not register the platform service directly.");
    }

    [TestMethod]
    public async Task ApiSettings_RequiresAuth_AndReportsTheLivePolicy()
    {
        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        var dir = Path.Combine(Path.GetTempPath(), $"printman-api-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        SettingsStore.OverrideConfigDirectory = dir;
        var settingsService = new SettingsService(new Settings
        {
            Sharing = new SharingSettings { Enabled = false },
            WebUi = new WebUiSettings { Enabled = true, Port = port, RequirePin = true, Pin = "246810" }
        });
        await using var manager = new DesktopServerManager(settingsService);
        try
        {
            await manager.StartAsync(settingsService.Current);
            Assert.AreEqual(DesktopServerState.Running, manager.State, manager.ErrorMessage);

            using var http = new HttpClient();
            var url = $"http://127.0.0.1:{port}/api/settings";

            var anonymous = await http.GetAsync(url);
            Assert.AreEqual(HttpStatusCode.Unauthorized, anonymous.StatusCode, "The policy endpoint needs the PIN.");

            using var authed = new HttpRequestMessage(HttpMethod.Get, url);
            authed.Headers.Add("X-Printer-Pin", "246810");
            var off = await http.SendAsync(authed);
            Assert.AreEqual(HttpStatusCode.OK, off.StatusCode);
            StringAssert.Contains(await off.Content.ReadAsStringAsync(), "\"forceMonochrome\":false");

            // The endpoint reads the policy live, with no server restart.
            settingsService.Update(s => s.Printing.ForceMonochrome = true);
            using var authed2 = new HttpRequestMessage(HttpMethod.Get, url);
            authed2.Headers.Add("X-Printer-Pin", "246810");
            var on = await http.SendAsync(authed2);
            StringAssert.Contains(await on.Content.ReadAsStringAsync(), "\"forceMonochrome\":true");
        }
        finally
        {
            await manager.StopAsync();
            SettingsStore.OverrideConfigDirectory = null;
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
