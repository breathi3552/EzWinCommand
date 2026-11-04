using System.Text.Json;
using EzWin.Plugin.AudioDevice;
using EzWin.Plugin.AudioDevice.Internal;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class AudioDevicePluginCommandTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(100)]
    public async Task SetVolume_WithValidRange_UpdatesBackendAndPublishesState(int targetVolume)
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var args = JsonSerializer.Serialize(new { volume = targetVolume });
        var result = await plugin.ExecuteAsync("set_volume", args, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(targetVolume, fakeBackend.LastSetVolume);

        // Verify latest published state contains the new volume
        var lastPublished = hostContext.PublishedStates.Last();
        var json = JsonSerializer.Serialize(lastPublished);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(targetVolume, doc.RootElement.GetProperty("volume").GetInt32());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(150)]
    public async Task SetVolume_OutOfRange_ReturnsFailAndDoesNotCallBackend(int invalidVolume)
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var args = JsonSerializer.Serialize(new { volume = invalidVolume });
        var result = await plugin.ExecuteAsync("set_volume", args, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(fakeBackend.LastSetVolume);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"volume\": \"not_a_number\"}")]
    public async Task SetVolume_InvalidArgs_ReturnsFail(string? invalidArgs)
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var result = await plugin.ExecuteAsync("set_volume", invalidArgs, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(fakeBackend.LastSetVolume);
    }

    [Fact]
    public async Task SetDefaultOutput_ValidEndpoint_DefaultRoles_CallsBackendWithConsoleAndMultimedia()
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var args = JsonSerializer.Serialize(new { endpointId = "dev-out-2" });
        var result = await plugin.ExecuteAsync("set_default_output", args, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(fakeBackend.LastSetDefaultEndpoint);
        Assert.Equal("dev-out-2", fakeBackend.LastSetDefaultEndpoint.Value.EndpointId);
        
        var roles = fakeBackend.LastSetDefaultEndpoint.Value.Roles;
        Assert.Equal(2, roles.Length);
        Assert.Contains(AudioRole.Console, roles);
        Assert.Contains(AudioRole.Multimedia, roles);
        Assert.DoesNotContain(AudioRole.Communications, roles);

        // Verify latest published state
        var lastPublished = hostContext.PublishedStates.Last();
        var json = JsonSerializer.Serialize(lastPublished);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("dev-out-2", doc.RootElement.GetProperty("defaultOutputId").GetString());
    }

    [Fact]
    public async Task SetDefaultOutput_ValidEndpoint_AllRoles_CallsBackendWithAllThreeRoles()
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var args = JsonSerializer.Serialize(new { endpointId = "dev-out-2", roleScope = "all" });
        var result = await plugin.ExecuteAsync("set_default_output", args, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(fakeBackend.LastSetDefaultEndpoint);
        Assert.Equal("dev-out-2", fakeBackend.LastSetDefaultEndpoint.Value.EndpointId);

        var roles = fakeBackend.LastSetDefaultEndpoint.Value.Roles;
        Assert.Equal(3, roles.Length);
        Assert.Contains(AudioRole.Console, roles);
        Assert.Contains(AudioRole.Multimedia, roles);
        Assert.Contains(AudioRole.Communications, roles);
    }

    [Fact]
    public async Task SetDefaultOutput_NonExistentEndpoint_ReturnsFailAndDoesNotCallBackend()
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var args = JsonSerializer.Serialize(new { endpointId = "non-existent-device" });
        var result = await plugin.ExecuteAsync("set_default_output", args, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(fakeBackend.LastSetDefaultEndpoint);
    }

    [Fact]
    public async Task SetDefaultOutput_InputDeviceEndpoint_ReturnsFailAndDoesNotCallBackend()
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        // dev-in-1 is an input device, not an output device
        var args = JsonSerializer.Serialize(new { endpointId = "dev-in-1" });
        var result = await plugin.ExecuteAsync("set_default_output", args, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(fakeBackend.LastSetDefaultEndpoint);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"endpointId\": \"\"}")]
    public async Task SetDefaultOutput_MissingOrEmptyEndpointId_ReturnsFail(string? invalidArgs)
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var result = await plugin.ExecuteAsync("set_default_output", invalidArgs, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(fakeBackend.LastSetDefaultEndpoint);
    }

    [Fact]
    public async Task SetDefaultInput_ValidEndpoint_CallsBackendAndPublishesState()
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var args = JsonSerializer.Serialize(new { endpointId = "dev-in-1" });
        var result = await plugin.ExecuteAsync("set_default_input", args, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(fakeBackend.LastSetDefaultEndpoint);
        Assert.Equal("dev-in-1", fakeBackend.LastSetDefaultEndpoint.Value.EndpointId);

        // Verify latest published state
        var lastPublished = hostContext.PublishedStates.Last();
        var json = JsonSerializer.Serialize(lastPublished);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("dev-in-1", doc.RootElement.GetProperty("defaultInputId").GetString());
    }

    [Fact]
    public async Task SetDefaultInput_NonExistentEndpoint_ReturnsFailAndDoesNotCallBackend()
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var args = JsonSerializer.Serialize(new { endpointId = "non-existent-device" });
        var result = await plugin.ExecuteAsync("set_default_input", args, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(fakeBackend.LastSetDefaultEndpoint);
    }

    [Fact]
    public async Task SetDefaultInput_OutputDeviceEndpoint_ReturnsFailAndDoesNotCallBackend()
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        // dev-out-1 is an output device, not an input device
        var args = JsonSerializer.Serialize(new { endpointId = "dev-out-1" });
        var result = await plugin.ExecuteAsync("set_default_input", args, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(fakeBackend.LastSetDefaultEndpoint);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"endpointId\": \"\"}")]
    public async Task SetDefaultInput_MissingOrEmptyEndpointId_ReturnsFail(string? invalidArgs)
    {
        var fakeBackend = new FakeAudioDeviceBackend();
        var hostContext = new TestPluginHostContext();
        var plugin = new AudioDevicePlugin(fakeBackend);
        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var result = await plugin.ExecuteAsync("set_default_input", invalidArgs, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(fakeBackend.LastSetDefaultEndpoint);
    }
}
