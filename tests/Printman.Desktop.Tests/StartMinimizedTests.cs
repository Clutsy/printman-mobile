using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Printman.Core.Models;
using Printman.Desktop.Resources;
using Printman.Desktop.Services;
using Printman.Desktop.Views;
using Printman.Services;
using Printman.Services.Cups;

namespace Printman.Desktop.Tests;

[TestClass]
public sealed class StartMinimizedTests
{
    private static HeadlessUnitTestSession Session =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(StartMinimizedTests).Assembly);

    private string? _previousConfigDir;
    private string _configDir = "";

    [TestInitialize]
    public void UseTempConfigDir()
    {
        _previousConfigDir = SettingsStore.OverrideConfigDirectory;
        _configDir = Path.Combine(Path.GetTempPath(), "printman-start-minimized-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_configDir);
        SettingsStore.OverrideConfigDirectory = _configDir;
    }

    [TestCleanup]
    public void RestoreConfigDir()
    {
        SettingsStore.OverrideConfigDirectory = _previousConfigDir;
        try
        {
            Directory.Delete(_configDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of the temp folder.
        }
    }

    private sealed class FakeTrayHost(bool available) : ITrayHostDetector
    {
        public int Calls { get; private set; }

        public bool IsAvailable()
        {
            Calls++;
            return available;
        }
    }

    private sealed class FakeTools(Func<string[], ExternalToolResult>? reply = null, string? path = "/usr/bin/dbus-send") : IExternalTools
    {
        public List<string[]> Calls { get; } = [];
        public TimeSpan? Timeout { get; private set; }

        public string? Find(string name) => name == "dbus-send" ? path : null;

        public Task<ExternalToolResult> RunAsync(
            string executable,
            IEnumerable<string> arguments,
            string? stdoutFile = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var args = arguments.ToArray();
            Calls.Add(args);
            Timeout = timeout;
            return Task.FromResult((reply ?? (_ => new ExternalToolResult(0, "boolean true", "")))(args));
        }
    }

    private static ExternalToolResult Ok(string stdout) => new(0, stdout, "");

    // ---- Options ----

    [TestMethod]
    public void StartupOptions_ParsesMinimizedFlag_AndIgnoresUnknownArgs()
    {
        Assert.IsFalse(StartupOptions.Parse(null).Minimized);
        Assert.IsFalse(StartupOptions.Parse([]).Minimized);
        Assert.IsFalse(StartupOptions.Parse(["--other", "x"]).Minimized);
        Assert.IsTrue(StartupOptions.Parse(["--minimized"]).Minimized);
        Assert.IsTrue(StartupOptions.Parse(["--other", "--MINIMIZED"]).Minimized);
    }

    // ---- Decision ----

    [TestMethod]
    public void IsHiddenStartRequested_FollowsFlagThenSetting()
    {
        var off = new Settings();
        var on = new Settings { General = new GeneralSettings { StartMinimized = true } };

        Assert.IsFalse(StartupVisibility.IsHiddenStartRequested(new StartupOptions(false), off));
        Assert.IsTrue(StartupVisibility.IsHiddenStartRequested(new StartupOptions(false), on));
        Assert.IsTrue(StartupVisibility.IsHiddenStartRequested(new StartupOptions(true), off));
    }

    // ---- Linux tray host check ----

    [TestMethod]
    public void DBusTrayHostDetector_AsksForTheWatcherOwner_ThenForARegisteredHost()
    {
        var tools = new FakeTools();
        Assert.IsTrue(new DBusTrayHostDetector(tools).IsAvailable());

        Assert.AreEqual(2, tools.Calls.Count);
        CollectionAssert.Contains(tools.Calls[0], "--session");
        CollectionAssert.Contains(tools.Calls[0], "org.freedesktop.DBus.NameHasOwner");
        CollectionAssert.Contains(tools.Calls[0], "string:org.kde.StatusNotifierWatcher");
        CollectionAssert.Contains(tools.Calls[1], "--dest=org.kde.StatusNotifierWatcher");
        CollectionAssert.Contains(tools.Calls[1], "org.freedesktop.DBus.Properties.Get");
        CollectionAssert.Contains(tools.Calls[1], "string:IsStatusNotifierHostRegistered");
        Assert.AreEqual(TimeSpan.FromSeconds(2), tools.Timeout, "Each check uses a short timeout.");
    }

    [TestMethod]
    public void DBusTrayHostDetector_WatcherWithoutRegisteredHost_MeansNoTrayHost()
    {
        var tools = new FakeTools(args => args.Contains("org.freedesktop.DBus.Properties.Get")
            ? Ok("variant       boolean false")
            : Ok("boolean true"));
        Assert.IsFalse(new DBusTrayHostDetector(tools).IsAvailable());
        Assert.AreEqual(2, tools.Calls.Count);
    }

    [TestMethod]
    public void DBusTrayHostDetector_HostPropertyReadFails_MeansNoTrayHost()
    {
        Assert.IsFalse(new DBusTrayHostDetector(new FakeTools(args => args.Contains("org.freedesktop.DBus.Properties.Get")
            ? new ExternalToolResult(1, "", "no such property")
            : Ok("boolean true"))).IsAvailable());
        Assert.IsFalse(new DBusTrayHostDetector(new FakeTools(args => args.Contains("org.freedesktop.DBus.Properties.Get")
            ? throw new OperationCanceledException()
            : Ok("boolean true"))).IsAvailable(), "A timeout on the property read.");
    }

    [TestMethod]
    public void DBusTrayHostDetector_MissingWatcher_SkipsTheHostRead()
    {
        var tools = new FakeTools(_ => Ok("   boolean false"));
        Assert.IsFalse(new DBusTrayHostDetector(tools).IsAvailable());
        Assert.AreEqual(1, tools.Calls.Count);
    }

    [TestMethod]
    public void DBusTrayHostDetector_FailureModesMeanNoTrayHost()
    {
        Assert.IsFalse(new DBusTrayHostDetector(new FakeTools(path: null)).IsAvailable(), "No dbus-send on PATH.");
        Assert.IsFalse(new DBusTrayHostDetector(new FakeTools(_ => new ExternalToolResult(1, "boolean true", "no bus"))).IsAvailable());
        Assert.IsFalse(new DBusTrayHostDetector(new FakeTools(_ => throw new OperationCanceledException())).IsAvailable(), "A timeout.");
        Assert.IsFalse(new DBusTrayHostDetector(new FakeTools(_ => throw new InvalidOperationException("boom"))).IsAvailable());
    }

    [TestMethod]
    public void TrayHostDetector_ForCurrentOs_UsesDBusOnlyOnLinux()
    {
        var detector = DBusTrayHostDetector.CreateForCurrentOs();
        if (OperatingSystem.IsLinux())
        {
            Assert.IsInstanceOfType<DBusTrayHostDetector>(detector);
        }
        else
        {
            Assert.IsInstanceOfType<AssumedTrayHostDetector>(detector);
            Assert.IsTrue(detector.IsAvailable());
        }
    }

    // ---- Window behaviour ----

    private static MainWindow NewMainWindow(SettingsService settings) =>
        new(new DesktopServerManager(), new WebUiPresenter(), settings);

    private static async Task WithWindow(Settings initial, Func<MainWindow, SettingsService, Task> body)
    {
        await Session.Dispatch(async () =>
        {
            var settings = new SettingsService(initial);
            var window = NewMainWindow(settings);
            try
            {
                await body(window, settings);
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static Settings StartMinimizedOn() => new() { General = new GeneralSettings { StartMinimized = true } };

    [TestMethod]
    public Task Apply_SettingOff_ShowsTheWindow() => WithWindow(new Settings(), async (window, settings) =>
    {
        var hidden = await StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, new FakeTrayHost(true), isLinux: false);
        Assert.IsFalse(hidden);
        Assert.IsTrue(window.IsVisible);
    });

    [TestMethod]
    public Task Apply_SettingOn_HidesTheWindow() => WithWindow(StartMinimizedOn(), async (window, settings) =>
    {
        var hidden = await StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, new FakeTrayHost(true), isLinux: false);
        Assert.IsTrue(hidden);
        Assert.IsFalse(window.IsVisible);
    });

    [TestMethod]
    public Task Apply_MinimizedFlag_HidesWithoutSavingTheSetting() => WithWindow(new Settings(), async (window, settings) =>
    {
        var changes = 0;
        settings.Changed += _ => changes++;
        var hidden = await StartupVisibility.ApplyAsync(window, StartupOptions.Parse(["--minimized"]), settings, new FakeTrayHost(true), isLinux: false);
        Assert.IsTrue(hidden);
        Assert.IsFalse(window.IsVisible);
        Assert.IsFalse(settings.Current.General.StartMinimized, "--minimized never changes the saved setting.");
        Assert.AreEqual(0, changes);
        Assert.IsFalse(File.Exists(SettingsStore.GetSettingsPath()), "Nothing is written to settings.json.");
    });

    [TestMethod]
    public Task Apply_NotLinux_NeverAsksTheTrayHost() => WithWindow(StartMinimizedOn(), async (window, settings) =>
    {
        var host = new FakeTrayHost(false);
        Assert.IsTrue(await StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, host, isLinux: false));
        Assert.AreEqual(0, host.Calls, "Windows and macOS skip the D-Bus check.");
    });

    [TestMethod]
    public Task Apply_LinuxWithoutTrayHost_ShowsTheWindow() => WithWindow(StartMinimizedOn(), async (window, settings) =>
    {
        var hidden = await StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, new FakeTrayHost(false), isLinux: true);
        Assert.IsFalse(hidden);
        Assert.IsTrue(window.IsVisible);
    });

    [TestMethod]
    public Task Apply_LinuxWithTrayHost_StaysHidden() => WithWindow(StartMinimizedOn(), async (window, settings) =>
    {
        var host = new FakeTrayHost(true);
        Assert.IsTrue(await StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, host, isLinux: true));
        Assert.IsFalse(window.IsVisible);
        Assert.AreEqual(1, host.Calls);
    });

    [TestMethod]
    public Task Apply_LinuxDetectorThrows_ShowsTheWindow() => WithWindow(StartMinimizedOn(), async (window, settings) =>
    {
        var hidden = await StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, new ThrowingTrayHost(), isLinux: true);
        Assert.IsFalse(hidden);
        Assert.IsTrue(window.IsVisible);
    });

    private sealed class ThrowingTrayHost : ITrayHostDetector
    {
        public bool IsAvailable() => throw new InvalidOperationException("boom");
    }

    private sealed class BlockingTrayHost : ITrayHostDetector
    {
        public ManualResetEventSlim Release { get; } = new();
        public int? ThreadId { get; private set; }

        public bool IsAvailable()
        {
            ThreadId = Environment.CurrentManagedThreadId;
            Release.Wait(TimeSpan.FromSeconds(10));
            return true;
        }
    }

    [TestMethod]
    public Task Apply_LinuxCheck_RunsOffTheUiThread_AndDoesNotBlockIt() => WithWindow(StartMinimizedOn(), async (window, settings) =>
    {
        var host = new BlockingTrayHost();
        var uiThread = Environment.CurrentManagedThreadId;
        var pending = StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, host, isLinux: true);

        // The UI thread is free while the check blocks, so the caller can start the server at once.
        Assert.IsFalse(pending.IsCompleted);
        Assert.IsFalse(window.IsVisible, "The window stays hidden while the check runs.");

        host.Release.Set();
        Assert.IsTrue(await pending);
        Assert.AreNotEqual(uiThread, host.ThreadId, "The check ran on a pool thread.");
    });

    // ---- Server start with a hidden window ----

    [TestMethod]
    public Task AutoStartServer_StartsTheServer_WhileTheWindowStaysHidden() => WithWindow(
        new Settings { General = new GeneralSettings { StartMinimized = true, AutoStartServer = true } },
        async (window, settings) =>
        {
            await StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, new FakeTrayHost(true), isLinux: false);
            Assert.IsFalse(window.IsVisible);

            var started = 0;
            var refreshed = 0;
            await ServerStartup.InitializeAsync(settings, _ => { started++; return Task.CompletedTask; }, () => { refreshed++; return Task.CompletedTask; });

            Assert.AreEqual(1, started, "A hidden start still starts the server.");
            Assert.AreEqual(0, refreshed);
            Assert.IsFalse(window.IsVisible);
        });

    [TestMethod]
    public async Task ServerStartup_WithAutoStartOff_OnlyRefreshesTheEnvironment()
    {
        var settings = new SettingsService(new Settings { General = new GeneralSettings { StartMinimized = true } });
        var started = 0;
        var refreshed = 0;
        await ServerStartup.InitializeAsync(settings, _ => { started++; return Task.CompletedTask; }, () => { refreshed++; return Task.CompletedTask; });
        Assert.AreEqual(0, started);
        Assert.AreEqual(1, refreshed);
    }

    [TestMethod]
    public Task AutoStartServer_DoesNotWaitForTheLinuxTrayCheck() => WithWindow(
        new Settings { General = new GeneralSettings { StartMinimized = true, AutoStartServer = true } },
        async (window, settings) =>
        {
            var host = new BlockingTrayHost();
            var pending = StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, host, isLinux: true);

            var started = 0;
            await ServerStartup.InitializeAsync(settings, _ => { started++; return Task.CompletedTask; }, () => Task.CompletedTask);

            Assert.AreEqual(1, started, "The server starts while the tray check still runs.");
            Assert.IsFalse(pending.IsCompleted);
            host.Release.Set();
            await pending;
        });

    // ---- Hidden start: the window was never shown ----

    [TestMethod]
    public Task ShowFromTray_AfterAHiddenStart_ShowsAndActivatesTheNeverShownWindow() => WithWindow(StartMinimizedOn(), async (window, settings) =>
    {
        await StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, new FakeTrayHost(true), isLinux: false);
        Assert.IsFalse(window.IsVisible);

        window.ShowFromTray(); // The same call the Activated handler and the tray click make.
        Assert.IsTrue(window.IsVisible);
        Assert.AreEqual(WindowState.Normal, window.WindowState);
    });

    [TestMethod]
    public Task TrayAbout_WhenTheMainWindowWasNeverShown_OpensWithoutAnOwner() => WithWindow(StartMinimizedOn(), async (window, settings) =>
    {
        await StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, new FakeTrayHost(true), isLinux: false);
        Assert.IsFalse(window.IsVisible);

        window.ShowAboutWindow();

        var aboutWindow = window.OpenAboutWindow;
        try
        {
            Assert.IsNotNull(aboutWindow, "Tray About opens while the main window is hidden.");
            Assert.IsTrue(aboutWindow.IsVisible);
            Assert.IsNull(aboutWindow.Owner);
            Assert.IsFalse(window.IsVisible, "Opening it does not show the main window.");
        }
        finally
        {
            aboutWindow?.Close();
        }
    });

    [TestMethod]
    public async Task ShowFromTray_WhenAlreadyVisible_JustActivates()
    {
        await Session.Dispatch(() =>
        {
            var settings = new SettingsService(new Settings());
            var window = NewMainWindow(settings);
            window.Show();
            try
            {
                window.WindowState = WindowState.Minimized;
                window.ShowFromTray();
                Assert.IsTrue(window.IsVisible);
                Assert.AreEqual(WindowState.Normal, window.WindowState, "A minimized window is restored.");
            }
            finally
            {
                window.MarkQuitting();
                window.Close();
            }
        }, CancellationToken.None);
    }

    // ---- Second launch ----

    private sealed class FakeChannel : ISecondInstanceChannel
    {
        private Action? _onSignal;
        public bool Opened { get; private set; }
        public int Signals { get; private set; }
        public bool Disposed { get; private set; }

        public ChannelOpenResult TryOpenAsFirstInstance()
        {
            Opened = true;
            return ChannelOpenResult.Opened;
        }

        public void StartAccepting(Action onSignal) => _onSignal = onSignal;

        /// <summary>Signals before this count fail, as when the first instance has no listener yet.</summary>
        public int OpenAfterSignals { get; init; }

        public bool TrySignalFirstInstance()
        {
            Signals++;
            if (Signals < OpenAfterSignals)
            {
                return false;
            }

            _onSignal?.Invoke();
            return _onSignal is not null;
        }

        public void Dispose() => Disposed = true;
    }

    [TestMethod]
    public Task SecondInstanceSignal_ShowsTheHiddenWindow() => WithWindow(StartMinimizedOn(), async (window, settings) =>
    {
        await StartupVisibility.ApplyAsync(window, new StartupOptions(false), settings, new FakeTrayHost(true), isLinux: false);
        Assert.IsFalse(window.IsVisible);

        var channel = new FakeChannel();
        SecondInstanceHandler.Attach(channel, window);

        // The second instance signals from another thread, as the real channels do.
        var sent = await Task.Run(channel.TrySignalFirstInstance);
        Assert.IsTrue(sent);
        Assert.IsFalse(window.IsVisible, "The show posts to the UI thread.");
        Dispatcher.UIThread.RunJobs();
        Assert.IsTrue(window.IsVisible, "A second launch shows the running window.");
    });

    [TestMethod]
    public Task SecondInstanceSignal_RestoresAMinimizedWindow_OnEverySignal() => WithWindow(new Settings(), async (window, settings) =>
    {
        window.Show();
        var channel = new FakeChannel();
        SecondInstanceHandler.Attach(channel, window);

        window.WindowState = WindowState.Minimized;
        channel.TrySignalFirstInstance();
        Dispatcher.UIThread.RunJobs();
        Assert.AreEqual(WindowState.Normal, window.WindowState);

        window.Hide();
        channel.TrySignalFirstInstance();
        Dispatcher.UIThread.RunJobs();
        Assert.IsTrue(window.IsVisible, "A later signal works too.");
        await Task.CompletedTask;
    });

    [TestMethod]
    public void SecondInstanceHandler_AllowsAMissingChannel()
    {
        SecondInstanceHandler.Attach(null, null!); // No channel means nothing to wire.
    }

    private static string ShortTempPath() => Path.Combine(Path.GetTempPath(), "pm" + Guid.NewGuid().ToString("N")[..8]);

    private static bool WaitFor(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
            {
                return false;
            }

            Thread.Sleep(10);
        }

        return true;
    }

    [TestMethod]
    [UnsupportedOSPlatform("windows")]
    public void UnixSocketChannel_SignalsTheListener_AndRemovesTheSocketOnDispose()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Windows uses the named event channel.");
        }

        var dir = ShortTempPath();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "s.sock");
        try
        {
            var signals = 0;
            using (var first = new UnixSocketSecondInstanceChannel(path))
            {
                Assert.AreEqual(ChannelOpenResult.Opened, first.TryOpenAsFirstInstance());
                Assert.IsTrue(File.Exists(path));
                Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path), "The socket is user-only.");

                // A signal that arrives before the listener starts waits in the backlog.
                using var early = new UnixSocketSecondInstanceChannel(path);
                Assert.IsTrue(early.TrySignalFirstInstance());

                first.StartAccepting(() => Interlocked.Increment(ref signals));
                Assert.IsTrue(WaitFor(() => Volatile.Read(ref signals) == 1), "The early signal is delivered.");

                using var second = new UnixSocketSecondInstanceChannel(path);
                Assert.IsTrue(second.TrySignalFirstInstance());
                Assert.IsTrue(second.TrySignalFirstInstance());
                Assert.IsTrue(WaitFor(() => Volatile.Read(ref signals) == 3), "Every signal reaches the first instance.");
            }

            Assert.IsFalse(File.Exists(path), "Dispose removes the socket file.");
            using var late = new UnixSocketSecondInstanceChannel(path);
            Assert.IsFalse(late.TrySignalFirstInstance(), "With no first instance, signaling fails and the launch just exits.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    [UnsupportedOSPlatform("windows")]
    public void UnixSocketChannel_ReplacesAStaleSocketFile_ButNotALiveOne()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Windows uses the named event channel.");
        }

        var dir = ShortTempPath();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "s.sock");
        try
        {
            // A real stale socket, as a crashed run leaves it. .NET unlinks the path when a bound socket
            // closes, so move the socket node away during the close and move it back after.
            var parked = path + ".parked";
            using (var crashed = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified))
            {
                crashed.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(path));
                crashed.Listen(1);
                File.Move(path, parked);
            }

            File.Move(parked, path);

            Assert.IsTrue(File.Exists(path), "The crashed run leaves its socket file.");
            using (var first = new UnixSocketSecondInstanceChannel(path))
            {
                Assert.AreEqual(ChannelOpenResult.Opened, first.TryOpenAsFirstInstance(), "A stale socket does not block the start.");

                var signals = 0;
                first.StartAccepting(() => Interlocked.Increment(ref signals));
                using var impostor = new UnixSocketSecondInstanceChannel(path);
                Assert.AreEqual(ChannelOpenResult.LiveOwnerExists, impostor.TryOpenAsFirstInstance(), "A live listener is never taken over.");
                Assert.IsTrue(File.Exists(path), "The impostor leaves the live socket alone.");

                using var second = new UnixSocketSecondInstanceChannel(path);
                Assert.IsTrue(second.TrySignalFirstInstance());
                Assert.IsTrue(WaitFor(() => Volatile.Read(ref signals) >= 1));
            }

            Assert.IsFalse(File.Exists(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    [UnsupportedOSPlatform("windows")]
    public void UnixSocketChannel_AFailedBindOnALiveSocket_KeepsTheFile_AndTheOwnerStillGetsSignals()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Windows uses the named event channel.");
        }

        var dir = ShortTempPath();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "s.sock");
        try
        {
            var signals = 0;
            using var owner = new UnixSocketSecondInstanceChannel(path);

            // Launch B passes the file check, then launch A binds, then B binds and fails with EADDRINUSE.
            using var loser = new UnixSocketSecondInstanceChannel(path, beforeBind: () =>
            {
                Assert.AreEqual(ChannelOpenResult.Opened, owner.TryOpenAsFirstInstance());
                owner.StartAccepting(() => Interlocked.Increment(ref signals));
            });
            Assert.AreEqual(ChannelOpenResult.LiveOwnerExists, loser.TryOpenAsFirstInstance(), "The loser sees the live owner.");
            Assert.IsTrue(File.Exists(path), "The loser does not delete the live socket.");
            loser.Dispose();
            Assert.IsTrue(File.Exists(path), "Dispose of the loser does not delete it either.");

            using var second = new UnixSocketSecondInstanceChannel(path);
            Assert.IsTrue(second.TrySignalFirstInstance());
            Assert.IsTrue(WaitFor(() => Volatile.Read(ref signals) >= 1), "The owner still gets signals.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    [UnsupportedOSPlatform("windows")]
    public void Program_ExitsAtOnce_WhenALiveOwnerHoldsTheRealChannel()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Windows uses the named event channel.");
        }

        var dir = ShortTempPath();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "s.sock");
        try
        {
            var signals = 0;
            using var first = new UnixSocketSecondInstanceChannel(path);
            Assert.IsTrue(Program.ShouldRun(first.TryOpenAsFirstInstance()), "The first launch runs.");
            first.StartAccepting(() => Interlocked.Increment(ref signals));

            // A launch from another session passes the mutex but finds the live owner on the channel.
            using var other = new UnixSocketSecondInstanceChannel(path);
            Assert.IsFalse(Program.ShouldRun(other.TryOpenAsFirstInstance()), "The duplicate launch exits.");
            Assert.IsTrue(WaitFor(() => Volatile.Read(ref signals) >= 1), "The probe also showed the first window.");
            Assert.IsTrue(File.Exists(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        Assert.IsTrue(Program.ShouldRun(ChannelOpenResult.Unavailable), "A channel that cannot open does not stop the app.");
    }

    [TestMethod]
    public void Program_SignalFirstInstance_RetriesUntilTheFirstInstanceListens()
    {
        var channel = new FakeChannel { OpenAfterSignals = 3 };
        channel.StartAccepting(() => { });
        Assert.IsTrue(Program.SignalFirstInstance(channel, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(10)));
        Assert.AreEqual(3, channel.Signals);

        var dead = new FakeChannel { OpenAfterSignals = int.MaxValue };
        dead.StartAccepting(() => { });
        Assert.IsFalse(Program.SignalFirstInstance(dead, TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(10)));
        Assert.IsGreaterThan(1, dead.Signals);
    }

    [TestMethod]
    [UnsupportedOSPlatform("windows")]
    public void UnixSocketChannel_TempFallback_RejectsASymlinkedFolder_AndUsesTheUserIdName()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Windows uses the named event channel.");
        }

        var root = ShortTempPath();
        var elsewhere = ShortTempPath();
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(elsewhere, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            var tools = new ExternalTool();
            var good = UnixSocketSecondInstanceChannel.TempFallbackPath(root, tools);
            Assert.IsNotNull(good, "A fresh folder of the current user passes.");
            var folder = Path.GetDirectoryName(good)!;
            StringAssert.Matches(Path.GetFileName(folder), new System.Text.RegularExpressions.Regex("^printman-[0-9]+$"));

            Directory.Delete(folder);
            Directory.CreateSymbolicLink(folder, elsewhere);
            Assert.IsNull(UnixSocketSecondInstanceChannel.TempFallbackPath(root, tools), "A symlinked folder is rejected.");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    [TestMethod]
    [UnsupportedOSPlatform("windows")]
    public void UnixSocketChannel_DefaultPath_IsInTheRuntimeDirWhenSet_AndShortEnough()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Windows uses the named event channel.");
        }

        var previous = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        var dir = ShortTempPath();
        Directory.CreateDirectory(dir);
        try
        {
            Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", dir);
            Assert.AreEqual(Path.Combine(dir, UnixSocketSecondInstanceChannel.SocketFileName), UnixSocketSecondInstanceChannel.DefaultPath());

            Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", null);
            var fallback = UnixSocketSecondInstanceChannel.DefaultPath();
            Assert.IsNotNull(fallback, "The temp fallback exists.");
            Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(fallback)!), "The fallback folder is user-only.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_RUNTIME_DIR", previous);
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    [UnsupportedOSPlatform("windows")]
    public void UnixSocketChannel_PathTooLong_StaysOffInsteadOfThrowing()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Windows uses the named event channel.");
        }

        using var channel = new UnixSocketSecondInstanceChannel("/tmp/" + new string('a', 200) + "/s.sock");
        Assert.AreEqual(ChannelOpenResult.Unavailable, channel.TryOpenAsFirstInstance());
        Assert.IsFalse(channel.TrySignalFirstInstance());
    }

    [TestMethod]
    [SupportedOSPlatform("windows")]
    public void NamedEventChannel_SignalsTheListener()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The named event channel needs Windows.");
        }

        var name = "Printman.Desktop.Show.Test." + Guid.NewGuid().ToString("N");
        var signals = 0;
        using var first = new NamedEventSecondInstanceChannel(name);
        Assert.AreEqual(ChannelOpenResult.Opened, first.TryOpenAsFirstInstance());

        using var second = new NamedEventSecondInstanceChannel(name);
        Assert.IsTrue(second.TrySignalFirstInstance(), "A signal before the listener starts stays set.");

        first.StartAccepting(() => Interlocked.Increment(ref signals));
        Assert.IsTrue(WaitFor(() => Volatile.Read(ref signals) == 1));
        Assert.IsTrue(second.TrySignalFirstInstance());
        Assert.IsTrue(WaitFor(() => Volatile.Read(ref signals) == 2));
    }

    [TestMethod]
    [SupportedOSPlatform("windows")]
    public void NamedEventChannel_WithNoFirstInstance_FailsToSignal()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The named event channel needs Windows.");
        }

        using var channel = new NamedEventSecondInstanceChannel("Printman.Desktop.Show.Test." + Guid.NewGuid().ToString("N"));
        Assert.IsFalse(channel.TrySignalFirstInstance());
    }

    [TestMethod]
    public void SecondInstanceChannel_ForCurrentOs_MatchesTheOs()
    {
        using var channel = SecondInstanceChannel.CreateForCurrentOs();
        if (OperatingSystem.IsWindows())
        {
            Assert.IsInstanceOfType<NamedEventSecondInstanceChannel>(channel);
        }
        else
        {
            Assert.IsInstanceOfType<UnixSocketSecondInstanceChannel>(channel);
        }
    }

    // ---- Settings panel ----

    private static void RunSettingsPanel(Settings initial, Action<MainWindow, SettingsService> body)
    {
        var serverManager = new DesktopServerManager();
        var settings = new SettingsService(initial);
        var window = new MainWindow(serverManager, new WebUiPresenter(), settings);
        window.Show();
        try
        {
            body(window, settings);
        }
        finally
        {
            window.MarkQuitting();
            window.Close();
            serverManager.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    [TestMethod]
    public async Task Settings_StartMinimizedCheckbox_LoadsSavesAndReloadsOnExternalChange()
    {
        await Session.Dispatch(() =>
        {
            RunSettingsPanel(new Settings { General = new GeneralSettings { StartMinimized = true } }, (window, settings) =>
            {
                var box = window.FindControl<CheckBox>("StartMinimizedCheckBox")!;
                Assert.IsTrue(box.IsChecked == true, "The checkbox loads the saved value.");
                Assert.AreEqual("settings.general.start-minimized", Avalonia.Automation.AutomationProperties.GetAutomationId(box));
                Assert.AreEqual("Start minimized to the tray", box.Content);

                box.IsChecked = false;
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(settings.Current.General.StartMinimized, "A click saves at once.");
                Assert.IsTrue(SettingsStore.Load().General is { StartMinimized: false });

                settings.Update(s => s.General.StartMinimized = true);
                Dispatcher.UIThread.RunJobs();
                Assert.IsTrue(box.IsChecked == true, "An external change refreshes the control.");
            });
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task Settings_StartMinimizedChange_DoesNotShowTheRestartBar()
    {
        await Session.Dispatch(() =>
        {
            RunSettingsPanel(new Settings(), (window, _) =>
            {
                window.FindControl<CheckBox>("StartMinimizedCheckBox")!.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.IsFalse(window.FindControl<Border>("RestartBar")!.IsVisible);
            });
        }, CancellationToken.None);
    }

    [TestMethod]
    public async Task Settings_ClosingCommitsAValidPendingPortAndPin()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new SettingsService(new Settings { WebUi = new WebUiSettings { Port = 5000, RequirePin = true, Pin = "246810" } });
            var window = new MainWindow(serverManager, new WebUiPresenter(), settings);
            window.Show();
            try
            {
                window.FindControl<TextBox>("WebPortTextBox")!.Text = "5051";
                window.FindControl<TextBox>("CustomPinTextBox")!.Text = "13579";
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual(5000, settings.Current.WebUi.Port, "A keystroke does not save.");

                window.Close();
                Dispatcher.UIThread.RunJobs();

                Assert.AreEqual(5051, settings.Current.WebUi.Port, "Closing commits the pending port.");
                Assert.AreEqual("13579", settings.Current.WebUi.Pin, "Closing commits the pending PIN.");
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
    public async Task Settings_ClosingDropsInvalidPendingValues_AndSkipsUnchangedOnes()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new SettingsService(new Settings { WebUi = new WebUiSettings { Port = 5000, RequirePin = true, Pin = "246810" } });
            var changes = 0;
            settings.Changed += _ => changes++;
            var window = new MainWindow(serverManager, new WebUiPresenter(), settings);
            window.Show();
            try
            {
                window.FindControl<TextBox>("WebPortTextBox")!.Text = "70000";
                window.FindControl<TextBox>("CustomPinTextBox")!.Text = "12";
                Dispatcher.UIThread.RunJobs();

                window.Close();
                Dispatcher.UIThread.RunJobs();

                Assert.AreEqual(5000, settings.Current.WebUi.Port, "An out-of-range port is not saved.");
                Assert.AreEqual("246810", settings.Current.WebUi.Pin, "A short PIN is not saved.");

                // Untouched controls cause no write at all.
                var window2 = new MainWindow(serverManager, new WebUiPresenter(), settings);
                window2.Show();
                var before = changes;
                window2.MarkQuitting();
                window2.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual(before, changes, "Closing with no edits does not save.");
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
    public async Task Settings_LostFocusAfterClosing_DoesNotSaveTheValueTwice()
    {
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var settings = new SettingsService(new Settings { WebUi = new WebUiSettings { Port = 5000, RequirePin = true, Pin = "246810" } });
            var window = new MainWindow(serverManager, new WebUiPresenter(), settings);
            window.Show();
            try
            {
                var port = window.FindControl<TextBox>("WebPortTextBox")!;
                var pin = window.FindControl<TextBox>("CustomPinTextBox")!;
                port.Text = "5051";
                pin.Text = "13579";

                var changes = 0;
                settings.Changed += _ => changes++;

                window.Close(); // OnClosing commits both values once.
                Dispatcher.UIThread.RunJobs();
                Assert.AreEqual(2, changes, "One save for the port and one for the PIN.");

                // The focus loss that follows a close must not save the same values again.
                port.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
                pin.RaiseEvent(new RoutedEventArgs(InputElement.LostFocusEvent));
                Dispatcher.UIThread.RunJobs();

                Assert.AreEqual(2, changes, "LostFocus after OnClosing does not save again.");
                Assert.AreEqual(5051, settings.Current.WebUi.Port);
                Assert.AreEqual("13579", settings.Current.WebUi.Pin);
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
    [DataRow(false, true, false, DisplayName = "Saved setting")]
    [DataRow(true, false, false, DisplayName = "CLI flag")]
    [DataRow(true, true, false, DisplayName = "Both")]
    [DataRow(false, false, true, DisplayName = "Neither: normal start")]
    public async Task HiddenStart_DoesNotHandTheWindowToTheLifetime_BecauseAvaloniaWouldShowIt(
        bool cliFlag, bool savedSetting, bool windowIsAttached)
    {
        // Regression: Avalonia shows ClassicDesktopStyleApplicationLifetime.MainWindow when the app finishes
        // starting. App assigned it unconditionally, so "Start minimized to the tray" still opened the window
        // on Windows. A hidden start must leave MainWindow unassigned.
        await Session.Dispatch(() =>
        {
            var serverManager = new DesktopServerManager();
            var window = new MainWindow(serverManager, new WebUiPresenter(), new SettingsService(new Settings()));
            using var lifetime = new Avalonia.Controls.ApplicationLifetimes.ClassicDesktopStyleApplicationLifetime();
            try
            {
                var settings = new Settings { General = new GeneralSettings { StartMinimized = savedSetting } };
                var options = StartupOptions.Parse(cliFlag ? ["--minimized"] : []);

                StartupVisibility.AttachMainWindow(lifetime, window, options, settings);

                Assert.AreEqual(windowIsAttached, lifetime.MainWindow is not null);
                Assert.IsFalse(window.IsVisible, "Attaching never shows the window itself.");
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
    public void App_NeverAssignsTheMainWindowDirectly()
    {
        // Guards the root cause: only StartupVisibility may assign the lifetime's MainWindow.
        var dir = AppContext.BaseDirectory;
        string? file = null;
        for (var d = new DirectoryInfo(dir); d is not null && file is null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "src", "Printman.Desktop", "App.axaml.cs");
            if (File.Exists(candidate)) file = candidate;
        }
        Assert.IsNotNull(file, "App.axaml.cs not found.");
        StringAssert.DoesNotMatch(File.ReadAllText(file), new System.Text.RegularExpressions.Regex(@"desktop\.MainWindow\s*="));
    }
}
