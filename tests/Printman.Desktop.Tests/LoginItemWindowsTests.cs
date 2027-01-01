using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Desktop.Services;

namespace Printman.Desktop.Tests;

/// <summary>
/// The Windows login item against a fake registry, so the tests run on any OS.
/// </summary>
[TestClass]
public sealed class LoginItemWindowsTests
{
    private const string Executable = @"C:\Users\Eslam\Printman\printman-desktop.exe";

    /// <summary>An in-memory <c>HKCU</c>.</summary>
    private sealed class FakeRegistryStore : IRegistryStore
    {
        private readonly Dictionary<(string Path, string Name), object> _values = [];

        public Exception? FailReads { get; set; }
        public Exception? FailWrites { get; set; }
        public List<(string Path, string Name)> Deleted { get; } = [];

        public string? GetString(string keyPath, string valueName) =>
            Read(keyPath, valueName) as string;

        public byte[]? GetBytes(string keyPath, string valueName) =>
            Read(keyPath, valueName) as byte[];

        public void SetString(string keyPath, string valueName, string value)
        {
            if (FailWrites is not null)
            {
                throw FailWrites;
            }

            _values[(keyPath, valueName)] = value;
        }

        public void DeleteValue(string keyPath, string valueName)
        {
            if (FailWrites is not null)
            {
                throw FailWrites;
            }

            Deleted.Add((keyPath, valueName));
            _values.Remove((keyPath, valueName));
        }

        public void PutBytes(string keyPath, string valueName, byte[] value) =>
            _values[(keyPath, valueName)] = value;

        private object? Read(string keyPath, string valueName)
        {
            if (FailReads is not null)
            {
                throw FailReads;
            }

            return _values.TryGetValue((keyPath, valueName), out var value) ? value : null;
        }
    }

    private static (WindowsLoginItemService Service, FakeRegistryStore Registry) NewService()
    {
        var registry = new FakeRegistryStore();
        return (new WindowsLoginItemService(registry, Executable), registry);
    }

    [TestMethod]
    public void RunKeyPath_IsThePerUserAutostartKey()
    {
        Assert.AreEqual(@"Software\Microsoft\Windows\CurrentVersion\Run", WindowsLoginItemService.RunKeyPath);
        Assert.AreEqual(
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
            WindowsLoginItemService.StartupApprovedKeyPath);
    }

    [TestMethod]
    public void CurrentTarget_IsTheInjectedExecutable()
    {
        var registry = new FakeRegistryStore();
        var service = new WindowsLoginItemService(registry, Executable);

        service.Enable(service.CurrentTarget);

        Assert.AreEqual(
            $"\"{Executable}\"",
            registry.GetString(WindowsLoginItemService.RunKeyPath, WindowsLoginItemService.ValueName),
            "Enable writes whatever CurrentTarget reports.");
    }

    [TestMethod]
    public void GetState_WithNoValue_IsMissing()
    {
        var (service, _) = NewService();
        Assert.AreEqual(LoginItemState.Missing, service.GetState().State);
        Assert.IsNull(service.GetState().Target);
    }

    [TestMethod]
    public void Enable_WritesTheQuotedExecutablePath()
    {
        var (service, registry) = NewService();

        service.Enable(Executable);

        Assert.AreEqual($"\"{Executable}\"", registry.GetString(WindowsLoginItemService.RunKeyPath, WindowsLoginItemService.ValueName));

        var status = service.GetState();
        Assert.AreEqual(LoginItemState.Enabled, status.State);
        Assert.AreEqual(Executable, status.Target, "The quotes are not part of the path.");
    }

    [TestMethod]
    public void Enable_ClearsADisabledStartupApprovedFlag()
    {
        var (service, registry) = NewService();
        service.Enable(Executable);
        registry.PutBytes(WindowsLoginItemService.StartupApprovedKeyPath, WindowsLoginItemService.ValueName, [3, 0, 0, 0]);
        Assert.AreEqual(LoginItemState.Disabled, service.GetState().State, "The seeded flag starts disabled.");

        service.Enable(Executable);

        Assert.IsNull(registry.GetBytes(WindowsLoginItemService.StartupApprovedKeyPath, WindowsLoginItemService.ValueName),
            "A fresh enable must not stay disabled in Task Manager.");
        Assert.AreEqual(LoginItemState.Enabled, service.GetState().State);
    }

    [TestMethod]
    [DataRow(new byte[] { 2, 0, 0, 0 }, LoginItemState.Enabled, DisplayName = "Enabled in Task Manager")]
    [DataRow(new byte[] { 3, 0, 0, 0 }, LoginItemState.Disabled, DisplayName = "Disabled by the user")]
    [DataRow(new byte[] { 6, 0, 0, 0 }, LoginItemState.Disabled, DisplayName = "Disabled by policy")]
    public void GetState_FollowsTheStartupApprovedFlag(byte[] approved, LoginItemState expected)
    {
        var (service, registry) = NewService();
        service.Enable(Executable);
        registry.PutBytes(WindowsLoginItemService.StartupApprovedKeyPath, WindowsLoginItemService.ValueName, approved);

        var status = service.GetState();

        Assert.AreEqual(expected, status.State);
        Assert.AreEqual(Executable, status.Target, "A disabled entry still reports its path.");
    }

    [TestMethod]
    public void Disable_RemovesTheRunValue_AndTheStartupFlag()
    {
        var (service, registry) = NewService();
        service.Enable(Executable);

        service.Disable();

        Assert.AreEqual(LoginItemState.Missing, service.GetState().State);
        CollectionAssert.Contains(registry.Deleted, (WindowsLoginItemService.RunKeyPath, WindowsLoginItemService.ValueName));
        CollectionAssert.Contains(registry.Deleted, (WindowsLoginItemService.StartupApprovedKeyPath, WindowsLoginItemService.ValueName));
    }

    [TestMethod]
    public void Disable_WithNoEntry_IsANoOp()
    {
        var (service, _) = NewService();
        service.Disable();
        Assert.AreEqual(LoginItemState.Missing, service.GetState().State);
    }

    [TestMethod]
    public void Enable_WhenTheRegistryWriteFails_ThrowsALoginItemException()
    {
        var (service, registry) = NewService();
        registry.FailWrites = new UnauthorizedAccessException("denied");

        var error = Assert.ThrowsExactly<LoginItemException>(() => service.Enable(Executable));

        Assert.AreEqual("denied", error.Message);
        Assert.AreEqual(LoginItemState.Missing, service.GetState().State, "Nothing is written on failure.");
    }

    [TestMethod]
    public void Disable_WhenTheRegistryDeleteFails_ThrowsALoginItemException()
    {
        var (service, registry) = NewService();
        service.Enable(Executable);
        registry.FailWrites = new UnauthorizedAccessException("denied");

        Assert.ThrowsExactly<LoginItemException>(() => service.Disable());
    }

    [TestMethod]
    public void GetState_WhenTheRegistryReadFails_IsMissingInsteadOfThrowing()
    {
        var (service, registry) = NewService();
        service.Enable(Executable);
        registry.FailReads = new UnauthorizedAccessException("denied");

        Assert.AreEqual(LoginItemState.Missing, service.GetState().State);
    }

    [TestMethod]
    public void Unquote_DropsTrailingText_AndHandlesBarePaths()
    {
        Assert.AreEqual(@"C:\Apps\Printman.exe", WindowsLoginItemService.Unquote("\"C:\\Apps\\Printman.exe\""));
        Assert.AreEqual(@"C:\Apps\Printman.exe", WindowsLoginItemService.Unquote("\"C:\\Apps\\Printman.exe\" --minimized"));
        Assert.AreEqual(@"C:\Apps\Printman.exe", WindowsLoginItemService.Unquote("  C:\\Apps\\Printman.exe  "));
        Assert.AreEqual(@"C:\Apps\", WindowsLoginItemService.Unquote("\"C:\\Apps\\"));
    }
}