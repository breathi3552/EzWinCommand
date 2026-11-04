using EzWin.Host.Hosting;
using Xunit;

namespace EzWin.Host.Tests.HostingTests;

public class SingleInstanceGuardTests
{
    [Fact]
    public void TryAcquire_ReturnsTrue_ForFirstInstance()
    {
        var mutexName = "EzWinCommand_TestMutex_" + Guid.NewGuid().ToString("N");
        using var guard = new SingleInstanceGuard(mutexName);

        var acquired = guard.TryAcquire();

        Assert.True(acquired);
        Assert.True(guard.IsAcquired);
    }

    [Fact]
    public async Task TryAcquire_ReturnsFalse_WhenAlreadyAcquired()
    {
        var mutexName = "EzWinCommand_TestMutex_" + Guid.NewGuid().ToString("N");
        using var guard1 = new SingleInstanceGuard(mutexName);
        using var guard2 = new SingleInstanceGuard(mutexName);

        var acquired1 = guard1.TryAcquire();
        var acquired2 = await Task.Run(() => guard2.TryAcquire());

        Assert.True(acquired1);
        Assert.False(acquired2);
    }

    [Fact]
    public async Task Release_AllowsAnotherInstanceToAcquire()
    {
        var mutexName = "EzWinCommand_TestMutex_" + Guid.NewGuid().ToString("N");
        using var guard1 = new SingleInstanceGuard(mutexName);
        using var guard2 = new SingleInstanceGuard(mutexName);

        Assert.True(guard1.TryAcquire());
        Assert.False(await Task.Run(() => guard2.TryAcquire()));

        guard1.Release();
        Assert.False(guard1.IsAcquired);

        Assert.True(await Task.Run(() => guard2.TryAcquire()));
        Assert.True(guard2.IsAcquired);
    }
}
