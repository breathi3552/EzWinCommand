using EzWin.Desktop.Hosting;
using Xunit;

namespace EzWin.Desktop.Tests;

public class HostProcessSupervisorTests
{
    private class FakeHostProbe : IHostProbe
    {
        public int CallCount { get; private set; }
        public Func<int, bool> ResultSequence { get; set; } = _ => true;

        public Task<bool> IsHostOnlineAsync(string baseAddress, CancellationToken ct = default)
        {
            CallCount++;
            return Task.FromResult(ResultSequence(CallCount));
        }
    }

    private class FakeHostProcessStarter : IHostProcessStarter
    {
        public bool StartCalled { get; private set; }
        public bool ReturnValue { get; set; } = true;

        public bool StartHostProcess(string? customHostPath = null)
        {
            StartCalled = true;
            return ReturnValue;
        }
    }

    [Fact]
    public async Task EnsureHostRunningAsync_WhenAlreadyOnline_DoesNotStartProcess()
    {
        var probe = new FakeHostProbe { ResultSequence = _ => true };
        var starter = new FakeHostProcessStarter();
        var supervisor = new HostProcessSupervisor(probe, starter);

        await supervisor.EnsureHostRunningAsync("http://127.0.0.1:8080");

        Assert.Equal(1, probe.CallCount);
        Assert.False(starter.StartCalled);
    }

    [Fact]
    public async Task EnsureHostRunningAsync_WhenOfflineInitially_StartsProcessAndPollsUntilOnline()
    {
        var probe = new FakeHostProbe
        {
            // Call 1: offline, Call 2: online
            ResultSequence = count => count >= 2
        };
        var starter = new FakeHostProcessStarter();
        var supervisor = new HostProcessSupervisor(probe, starter, pollInterval: TimeSpan.FromMilliseconds(10));

        await supervisor.EnsureHostRunningAsync("http://127.0.0.1:8080", timeout: TimeSpan.FromSeconds(2));

        Assert.True(starter.StartCalled);
        Assert.True(probe.CallCount >= 2);
    }

    [Fact]
    public async Task EnsureHostRunningAsync_WhenNeverComesOnline_ThrowsTimeoutException()
    {
        var probe = new FakeHostProbe { ResultSequence = _ => false };
        var starter = new FakeHostProcessStarter();
        var supervisor = new HostProcessSupervisor(probe, starter, pollInterval: TimeSpan.FromMilliseconds(10));

        await Assert.ThrowsAsync<TimeoutException>(async () =>
        {
            await supervisor.EnsureHostRunningAsync("http://127.0.0.1:8080", timeout: TimeSpan.FromMilliseconds(50));
        });

        Assert.True(starter.StartCalled);
    }
}
