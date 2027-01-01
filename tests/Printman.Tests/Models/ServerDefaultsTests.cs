using Printman.Core.Models;

namespace Printman.Tests.Models;

/// <summary>
/// The platform default web UI port. macOS must avoid 5000, where AirPlay Receiver listens.
/// </summary>
[TestClass]
public sealed class ServerDefaultsTests
{
    [TestMethod]
    public void WebPort_FollowsThePlatform()
    {
        // Literals on purpose: this guards the shared constant itself, so a wrong value fails here.
        int expected = OperatingSystem.IsMacOS() ? 5050 : 5000;

        Assert.AreEqual(expected, ServerDefaults.WebPort);
    }
}
