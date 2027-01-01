using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Desktop.Services;

namespace Printman.Desktop.Tests;

/// <summary>
/// The Linux login item against an injected config root, so the tests run on any OS.
/// </summary>
[TestClass]
public sealed class LoginItemLinuxTests
{
    private const string Executable = "/home/me/Printman/printman-desktop";
    private const string SpacedExecutable = "/home/me/My Printman/printman-desktop";

    private string _configRoot = "";

    [TestInitialize]
    public void CreateRoot()
    {
        _configRoot = Path.Combine(Path.GetTempPath(), "printman-login-linux-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_configRoot);
    }

    [TestCleanup]
    public void DeleteRoot()
    {
        try
        {
            Directory.Delete(_configRoot, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of the temp folder.
        }
    }

    private LinuxLoginItemService NewService(string executable = Executable) =>
        new(_configRoot, executable);

    [TestMethod]
    public void Entry_IsWrittenToTheAutostartFolder()
    {
        var service = NewService();

        service.Enable(Executable);

        Assert.AreEqual(Path.Combine(_configRoot, "autostart", "printman-desktop.desktop"), service.EntryPath);
        Assert.IsTrue(File.Exists(service.EntryPath));
    }

    [TestMethod]
    public void Entry_HasAQuotedExecLine_AndNoMinimizedFlag()
    {
        var service = NewService(SpacedExecutable);
        service.Enable(SpacedExecutable);

        var lines = File.ReadAllLines(service.EntryPath);

        CollectionAssert.Contains(lines, "[Desktop Entry]");
        CollectionAssert.Contains(lines, "Type=Application");
        CollectionAssert.Contains(lines, "Name=Printman");
        CollectionAssert.Contains(lines, $"Exec=\"{SpacedExecutable}\"");
        CollectionAssert.Contains(lines, "Terminal=false");
        CollectionAssert.Contains(lines, "X-GNOME-Autostart-enabled=true");
        CollectionAssert.Contains(lines, "Hidden=false");
        Assert.IsFalse(lines.Any(l => l.Contains("--minimized", StringComparison.Ordinal)), "The entry never carries the flag.");
    }

    [TestMethod]
    public void GetState_ReadsTheQuotedExecBack()
    {
        var service = NewService(SpacedExecutable);

        Assert.AreEqual(LoginItemState.Missing, service.GetState().State);

        service.Enable(SpacedExecutable);

        var status = service.GetState();
        Assert.AreEqual(LoginItemState.Enabled, status.State);
        Assert.AreEqual(SpacedExecutable, status.Target, "The quotes are not part of the path.");
    }

    [TestMethod]
    [DataRow("Hidden=true", LoginItemState.Disabled, DisplayName = "Hidden")]
    [DataRow("X-GNOME-Autostart-enabled=false", LoginItemState.Disabled, DisplayName = "Turned off in the desktop settings")]
    [DataRow("Hidden=false", LoginItemState.Enabled, DisplayName = "Visible")]
    [DataRow("X-GNOME-Autostart-enabled=True", LoginItemState.Enabled, DisplayName = "Still on")]
    public void GetState_FollowsTheDesktopValues(string replacementLine, LoginItemState expected)
    {
        var service = NewService();
        service.Enable(Executable);

        var key = replacementLine[..replacementLine.IndexOf('=')];
        var other = key == "Hidden" ? "X-GNOME-Autostart-enabled" : "Hidden";
        var otherValue = key == "Hidden" ? "true" : "false";
        var lines = File.ReadAllLines(service.EntryPath)
            .Where(l => !l.StartsWith(key + "=", StringComparison.Ordinal) && !l.StartsWith(other + "=", StringComparison.Ordinal))
            .Append(replacementLine)
            .Append($"{other}={otherValue}")
            .ToArray();
        File.WriteAllLines(service.EntryPath, lines);

        var status = service.GetState();

        Assert.AreEqual(expected, status.State);
        Assert.AreEqual(Executable, status.Target, "A disabled entry still reports its path.");
    }

    [TestMethod]
    public void GetState_WithNoExecLine_IsMissing()
    {
        var service = NewService();
        Directory.CreateDirectory(Path.GetDirectoryName(service.EntryPath)!);
        File.WriteAllLines(service.EntryPath, ["[Desktop Entry]", "Type=Application", "Name=Printman"]);

        Assert.AreEqual(LoginItemState.Missing, service.GetState().State);
    }

    [TestMethod]
    public void GetState_ReadsOnlyTheDesktopEntryGroup()
    {
        var service = NewService();
        Directory.CreateDirectory(Path.GetDirectoryName(service.EntryPath)!);
        File.WriteAllLines(service.EntryPath,
        [
            "[Desktop Action open]",
            "Exec=/bin/sh",
            "[Desktop Entry]",
            $"Exec=\"{Executable}\""
        ]);

        Assert.AreEqual(Executable, service.GetState().Target);
    }

    [TestMethod]
    public void Disable_RemovesTheEntry()
    {
        var service = NewService();
        service.Enable(Executable);

        service.Disable();

        Assert.IsFalse(File.Exists(service.EntryPath));
        Assert.AreEqual(LoginItemState.Missing, service.GetState().State);

        service.Disable(); // A second call is a no-op.
    }

    [TestMethod]
    public void Enable_WhenTheFolderCannotBeWritten_ThrowsALoginItemException()
    {
        // A file where the autostart folder belongs makes CreateDirectory fail.
        File.WriteAllText(Path.Combine(_configRoot, "autostart"), "blocked");

        Assert.ThrowsExactly<LoginItemException>(() => NewService().Enable(Executable));
    }

    [TestMethod]
    public void IsSupportedLocation_AlwaysAllowsTheCurrentPath()
    {
        Assert.IsTrue(NewService().IsSupportedLocation(Executable));
    }

    [TestMethod]
    public void Unquote_HandlesBareAndQuotedPaths()
    {
        Assert.AreEqual("/home/me/Printman", LinuxAutostartEntry.Unquote("\"/home/me/Printman\""));
        Assert.AreEqual("/home/me/Printman", LinuxAutostartEntry.Unquote("  /home/me/Printman  "));
        Assert.AreEqual("/home/me/Printman", LinuxAutostartEntry.Unquote("\"/home/me/Printman"));
    }

    [TestMethod]
    [DataRow("/home/u/My Apps/printman-desktop")]
    [DataRow("/home/u/My\"dir/printman-desktop")]
    [DataRow("/home/u/$cash/`tick`/printman-desktop")]
    [DataRow("/home/u/back\\slash/printman-desktop")]
    public void Quote_EscapesExecSpecialCharacters_AndRoundTrips(string path)
    {
        var quoted = LinuxAutostartEntry.Quote(path);
        Assert.AreEqual(path, LinuxAutostartEntry.Unquote(quoted));
    }

    [TestMethod]
    public void Quote_FollowsDesktopEntryEscaping()
    {
        // File text: each Exec escape backslash is string-escaped once more.
        Assert.AreEqual(@"""/a\\""b\\$c\\`d\\\\e""", LinuxAutostartEntry.Quote("/a\"b$c`d\\e"));
    }
}
