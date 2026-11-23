using System.Text.Json;
using EzWin.Plugin.AudioDevice;
using EzWin.Plugin.AudioDevice.Internal;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class AudioDevicePluginTests
{
    private readonly FakeAudioDeviceBackend _backend;
    private readonly TestPluginHostContext _hostContext;
    private readonly AudioDevicePlugin _plugin;

    public AudioDevicePluginTests()
    {
        _backend = new FakeAudioDeviceBackend
        {
            Volume = 50,
            IsMuted = false,
            DefaultOutputId = "speaker-1",
            OutputDevices = new List<AudioDeviceInfo>
            {
                new("speaker-1", "扬声器 (Realtek Audio)", true),
                new("headphone-1", "耳机 (USB Audio)", false)
            },
            DefaultInputId = "mic-1",
            InputDevices = new List<AudioDeviceInfo>
            {
                new("mic-1", "麦克风 (Realtek Audio)", true)
            }
        };

        _hostContext = new TestPluginHostContext();
        _plugin = new AudioDevicePlugin(_backend);
    }

    [Fact]
    public void Describe_ExportsDeclarativeUiAndCommands_MatchingSpecification()
    {
        // 验证 Describe() 声明式 UI 与命令契约完整性
        var descriptor = _plugin.Describe();

        Assert.NotNull(descriptor);
        Assert.NotNull(descriptor.Commands);

        var commandIds = descriptor.Commands.Select(c => c.Id).ToHashSet();
        Assert.Contains("set_volume", commandIds);
        Assert.Contains("set_mute", commandIds);
        Assert.Contains("set_default_output", commandIds);
        Assert.Contains("set_default_input", commandIds);
        Assert.Contains("refresh", commandIds);

        Assert.NotNull(descriptor.Ui);
        var root = descriptor.Ui.Root as ColumnNode;
        Assert.NotNull(root);

        // 验证主音量 Slider 与系统静音 Switch 节点绑定
        var slider = root.Children.OfType<SliderNode>().FirstOrDefault(s => s.Field == "volume");
        Assert.NotNull(slider);
        Assert.Equal("$state.volume", slider.Value);
        Assert.Equal(0, slider.Min);
        Assert.Equal(100, slider.Max);
        Assert.Equal("set_volume", slider.Command);

        var muteSwitch = root.Children.OfType<SwitchNode>().FirstOrDefault(s => s.Field == "isMuted");
        Assert.NotNull(muteSwitch);
        Assert.Equal("$state.isMuted", muteSwitch.Value);
        Assert.Equal("set_mute", muteSwitch.Command);
        var selects = root.Children.OfType<SelectNode>().ToList();
        Assert.Contains(selects, s => s.Field == "endpointId" && (string?)s.Value == "$state.defaultOutputId" && s.OptionsBinding == "$state.outputDevices");
        Assert.Contains(selects, s => s.Field == "endpointId" && (string?)s.Value == "$state.defaultInputId" && s.OptionsBinding == "$state.inputDevices");
    }

    [Fact]
    public async Task InitializeAsync_PublishesInitialAudioState_WithDevicesAndVolume()
    {
        // 验证初始化时向宿主发布完整的播放/录音设备列表、默认端点、音量与静音状态
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        Assert.Single(_hostContext.PublishedStates);
        var stateElem = _hostContext.PublishedStateElements.Single();

        Assert.Equal(50, stateElem.GetProperty("volume").GetInt32());
        Assert.False(stateElem.GetProperty("isMuted").GetBoolean());
        Assert.Equal("speaker-1", stateElem.GetProperty("defaultOutputId").GetString());
        Assert.Equal("mic-1", stateElem.GetProperty("defaultInputId").GetString());

        var outputDevices = stateElem.GetProperty("outputDevices").EnumerateArray().ToList();
        Assert.Equal(2, outputDevices.Count);
        Assert.Equal("speaker-1", outputDevices[0].GetProperty("id").GetString());
        Assert.Equal("扬声器 (Realtek Audio)", outputDevices[0].GetProperty("name").GetString());
        Assert.True(outputDevices[0].GetProperty("isDefault").GetBoolean());

        var inputDevices = stateElem.GetProperty("inputDevices").EnumerateArray().ToList();
        Assert.Single(inputDevices);
        Assert.Equal("mic-1", inputDevices[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task InitializeAsync_WhenNoDevicesPresent_PublishesFriendlyPlaceholder()
    {
        // 验证当系统无任何声卡端点时，友好兜底占位选项
        _backend.OutputDevices.Clear();
        _backend.DefaultOutputId = null;
        _backend.InputDevices.Clear();
        _backend.DefaultInputId = null;

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var stateElem = _hostContext.PublishedStateElements.Single();
        Assert.Equal("none", stateElem.GetProperty("defaultOutputId").GetString());
        Assert.Equal("none", stateElem.GetProperty("defaultInputId").GetString());

        var outputDevices = stateElem.GetProperty("outputDevices").EnumerateArray().ToList();
        Assert.Single(outputDevices);
        Assert.Equal("none", outputDevices[0].GetProperty("id").GetString());
        Assert.Equal("未检测到可用音频输出设备", outputDevices[0].GetProperty("name").GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(75)]
    [InlineData(100)]
    public async Task SetVolume_WithinValidRange_CallsBackendAndPublishesNewState(int targetVolume)
    {
        // 验证 PLUG-AUDIO-01, AUDIO-01, AUDIO-02: 设置 0..100 合法主音量
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("set_volume", $"{{\"volume\": {targetVolume}}}", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains(targetVolume, _backend.SetVolumeCalls);

        var latestState = _hostContext.PublishedStateElements.Last();
        Assert.Equal(targetVolume, latestState.GetProperty("volume").GetInt32());
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(150)]
    public async Task SetVolume_OutOfRange_ReturnsValidationError_AndDoesNotCallBackend(int invalidVolume)
    {
        // 验证 PLUG-AUDIO-01: 超出 0..100 范围的音量设置必须返回参数错误，且绝不调用底层后端
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        var initialCallCount = _backend.SetVolumeCalls.Count;

        var result = await _plugin.ExecuteAsync("set_volume", $"{{\"volume\": {invalidVolume}}}", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
        Assert.Equal(initialCallCount, _backend.SetVolumeCalls.Count);
    }

    [Fact]
    public async Task SetMute_ValidBoolean_CallsBackendAndPublishesNewState()
    {
        // 验证静音切换命令
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("set_mute", "{\"isMuted\": true}", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains(true, _backend.SetMuteCalls);

        var latestState = _hostContext.PublishedStateElements.Last();
        Assert.True(latestState.GetProperty("isMuted").GetBoolean());
    }

    [Fact]
    public async Task SetMute_InvalidPayload_ReturnsError()
    {
        // 验证非法静音负载拦截
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("set_mute", "{\"isMuted\": \"not-a-bool\"}", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
    }

    [Fact]
    public async Task SetDefaultOutput_DefaultScope_SetsConsoleAndMultimediaRoles()
    {
        // 验证 PLUG-AUDIO-02, AUDIO-09, AUDIO-14: 媒体默认输出切换覆盖 Console 与 Multimedia
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("set_default_output", "{\"endpointId\": \"headphone-1\"}", CancellationToken.None);

        Assert.True(result.Success);
        var lastCall = Assert.Single(_backend.SetDefaultEndpointCalls);
        Assert.Equal("headphone-1", lastCall.EndpointId);
        Assert.Contains(AudioRole.Console, lastCall.Roles);
        Assert.Contains(AudioRole.Multimedia, lastCall.Roles);
        Assert.DoesNotContain(AudioRole.Communications, lastCall.Roles);

        var latestState = _hostContext.PublishedStateElements.Last();
        Assert.Equal("headphone-1", latestState.GetProperty("defaultOutputId").GetString());
    }

    [Fact]
    public async Task SetDefaultOutput_AllRoleScope_SetsThreeRoles()
    {
        // 验证 AUDIO-14: 电竞模式切换要求覆盖 Console / Multimedia / Communications 三种角色
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("set_default_output", "{\"endpointId\": \"headphone-1\", \"roleScope\": \"all\"}", CancellationToken.None);

        Assert.True(result.Success);
        var lastCall = Assert.Single(_backend.SetDefaultEndpointCalls);
        Assert.Equal("headphone-1", lastCall.EndpointId);
        Assert.Contains(AudioRole.Console, lastCall.Roles);
        Assert.Contains(AudioRole.Multimedia, lastCall.Roles);
        Assert.Contains(AudioRole.Communications, lastCall.Roles);
    }

    [Fact]
    public async Task SetDefaultOutput_NonExistentDevice_FailsAndPreservesOriginalDefault()
    {
        // 验证 PLUG-AUDIO-02, AUDIO-09, AUDIO-11: 不存在的端点 ID 拒绝并保留原选择
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("set_default_output", "{\"endpointId\": \"non-existent-device\"}", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("DEVICE_NOT_FOUND", result.ErrorCode);
        Assert.Empty(_backend.SetDefaultEndpointCalls);
        Assert.Equal("speaker-1", _backend.DefaultOutputId);
    }

    [Fact]
    public async Task SetDefaultInput_ValidDevice_SetsDefaultInputEndpoint()
    {
        // 验证 AUDIO-10: 独立切换输入设备
        _backend.InputDevices.Add(new AudioDeviceInfo("mic-2", "外部麦克风", false));
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("set_default_input", "{\"endpointId\": \"mic-2\"}", CancellationToken.None);

        Assert.True(result.Success);
        var lastCall = Assert.Single(_backend.SetDefaultEndpointCalls);
        Assert.Equal("mic-2", lastCall.EndpointId);
    }

    [Fact]
    public async Task SetDefaultInput_NonExistentDevice_Fails()
    {
        // 验证切换不存在的输入设备被拒绝
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("set_default_input", "{\"endpointId\": \"invalid-mic\"}", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("DEVICE_NOT_FOUND", result.ErrorCode);
    }

    [Fact]
    public async Task BackendStateChanged_PublishesUpdatedState()
    {
        // 验证 AUDIO-12: OS 音频变更时事件驱动实时推送最新状态
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        Assert.Single(_hostContext.PublishedStates);

        _backend.Volume = 88;
        _backend.IsMuted = true;
        _backend.TriggerStateChanged();

        Assert.Equal(2, _hostContext.PublishedStates.Count);
        var latestState = _hostContext.PublishedStateElements.Last();
        Assert.Equal(88, latestState.GetProperty("volume").GetInt32());
        Assert.True(latestState.GetProperty("isMuted").GetBoolean());
    }

    [Fact]
    [Trait("Conformance", "Gap")]
    public async Task BackendStateChanged_DuplicateIdenticalState_DoesNotPublishRepeatedly()
    {
        // 验证 MEDIA-16 / 原始规范：未变化或完全相同的音频状态不重复刷屏推送
        // 若生产代码缺少状态去重逻辑导致重复推送，如实暴露需求符合度差距
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        Assert.Single(_hostContext.PublishedStates);

        // 连续触发两次完全相同的状态变化事件
        _backend.TriggerStateChanged();
        _backend.TriggerStateChanged();

        // 严格期望：完全相同的状态不应导致 PublishedStates 增加
        Assert.Single(_hostContext.PublishedStates);
    }

    [Fact]
    public async Task StopAsync_UnbindsBackendStateChanged_AndDisposesBackend()
    {
        // 验证插件生命周期停止时注销事件并释放底层资源
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        await _plugin.StopAsync(CancellationToken.None);

        Assert.True(_backend.IsDisposed);

        // 停止后再触发事件不再推送
        var countBefore = _hostContext.PublishedStates.Count;
        _backend.TriggerStateChanged();
        Assert.Equal(countBefore, _hostContext.PublishedStates.Count);
    }
}
