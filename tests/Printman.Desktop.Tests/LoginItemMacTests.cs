using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Desktop.Services;

namespace Printman.Desktop.Tests;

/// <summary>
/// The macOS login item against an injected home root and launchctl reader, so the tests run on any OS.
/// </summary>
[TestClass]
public sealed class LoginItemMacTests
{
    private const string Bundle = "/Applications/Printman.app";
    private const string Executable = "/Applications/Printman.app/Contents/MacOS/printman-desktop";

    private string _home = "";

    [TestInitialize]
    public void CreateHome()
    {
        _home = Path.Combine(Path.GetTempPath(), "printman-login-mac-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_home);
    }

    [TestCleanup]
    public void DeleteHome()
    {
        try
        {
            Directory.Delete(_home, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of the temp folder.
        }
    }

    private readonly List<string> _enabledLabels = [];

    private MacLoginItemService NewService(string? executable = null, string? disabledOutput = null) =>
        new(_home, executable ?? Executable, () => disabledOutput, _enabledLabels.Add);

    private static string LaunchctlDisabled(string label) => $"disabled services = {{\n\t\"{label}\" => disabled\n}}";

    [TestMethod]
    public void CurrentTarget_IsTheBundle_NotTheInnerBinary()
    {
        Assert.AreEqual(Bundle, NewService().CurrentTarget);
        Assert.AreEqual(Bundle, LoginItemPaths.MacBundleFor(Executable));
        Assert.AreEqual("/Users/me/Printman.app", LoginItemPaths.MacBundleFor("/Users/me/Printman.app/Contents/MacOS/printman-desktop"));
        Assert.AreEqual("/tmp/printman-desktop", LoginItemPaths.MacBundleFor("/tmp/printman-desktop"));
    }

    [TestMethod]
    public void Plist_IsWrittenUnderTheHomeLaunchAgentsFolder()
    {
        var service = NewService();

        service.Enable(Bundle);

        var expected = Path.Combine(_home, "Library", "LaunchAgents", "com.eslamx7.printman.desktop.plist");
        Assert.AreEqual(expected, service.PlistPath);
        Assert.IsTrue(File.Exists(expected));
    }

    [TestMethod]
    public void Plist_LaunchesTheBundleThroughLaunchServices_WithRunAtLoad()
    {
        var service = NewService();
        service.Enable(Bundle);

        var text = File.ReadAllText(service.PlistPath);

        StringAssert.Contains(text, "<key>Label</key>");
        StringAssert.Contains(text, "<string>com.eslamx7.printman.desktop</string>");
        StringAssert.Contains(text, "<key>ProgramArguments</key>");
        StringAssert.Contains(text, "<string>/usr/bin/open</string>");
        StringAssert.Contains(text, "<string>-a</string>");
        StringAssert.Contains(text, $"<string>{Bundle}</string>");
        StringAssert.Contains(text, "<key>RunAtLoad</key>");
        StringAssert.Contains(text, "<true/>");
        Assert.IsFalse(text.Contains("--minimized", StringComparison.Ordinal), "The entry never carries the flag.");
    }

    [TestMethod]
    public void Plist_EscapesXmlInTheBundlePath()
    {
        var text = MacLaunchAgent.Build("/Users/me/Print & Fax/Printman.app");
        StringAssert.Contains(text, "<string>/Users/me/Print &amp; Fax/Printman.app</string>");
        Assert.AreEqual("/Users/me/Print & Fax/Printman.app", MacLaunchAgent.ParseTarget(text));
    }

    [TestMethod]
    public void GetState_ReadsTheEnabledBundleBack()
    {
        var service = NewService();
        Assert.AreEqual(LoginItemState.Missing, service.GetState().State);

        service.Enable(Bundle);

        var status = service.GetState();
        Assert.AreEqual(LoginItemState.Enabled, status.State);
        Assert.AreEqual(Bundle, status.Target);
    }

    [TestMethod]
    public void GetState_WhenLaunchctlListsTheLabelAsDisabled_IsDisabled()
    {
        var service = NewService(disabledOutput: LaunchctlDisabled(MacLaunchAgent.Label));
        service.Enable(Bundle);

        var status = service.GetState();

        Assert.AreEqual(LoginItemState.Disabled, status.State);
        Assert.AreEqual(Bundle, status.Target, "A disabled entry still reports its bundle.");
    }

    [TestMethod]
    public void GetState_IgnoresADisabledFlagForAnotherLabel()
    {
        var service = NewService(disabledOutput: LaunchctlDisabled("com.example.other"));
        service.Enable(Bundle);

        Assert.AreEqual(LoginItemState.Enabled, service.GetState().State);
    }

    [TestMethod]
    public void GetState_WhenLaunchctlIsUnreadable_TreatsTheEntryAsEnabled()
    {
        var service = NewService(disabledOutput: null);
        service.Enable(Bundle);

        Assert.AreEqual(LoginItemState.Enabled, service.GetState().State);
    }

    [TestMethod]
    public void GetState_WhenTheLaunchctlReaderThrows_TreatsTheEntryAsEnabled()
    {
        var service = new MacLoginItemService(_home, Executable, () => throw new InvalidOperationException("boom"), _ => { });
        service.Enable(Bundle);

        Assert.AreEqual(LoginItemState.Enabled, service.GetState().State);
    }

    [TestMethod]
    public void IsDisabled_ParsesLaunchctlOutput()
    {
        Assert.IsTrue(MacLaunchctl.IsDisabled(LaunchctlDisabled("com.eslamx7.printman.desktop"), "com.eslamx7.printman.desktop"));
        Assert.IsTrue(MacLaunchctl.IsDisabled("\t\"a.b\" => true", "a.b"));
        Assert.IsFalse(MacLaunchctl.IsDisabled("\t\"a.b\" => enabled", "a.b"));
        Assert.IsFalse(MacLaunchctl.IsDisabled(null, "a.b"));
        Assert.IsFalse(MacLaunchctl.IsDisabled("", "a.b"));
        Assert.IsFalse(MacLaunchctl.IsDisabled("\t\"a.bc\" => disabled", "a.b"), "A prefix is not a match.");
    }

    [TestMethod]
    public void GetState_WithAnUnreadablePlist_IsMissing()
    {
        var service = NewService();
        Directory.CreateDirectory(Path.GetDirectoryName(service.PlistPath)!);
        File.WriteAllText(service.PlistPath, "this is not a property list");

        Assert.AreEqual(LoginItemState.Missing, service.GetState().State);
    }

    [TestMethod]
    public void Disable_RemovesThePlist()
    {
        var service = NewService();
        service.Enable(Bundle);

        service.Disable();

        Assert.IsFalse(File.Exists(service.PlistPath));
        Assert.AreEqual(LoginItemState.Missing, service.GetState().State);

        service.Disable(); // A second call is a no-op.
    }

    [TestMethod]
    public void Enable_WhenTheFolderCannotBeWritten_ThrowsALoginItemException()
    {
        // A file where the LaunchAgents folder belongs makes CreateDirectory fail.
        var library = Path.Combine(_home, "Library");
        Directory.CreateDirectory(library);
        File.WriteAllText(Path.Combine(library, "LaunchAgents"), "blocked");

        Assert.ThrowsExactly<LoginItemException>(() => NewService().Enable(Bundle));
    }

    [TestMethod]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Disable_WhenTheFileCannotBeDeleted_ThrowsALoginItemException()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The folder permission trick needs a Unix file system.");
            return;
        }

        var service = NewService();
        service.Enable(Bundle);

        var readOnlyFolder = Path.GetDirectoryName(service.PlistPath)!;
        File.SetUnixFileMode(readOnlyFolder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.ThrowsExactly<LoginItemException>(() => service.Disable());
        }
        finally
        {
            File.SetUnixFileMode(readOnlyFolder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [TestMethod]
    [DataRow("/Volumes/Printman/Printman.app", false, DisplayName = "Mounted disk image")]
    [DataRow("/private/var/folders/x/AppTranslocation/ABC-123/d/Printman.app", false, DisplayName = "App Translocation")]
    [DataRow("/Applications/Printman.app", true, DisplayName = "Applications folder")]
    [DataRow("/Users/me/Downloads/Printman.app", true, DisplayName = "User folder")]
    [DataRow("/volumes/Printman/Printman.app", false, DisplayName = "Lowercase volume path")]
    public void IsSupportedLocation_RejectsVolatileBundlePaths(string path, bool supported)
    {
        Assert.AreEqual(supported, NewService().IsSupportedLocation(path));
        Assert.AreEqual(supported, LoginItemPaths.IsStableMacLocation(path));
    }

    [TestMethod]
    public void IsSupportedLocation_RejectsAnEmptyPath()
    {
        Assert.IsFalse(LoginItemPaths.IsStableMacLocation(""));
        Assert.IsFalse(LoginItemPaths.IsStableMacLocation("   "));
    }

    [TestMethod]
    public void ParseTarget_WithNoProgramArguments_IsNull()
    {
        Assert.IsNull(MacLaunchAgent.ParseTarget("<plist><dict><key>Label</key><string>x</string></dict></plist>"));
        Assert.IsNull(MacLaunchAgent.ParseTarget(""));
    }

    [TestMethod]
    public void Enable_ClearsTheLaunchdDisabledOverride()
    {
        NewService().Enable(Bundle);

        CollectionAssert.AreEqual(new[] { "com.eslamx7.printman.desktop" }, _enabledLabels);
    }

    [TestMethod]
    public void Enable_WhenLaunchctlEnableThrows_StillWritesThePlist()
    {
        var service = new MacLoginItemService(_home, Executable, () => null, _ => throw new InvalidOperationException("boom"));
        service.Enable(Bundle);

        Assert.IsTrue(File.Exists(service.PlistPath));
        Assert.AreEqual(LoginItemState.Enabled, service.GetState().State);
    }

    [TestMethod]
    public void Disable_DoesNotCallLaunchctlEnable()
    {
        var service = NewService();
        service.Enable(Bundle);
        _enabledLabels.Clear();
        service.Disable();

        Assert.AreEqual(0, _enabledLabels.Count);
    }
}
