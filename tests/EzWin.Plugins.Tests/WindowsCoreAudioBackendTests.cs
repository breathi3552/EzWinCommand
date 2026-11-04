using System.Runtime.Versioning;
using EzWin.Plugin.AudioDevice.Internal;
using Xunit;

namespace EzWin.Plugins.Tests;

[SupportedOSPlatform("windows")]
public class WindowsCoreAudioBackendTests
{
    [Fact]
    public void Backend_InitializationAndDispose_DoesNotThrow()
    {
        using var backend = new WindowsCoreAudioBackend();
        var state = backend.GetCurrentState();

        Assert.NotNull(state);
        Assert.InRange(state.Volume, 0, 100);
        Assert.NotNull(state.OutputDevices);
        Assert.NotNull(state.InputDevices);

        backend.Dispose();
        // Multiple disposes should be idempotent
        backend.Dispose();
    }
}
