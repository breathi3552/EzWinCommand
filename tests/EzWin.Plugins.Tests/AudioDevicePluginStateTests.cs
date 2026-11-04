using System.Text.Json;
using EzWin.Plugin.AudioDevice;
using EzWin.Plugin.AudioDevice.Internal;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class AudioDevicePluginStateTests
{
    [Fact]
    public async Task InitializeAsync_PublishesInitialAudioState()
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        Assert.Single(hostContext.PublishedStates);
        var stateJson = JsonSerializer.Serialize(hostContext.PublishedStates[0]);
        using var doc = JsonDocument.Parse(stateJson);
        var root = doc.RootElement;

        Assert.Equal(65, root.GetProperty("volume").GetInt32());
        Assert.False(root.GetProperty("isMuted").GetBoolean());
        Assert.Equal("dev-out-1", root.GetProperty("defaultOutputId").GetString());
        Assert.Equal("dev-in-1", root.GetProperty("defaultInputId").GetString());

        var outputDevices = root.GetProperty("outputDevices");
        Assert.Equal(2, outputDevices.GetArrayLength());
        Assert.Equal("dev-out-1", outputDevices[0].GetProperty("id").GetString());
        Assert.Equal("Speakers", outputDevices[0].GetProperty("name").GetString());
        Assert.True(outputDevices[0].GetProperty("isDefault").GetBoolean());

        var inputDevices = root.GetProperty("inputDevices");
        Assert.Single(inputDevices.EnumerateArray());
        Assert.Equal("dev-in-1", inputDevices[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task BackendStateChanged_PublishesUpdatedState_UntilStopped()
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);

        await plugin.InitializeAsync(hostContext, CancellationToken.None);
        Assert.Single(hostContext.PublishedStates);

        // Hardware state changes (e.g. system volume turned up by user)
        fakeBackend.TriggerStateChanged(fakeBackend.CurrentState with { Volume = 80 });

        Assert.Equal(2, hostContext.PublishedStates.Count);
        var stateJson = JsonSerializer.Serialize(hostContext.PublishedStates[1]);
        using var doc = JsonDocument.Parse(stateJson);
        Assert.Equal(80, doc.RootElement.GetProperty("volume").GetInt32());

        // Stop plugin
        await plugin.StopAsync(CancellationToken.None);
        Assert.True(fakeBackend.IsDisposed);

        // Subsequent changes should not publish to stopped host context
        fakeBackend.TriggerStateChanged(fakeBackend.CurrentState with { Volume = 90 });
        Assert.Equal(2, hostContext.PublishedStates.Count);
    }
}
