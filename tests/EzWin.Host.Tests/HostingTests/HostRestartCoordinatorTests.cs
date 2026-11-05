using System.Diagnostics;
using EzWin.Host.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EzWin.Host.Tests.HostingTests;

public class HostRestartCoordinatorTests
{
    private class FakeHostApplicationLifetime : IHostApplicationLifetime
    {
        public bool StopApplicationCalled { get; private set; }
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
            StopApplicationCalled = true;
        }
    }

    [Fact]
    public void InitialState_IsFalseAndEmpty()
    {
        var coordinator = new HostRestartCoordinator(null, null, NullLogger<HostRestartCoordinator>.Instance, enableProcessSpawn: false);
        Assert.False(coordinator.IsRestartScheduled);
        Assert.Null(coordinator.LastRestartReason);
        Assert.Equal(0, coordinator.RestartCount);
    }

    [Fact]
    public void ScheduleRestart_UpdatesStateAndInvokesCallback()
    {
        string? callbackReason = null;
        var coordinator = new HostRestartCoordinator(
            null,
            null,
            NullLogger<HostRestartCoordinator>.Instance,
            enableProcessSpawn: false,
            onRestartScheduled: r => callbackReason = r);

        coordinator.ScheduleRestart("Test restart reason");

        Assert.True(coordinator.IsRestartScheduled);
        Assert.Equal("Test restart reason", coordinator.LastRestartReason);
        Assert.Equal(1, coordinator.RestartCount);
        Assert.Equal("Test restart reason", callbackReason);

        coordinator.ScheduleRestart("Second restart reason");
        Assert.True(coordinator.IsRestartScheduled);
        Assert.Equal("Second restart reason", coordinator.LastRestartReason);
        Assert.Equal(2, coordinator.RestartCount);
        Assert.Equal("Second restart reason", callbackReason);
    }

    [Fact]
    public async Task ScheduleRestart_WhenSpawnDisabled_DoesNotCallStopApplication()
    {
        var lifetime = new FakeHostApplicationLifetime();
        var coordinator = new HostRestartCoordinator(
            lifetime,
            null,
            NullLogger<HostRestartCoordinator>.Instance,
            enableProcessSpawn: false);

        coordinator.ScheduleRestart("No spawn in test", TimeSpan.FromMilliseconds(50));
        await Task.Delay(100);

        Assert.True(coordinator.IsRestartScheduled);
        Assert.False(lifetime.StopApplicationCalled);
    }

    [Fact]
    public async Task ScheduleRestart_WhenSpawnEnabled_CallsStopApplicationAfterDelay()
    {
        var lifetime = new FakeHostApplicationLifetime();
        var coordinator = new HostRestartCoordinator(
            lifetime,
            null,
            NullLogger<HostRestartCoordinator>.Instance,
            enableProcessSpawn: true);

        coordinator.ScheduleRestart("Spawn enabled with fake lifetime", TimeSpan.FromMilliseconds(30));
        await Task.Delay(100);

        Assert.True(coordinator.IsRestartScheduled);
        Assert.True(lifetime.StopApplicationCalled);
    }
}
