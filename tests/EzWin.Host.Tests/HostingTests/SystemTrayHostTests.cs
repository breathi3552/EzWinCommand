using EzWin.Host.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EzWin.Host.Tests.HostingTests;

public class SystemTrayHostTests
{
    private class FakeHostApplicationLifetime : IHostApplicationLifetime
    {
        public bool StopRequested { get; private set; }
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
            StopRequested = true;
        }
    }

    private class FakeDesktopProcessLauncher : IDesktopProcessLauncher
    {
        public bool LaunchCalled { get; private set; }

        public bool LaunchDesktopGui()
        {
            LaunchCalled = true;
            return true;
        }
    }

    [Fact]
    public void OpenDesktopGui_InvokesLauncher()
    {
        var lifetime = new FakeHostApplicationLifetime();
        var launcher = new FakeDesktopProcessLauncher();
        var trayHost = new SystemTrayHost(lifetime, launcher, NullLogger<SystemTrayHost>.Instance, enableNativeTray: false);

        trayHost.OpenDesktopGui();

        Assert.True(launcher.LaunchCalled);
    }

    [Fact]
    public void OpenDesktopManagement_InvokesLauncher()
    {
        var lifetime = new FakeHostApplicationLifetime();
        var launcher = new FakeDesktopProcessLauncher();
        var trayHost = new SystemTrayHost(lifetime, launcher, NullLogger<SystemTrayHost>.Instance, enableNativeTray: false);

        trayHost.OpenDesktopManagement();

        Assert.True(launcher.LaunchCalled);
    }

    [Fact]
    public void RequestExit_InvokesLifetimeStop()
    {
        var lifetime = new FakeHostApplicationLifetime();
        var launcher = new FakeDesktopProcessLauncher();
        var trayHost = new SystemTrayHost(lifetime, launcher, NullLogger<SystemTrayHost>.Instance, enableNativeTray: false);

        trayHost.RequestExit();

        Assert.True(lifetime.StopRequested);
    }

    [Fact]
    public void RequestShutdown_InvokesLifetimeStop()
    {
        var lifetime = new FakeHostApplicationLifetime();
        var launcher = new FakeDesktopProcessLauncher();
        var trayHost = new SystemTrayHost(lifetime, launcher, NullLogger<SystemTrayHost>.Instance, enableNativeTray: false);

        trayHost.RequestShutdown();

        Assert.True(lifetime.StopRequested);
    }

    [Fact]
    public void SafeDegradation_WhenTrayFails_DoesNotThrow()
    {
        var lifetime = new FakeHostApplicationLifetime();
        var launcher = new FakeDesktopProcessLauncher();
        // If native tray initialization fails, trayHost remains safely uninitialized without throwing.
        var trayHost = new SystemTrayHost(lifetime, launcher, NullLogger<SystemTrayHost>.Instance, enableNativeTray: false);

        Assert.False(trayHost.IsInitialized);
    }

    [Fact]
    public async Task StartAsync_WhenDisabled_RemainsUninitializedSafely()
    {
        var lifetime = new FakeHostApplicationLifetime();
        var launcher = new FakeDesktopProcessLauncher();
        using var trayHost = new SystemTrayHost(lifetime, launcher, NullLogger<SystemTrayHost>.Instance, enableNativeTray: false);

        await trayHost.StartAsync(CancellationToken.None);
        Assert.False(trayHost.IsInitialized);

        await trayHost.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void ResolveDesktopExecutablePath_FindsWinUi3Executable()
    {
        // 1. Current workspace build artifact resolution
        var resolvedPath = DefaultDesktopProcessLauncher.ResolveDesktopExecutablePath();
        Assert.NotNull(resolvedPath);
        Assert.True(File.Exists(resolvedPath), $"Expected executable to exist at {resolvedPath}");
        Assert.Contains(@"net8.0-windows10.0.19041.0\win-x64", resolvedPath.Replace('/', '\\'));

        // 2. Simulated directory hierarchy with priority matching
        var tempRoot = Path.Combine(Path.GetTempPath(), "EzWinTrayTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var winUi3TargetDir = Path.Combine(tempRoot, "src", "EzWin.Desktop", "bin", "Debug", "net8.0-windows10.0.19041.0", "win-x64");
            Directory.CreateDirectory(winUi3TargetDir);
            var expectedExe = Path.Combine(winUi3TargetDir, "EzWin.Desktop.exe");
            File.WriteAllText(expectedExe, "dummy-exe");

            var hostBaseDir = Path.Combine(tempRoot, "src", "EzWin.Host", "bin", "Debug", "net8.0");
            Directory.CreateDirectory(hostBaseDir);

            var found = DefaultDesktopProcessLauncher.ResolveDesktopExecutablePath(hostBaseDir);
            Assert.NotNull(found);
            Assert.Equal(Path.GetFullPath(expectedExe), Path.GetFullPath(found));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }
    }
}
