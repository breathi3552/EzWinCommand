using System.Text.Json;
using EzWin.Plugin.AudioDevice;
using EzWin.PluginAbstractions.Ui;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class AudioDevicePluginTests
{
    [Fact]
    public void Describe_ContainsSetMuteCommandAndSwitchNode()
    {
        var plugin = new AudioDevicePlugin();
        var descriptor = plugin.Describe();

        // 1. Verify set_mute command exists with expected schema
        var setMuteCmd = Assert.Single(descriptor.Commands, c => c.Id == "set_mute");
        Assert.False(string.IsNullOrWhiteSpace(setMuteCmd.Title));
        Assert.Contains("isMuted", setMuteCmd.ParametersSchema);
        Assert.Contains("boolean", setMuteCmd.ParametersSchema);

        // 2. Verify UI Tree contains SwitchNode for system mute
        Assert.NotNull(descriptor.Ui?.Root);
        var root = Assert.IsType<ColumnNode>(descriptor.Ui.Root);
        var switchNode = Assert.Single(root.Children.OfType<SwitchNode>());

        Assert.Equal("isMuted", switchNode.Field);
        Assert.Equal("系统静音", switchNode.Label);
        Assert.Equal("$state.isMuted", switchNode.Value);
        Assert.Equal("set_mute", switchNode.Command);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_SetMute_ValidArg_CallsBackendAndPublishesUpdatedState(bool isMuted)
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        fakeBackend.CurrentState = fakeBackend.CurrentState with { IsMuted = !isMuted };

        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var args = JsonSerializer.Serialize(new { isMuted });
        var result = await plugin.ExecuteAsync("set_mute", args, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(isMuted, fakeBackend.LastSetMute);

        // Verify latest published state contains the updated isMuted
        var lastPublished = hostContext.PublishedStates.Last();
        var json = JsonSerializer.Serialize(lastPublished);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(isMuted, doc.RootElement.GetProperty("isMuted").GetBoolean());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"isMuted\": \"not_a_boolean\"}")]
    [InlineData("{\"isMuted\": 123}")]
    public async Task ExecuteAsync_SetMute_InvalidArgs_ReturnsFailAndDoesNotCallBackend(string? invalidArgs)
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var result = await plugin.ExecuteAsync("set_mute", invalidArgs, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(fakeBackend.LastSetMute);
    }

    [Fact]
    public async Task PublishState_WhenNoDevicesPresent_ProvidesFriendlyPlaceholders()
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        fakeBackend.CurrentState = fakeBackend.CurrentState with
        {
            OutputDevices = Array.Empty<EzWin.Plugin.AudioDevice.Internal.AudioDeviceInfo>(),
            DefaultOutputId = null,
            InputDevices = Array.Empty<EzWin.Plugin.AudioDevice.Internal.AudioDeviceInfo>(),
            DefaultInputId = null
        };

        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var state = hostContext.PublishedStates.Last();
        var json = JsonSerializer.Serialize(state);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var outputs = root.GetProperty("outputDevices");
        Assert.True(outputs.GetArrayLength() > 0, "Should have a friendly placeholder output device");
        var defaultOut = root.GetProperty("defaultOutputId").GetString();
        Assert.False(string.IsNullOrEmpty(defaultOut), "Default output id should not be empty");

        var inputs = root.GetProperty("inputDevices");
        Assert.True(inputs.GetArrayLength() > 0, "Should have a friendly placeholder input device");
        var defaultIn = root.GetProperty("defaultInputId").GetString();
        Assert.False(string.IsNullOrEmpty(defaultIn), "Default input id should not be empty");
    }
}
