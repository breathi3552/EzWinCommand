using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.Plugin.AudioDevice;
using EzWin.Plugin.AudioDevice.Internal;
using EzWin.PluginAbstractions;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class AudioDevicePluginTests
{
    private readonly TestPluginHostContext _host = new();
    private readonly FakeAudioDeviceBackend _windows = new()
    {
        DefaultOutputId = "desk",
        DefaultInputId = "built-in",
        OutputDevices = [new("desk", "Speakers", true), new("usb", "Headphones", false)],
        InputDevices = [new("built-in", "Internal mic", true), new("mic", "USB mic", false)]
    };

    [Fact]
    public async Task WireContract_DynamicSelect()
    {
        var sample = Wire.Read("DynamicSelect");
        var plugin = await StartAsync();
        var descriptor = plugin.Describe();
        Wire.AssertIncludes(JsonSerializer.SerializeToNode(descriptor.Ui)!, sample["plugin"]!["ui"]!);
        Assert.Equal("ezwin.audio-device", (string?)sample["plugin"]!["id"]);
        Wire.AssertIncludes(JsonSerializer.SerializeToNode(_host.State)!, sample["initial"]!);
        foreach (var change in sample["changes"]!.AsArray())
        {
            var request = change!["request"]!;
            Assert.Equal("POST", (string?)request["method"]);
            var command = Assert.Single(descriptor.Commands, c =>
                $"/api/v3/commands/ezwin.audio-device/{c.Id}" == (string?)request["path"]);
            Assert.True(Json.Schema.JsonSchema.FromText(command.ParametersSchema!).Evaluate(request["body"]).IsValid);
            var result = await plugin.ExecuteAsync(command.Id, request["body"]!.ToJsonString(), default);
            Assert.True(result.Success, result.Message);
            Wire.AssertIncludes(JsonSerializer.SerializeToNode(_host.State)!, change["confirmed"]!);
        }
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("100", 100)]
    [InlineData("57", 57)]
    [InlineData("-1", null)]
    [InlineData("101", null)]
    [InlineData("12.5", null)]
    public async Task Volume_accepts_only_integers_from_zero_to_one_hundred(string input, int? volume)
    {
        if (volume == 57) _windows.ConfirmedVolume = 56;
        var plugin = await StartAsync();

        var result = await plugin.ExecuteAsync("set_volume", $$"""{"volume":{{input}}}""", default);

        if (volume is { } value)
        {
            Assert.True(result.Success);
            Assert.Equal(new VolumeRequest(value), Assert.Single(_windows.Requests));
        }
        else
        {
            Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
            Assert.Empty(_windows.Requests);
        }
        Assert.Equal(_windows.ConfirmedVolume ?? volume ?? 50, _host.State.GetProperty("volume").GetInt32());
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("\"true\"", false)]
    public async Task Mute_requires_a_boolean_before_touching_Windows(string input, bool accepted)
    {
        var plugin = await StartAsync();

        var result = await plugin.ExecuteAsync("set_mute", $$"""{"isMuted":{{input}}}""", default);

        if (accepted)
        {
            Assert.True(result.Success);
            Assert.Equal(new MuteRequest(true), Assert.Single(_windows.Requests));
        }
        else
        {
            Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
            Assert.Empty(_windows.Requests);
        }
        Assert.Equal(accepted, _host.State.GetProperty("isMuted").GetBoolean());
    }

    [Theory]
    [InlineData("output", "usb", true, null, "usb", "built-in")]
    [InlineData("input", "mic", true, null, "desk", "mic")]
    [InlineData("output", "mic", true, "DEVICE_NOT_FOUND", "desk", "built-in")]
    [InlineData("input", "usb", true, "DEVICE_NOT_FOUND", "desk", "built-in")]
    [InlineData("output", "Headphones", true, "DEVICE_NOT_FOUND", "desk", "built-in")]
    [InlineData("output", "none", true, "DEVICE_NOT_FOUND", "desk", "built-in")]
    [InlineData("input", "missing", true, "DEVICE_NOT_FOUND", "desk", "built-in")]
    [InlineData("output", "usb", false, "AUDIO_OPERATION_FAILED", "desk", "built-in")]
    public async Task Default_device_selection_requires_a_matching_endpoint_and_Windows_confirmation(
        string direction, string endpointId, bool windowsConfirms, string? error, string output, string input)
    {
        _windows.AcceptDefaultEndpointChanges = windowsConfirms;
        var plugin = await StartAsync();

        var result = await plugin.ExecuteAsync($"set_default_{direction}", JsonSerializer.Serialize(new { endpointId }), default);

        Assert.Equal(error, result.ErrorCode);
        if (error == "DEVICE_NOT_FOUND") Assert.Empty(_windows.Requests);
        else
        {
            var change = Assert.IsType<AudioEndpointRequest>(Assert.Single(_windows.Requests));
            Assert.Equal(endpointId, change.EndpointId);
            Assert.Equal([AudioRole.Console, AudioRole.Multimedia], change.Roles.Order());
        }
        Assert.Equal(output, _host.State.GetProperty("defaultOutputId").GetString());
        Assert.Equal(input, _host.State.GetProperty("defaultInputId").GetString());
    }

    [Fact]
    public async Task Only_changed_Windows_audio_state_is_published_while_the_plugin_is_running()
    {
        var plugin = await StartAsync();
        Assert.Equal((50, "desk", "built-in"), PublishedAudio());
        var baseline = _host.PublicationCount;

        _windows.Volume = 88;
        _windows.DefaultInputId = "mic";
        _windows.NotifyChange();
        Assert.Equal((88, "desk", "mic"), PublishedAudio());

        _windows.NotifyChange();
        Assert.Equal(baseline + 1, _host.PublicationCount);

        await plugin.StopAsync(default);
        _windows.Volume = 63;
        _windows.NotifyChange();
        Assert.True(_windows.IsDisposed);
        Assert.Equal((88, "desk", "mic"), PublishedAudio());
    }

    private (int, string?, string?) PublishedAudio() => (_host.State.GetProperty("volume").GetInt32(),
        _host.State.GetProperty("defaultOutputId").GetString(), _host.State.GetProperty("defaultInputId").GetString());

    private async Task<IPlugin> StartAsync()
    {
        IPlugin plugin = new AudioDevicePlugin(_windows);
        await plugin.InitializeAsync(_host, default);
        return plugin;
    }
}
