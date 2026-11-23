using System.Text.Json;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Renderer;
using EzWin.Desktop.Tests.Fakes;
using EzWin.Desktop.ViewModels;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Desktop.Tests;

/// <summary>
/// 契约测试集 1：声明式 UI 渲染引擎与交互契约 (D-003, DESK-03~06, RISK-03, RISK-05)
/// </summary>
public class DeclarativeUiAndInteractionContractsTests
{
    private readonly DeclarativeUiEngine _engine = new();

    [Fact]
    public void AllElevenStandardComponents_ParsingAndStateBinding_RendersExpectedElementModels()
    {
        // Arrange
        var root = new ColumnNode
        {
            Id = "col-root",
            Children = new List<UiNode>
            {
                new SectionNode
                {
                    Id = "sec-1",
                    Title = "媒体设置",
                    Collapsible = true,
                    Collapsed = false,
                    Children = new List<UiNode>
                    {
                        new RowNode
                        {
                            Id = "row-1",
                            Children = new List<UiNode>
                            {
                                new TextNode { Id = "txt-title", Value = "$state.trackTitle", Variant = "title" },
                                new TextNode { Id = "txt-badge", Value = "$state.statusBadge", Variant = "badge" },
                                new ImageNode { Id = "img-cover", Source = "$state.coverHash", Icon = "music", Size = "md" },
                                new ProgressNode { Id = "prog-pos", Value = "$state.position", Max = 100, Label = "播放进度" }
                            }
                        }
                    }
                },
                new ButtonNode { Id = "btn-play", Label = "播放", Icon = "$state.playPauseIcon", Command = "play_pause" },
                new SwitchNode { Id = "sw-mute", Label = "静音", Field = "mute", Command = "set_mute", Value = "$state.isMuted" },
                new SelectNode { Id = "sel-dev", Label = "输出设备", Field = "endpointId", Command = "set_output", OptionsBinding = "$state.devices", Value = "$state.currentDev" },
                new SliderNode { Id = "sld-vol", Label = "主音量", Field = "volume", Command = "set_volume", Min = 0, Max = 100, Step = 1, Unit = "%", Value = "$state.volume" },
                new InputNode { Id = "inp-room", Label = "YY 房间号", Field = "roomId", Command = "join_room", DefaultValue = "$state.savedRoom", InputType = "number" }
            }
        };

        var initialState = JsonDocument.Parse("""
        {
            "trackTitle": "夜曲",
            "statusBadge": "Playing",
            "coverHash": "abc123hash",
            "position": 45.5,
            "playPauseIcon": "pause",
            "isMuted": false,
            "devices": [
                { "id": "dev-1", "name": "扬声器" },
                { "id": "dev-2", "name": "耳机" }
            ],
            "currentDev": "dev-2",
            "volume": 72,
            "savedRoom": "87362133"
        }
        """).RootElement;

        CommandExecuteHandler mockExecutor = (_, _, _) => Task.FromResult(CommandResult.Ok());

        // Act
        var rootModel = _engine.BuildElement(root, "ezwin.media-playback", initialState, mockExecutor, "http://127.0.0.1:8080");

        // Assert - Structural model hierarchy
        Assert.IsType<ColumnElementModel>(rootModel);
        var col = (ColumnElementModel)rootModel;

        var section = col.FindDescendant<SectionElementModel>(s => s.Id == "sec-1");
        Assert.NotNull(section);
        Assert.True(section!.Collapsible);
        Assert.False(section.IsCollapsed);
        Assert.Equal("媒体设置", section.Title);

        var titleText = col.FindDescendant<TextElementModel>(t => t.Id == "txt-title");
        Assert.NotNull(titleText);
        Assert.Equal("夜曲", titleText!.ResolvedText);
        Assert.Equal("title", titleText.Variant);

        var badgeText = col.FindDescendant<TextElementModel>(t => t.Id == "txt-badge");
        Assert.NotNull(badgeText);
        Assert.Equal("Playing", badgeText!.ResolvedText);
        Assert.Equal("badge", badgeText.Variant);

        var image = col.FindDescendant<ImageElementModel>(i => i.Id == "img-cover");
        Assert.NotNull(image);
        Assert.Equal("http://127.0.0.1:8080/api/v3/resources/abc123hash", image!.ResolvedSource);
        Assert.True(image.HasValidImageUri);

        var progress = col.FindDescendant<ProgressElementModel>(p => p.Id == "prog-pos");
        Assert.NotNull(progress);
        Assert.Equal(45.5, progress!.ResolvedValue);
        Assert.Equal("45.5 / 100", progress.FormattedProgressText);

        var button = col.FindDescendant<ButtonElementModel>(b => b.Id == "btn-play");
        Assert.NotNull(button);
        Assert.Equal("pause", button!.ResolvedIcon);
        Assert.Contains(SemanticIconMapper.FormatSymbol("pause")!, button.DisplayContent);

        var sw = col.FindDescendant<SwitchElementModel>(s => s.Id == "sw-mute");
        Assert.NotNull(sw);
        Assert.False(sw!.IsChecked);

        var select = col.FindDescendant<SelectElementModel>(s => s.Id == "sel-dev");
        Assert.NotNull(select);
        Assert.Equal("dev-2", select!.SelectedValue);
        Assert.Equal(2, select.Options.Count);
        Assert.Equal("扬声器", select.Options[0].Label);
        Assert.Equal("耳机", select.Options[1].Label);

        var slider = col.FindDescendant<SliderElementModel>(s => s.Id == "sld-vol");
        Assert.NotNull(slider);
        Assert.Equal(72, slider!.CurrentValue);
        Assert.Equal("72%", slider.FormattedValueText);

        var input = col.FindDescendant<InputElementModel>(i => i.Id == "inp-room");
        Assert.NotNull(input);
        Assert.Equal("87362133", input!.CurrentText);
    }

    [Fact]
    public void Button_DynamicStateIconBinding_SwitchesIconDynamically()
    {
        // [重点拷问 RISK-05]: 按钮 icon 属性随 $state.playPauseIcon 在 "play" 与 "pause" 之间动态切换
        // Arrange
        var btnNode = new ButtonNode
        {
            Id = "btn-toggle",
            Icon = "$state.playPauseIcon",
            Command = "play_pause"
        };

        var statePlay = JsonDocument.Parse("""{ "playPauseIcon": "play" }""").RootElement;
        var statePause = JsonDocument.Parse("""{ "playPauseIcon": "pause" }""").RootElement;

        CommandExecuteHandler executor = (_, _, _) => Task.FromResult(CommandResult.Ok());

        // Act & Assert 1: 初始为播放状态
        var btnModel = (ButtonElementModel)_engine.BuildElement(btnNode, "ezwin.media-playback", statePlay, executor);
        Assert.Equal("play", btnModel.ResolvedIcon);
        Assert.Equal(SemanticIconMapper.FormatSymbol("play"), btnModel.DisplayContent);

        // Act & Assert 2: SSE 状态流更新为暂停状态
        btnModel.UpdateState(statePause);
        Assert.Equal("pause", btnModel.ResolvedIcon);
        Assert.Equal(SemanticIconMapper.FormatSymbol("pause"), btnModel.DisplayContent);
    }

    [Fact]
    public void Slider_FormattedValueText_IncludesLabelAndFormattedUnit()
    {
        // DESK-05: 滑块展示标签与 "{Value}{Unit}" 格式化文本
        var sliderNode = new SliderNode
        {
            Id = "sld-1",
            Label = "主音量",
            Unit = "%",
            Min = 0,
            Max = 100,
            Step = 1,
            Value = 65
        };

        var emptyState = JsonDocument.Parse("{}").RootElement;
        var sliderModel = (SliderElementModel)_engine.BuildElement(sliderNode, "ezwin.audio-device", emptyState, (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal("主音量", sliderModel.Label);
        Assert.Equal("%", sliderModel.Unit);
        Assert.Equal("65%", sliderModel.FormattedValueText);
        Assert.True(sliderModel.IsIntegerStep);
    }

    [Fact]
    public void Image_ResourceResolution_PresentsFullResourceUrlAndFallbackPlaceholder()
    {
        // RISK-05: Image 有封面时拼接完整 URL，无封面时优雅降级为占位图标
        var imgNode = new ImageNode
        {
            Id = "img-1",
            Source = "$state.coverHash",
            Icon = "music"
        };

        var stateWithCover = JsonDocument.Parse("""{ "coverHash": "hash_999" }""").RootElement;
        var stateWithoutCover = JsonDocument.Parse("""{ "coverHash": null }""").RootElement;

        var imgModel = (ImageElementModel)_engine.BuildElement(imgNode, "ezwin.media-playback", stateWithCover, (_, _, _) => Task.FromResult(CommandResult.Ok()), "http://192.168.1.50:8080");

        // 有封面：拼接完整资源 URL
        Assert.Equal("http://192.168.1.50:8080/api/v3/resources/hash_999", imgModel.ResolvedSource);
        Assert.True(imgModel.HasValidImageUri);

        // 无封面：降级为占位符
        imgModel.UpdateState(stateWithoutCover, "http://192.168.1.50:8080");
        Assert.Null(imgModel.ResolvedSource);
        Assert.False(imgModel.HasValidImageUri);
        Assert.Equal(SemanticIconMapper.FormatSymbol("music"), imgModel.PlaceholderSymbol);
    }

    [Fact]
    public void ConditionExpressions_VisibleWhenAndEnabledWhen_FullSyntaxEvaluation()
    {
        // 严格根据 D-003 规范拷问条件表达式语法：相等、不等、布尔取反、空值判断
        // 桌面端当前未实现条件表达式解析引擎（解析器将表达式误当普通路径处理返回 null/原文），此用例严格如实暴露差距
        var state = JsonDocument.Parse("""
        {
            "status": "Playing",
            "volume": 80,
            "muted": false,
            "coverHash": "abc"
        }
        """).RootElement;

        // 1. 相等比较 ==
        var equalVal = StatePathResolver.ResolveValue("$state.status == 'Playing'", state);
        Assert.True(equalVal is bool b1 && b1, "D-003 规范要求 $state.status == 'Playing' 求值为布尔 true");

        // 2. 不等比较 !=
        var notEqualVal = StatePathResolver.ResolveValue("$state.volume != 0", state);
        Assert.True(notEqualVal is bool b2 && b2, "D-003 规范要求 $state.volume != 0 求值为布尔 true");

        // 3. 布尔取反 !
        var negateVal = StatePathResolver.ResolveValue("!$state.muted", state);
        Assert.True(negateVal is bool b3 && b3, "D-003 规范要求 !$state.muted 求值为布尔 true");

        // 4. 空值判断 != null
        var notNullVal = StatePathResolver.ResolveValue("$state.coverHash != null", state);
        Assert.True(notNullVal is bool b4 && b4, "D-003 规范要求 $state.coverHash != null 求值为布尔 true");
    }

    [Fact]
    public async Task Slider_DragCoalesce_IntegerStepParameterAndRollbackOnFailure()
    {
        // AUDIO-01 ~ AUDIO-06 / D-003: 滑块整数 step 输出严格整数 JSON 参数，命令失败自动回滚
        var recordedPayloads = new List<object?>();
        bool commandShouldFail = false;

        CommandExecuteHandler executor = (_, _, args) =>
        {
            recordedPayloads.Add(args);
            return Task.FromResult(commandShouldFail
                ? CommandResult.Fail("AUDIO_BUSY", "音频设备繁忙")
                : CommandResult.Ok());
        };

        var sliderNode = new SliderNode
        {
            Id = "sld-test",
            Field = "volume",
            Command = "set_volume",
            Min = 0,
            Max = 100,
            Step = 1,
            Value = 50
        };

        var sliderModel = (SliderElementModel)_engine.BuildElement(sliderNode, "ezwin.audio-device", JsonDocument.Parse("{}").RootElement, executor);
        Assert.Equal(50, sliderModel.CurrentValue);
        Assert.Equal(50, sliderModel.AuthoritativeValue);

        // 成功调节：step=1 发出严格 int 参数
        var res1 = await sliderModel.OnDragEndAsync(75.0);
        Assert.NotNull(res1);
        Assert.True(res1!.Success);
        Assert.Equal(75, sliderModel.CurrentValue);

        var lastPayload = recordedPayloads.Last() as Dictionary<string, object?>;
        Assert.NotNull(lastPayload);
        Assert.True(lastPayload!.ContainsKey("volume"));
        Assert.IsType<int>(lastPayload["volume"]);
        Assert.Equal(75, (int)lastPayload["volume"]!);

        // 失败调节：回滚到原权威值 (AuthoritativeValue = 50)
        commandShouldFail = true;
        var res2 = await sliderModel.OnDragEndAsync(90.0);
        Assert.NotNull(res2);
        Assert.False(res2!.Success);
        Assert.Equal(50, sliderModel.CurrentValue); // 回滚到 50
    }

    [Fact]
    public async Task Switch_OptimisticUpdate_RollsBackOnCommandFailure()
    {
        // D-003: Switch 乐观更新后若失败或网络异常，视觉模型回滚到原值
        bool shouldFail = false;
        CommandExecuteHandler executor = (_, _, _) =>
        {
            if (shouldFail) throw new HttpRequestException("Network failure");
            return Task.FromResult(CommandResult.Ok());
        };

        var swNode = new SwitchNode
        {
            Id = "sw-1",
            Field = "mute",
            Command = "set_mute",
            Value = false
        };

        var swModel = (SwitchElementModel)_engine.BuildElement(swNode, "ezwin.audio-device", JsonDocument.Parse("{}").RootElement, executor);
        Assert.False(swModel.IsChecked);

        // 成功切换
        await swModel.ToggleAsync(true);
        Assert.True(swModel.IsChecked);

        // 异常失败切换：乐观更新为 false 后捕获异常回滚为 true
        shouldFail = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => swModel.ToggleAsync(false));
        Assert.True(swModel.IsChecked); // 成功回滚到 true
    }

    [Fact]
    public async Task Select_OptimisticUpdate_RollsBackOnCommandFailure()
    {
        // D-003: Select 乐观更新后若服务端返回失败，视觉模型回滚到原值
        bool shouldFail = false;
        CommandExecuteHandler executor = (_, _, _) => Task.FromResult(shouldFail
            ? CommandResult.Fail("DEVICE_NOT_FOUND", "设备不存在")
            : CommandResult.Ok());

        var selNode = new SelectNode
        {
            Id = "sel-1",
            Field = "endpointId",
            Command = "set_default_output",
            Value = "$state.activeDevice",
            Options = new List<SelectOption>
            {
                new() { Value = "dev-1", Label = "扬声器" },
                new() { Value = "dev-2", Label = "耳机" }
            }
        };

        var state = JsonDocument.Parse("""{ "activeDevice": "dev-1" }""").RootElement;
        var selModel = (SelectElementModel)_engine.BuildElement(selNode, "ezwin.audio-device", state, executor);
        Assert.Equal("dev-1", selModel.SelectedValue);

        // 成功切换
        var res1 = await selModel.SelectAsync("dev-2");
        Assert.NotNull(res1);
        Assert.True(res1!.Success);
        Assert.Equal("dev-2", selModel.SelectedValue);

        // 失败切换：回滚回 dev-2
        shouldFail = true;
        var res2 = await selModel.SelectAsync("dev-1");
        Assert.NotNull(res2);
        Assert.False(res2!.Success);
        Assert.Equal("dev-2", selModel.SelectedValue); // 回滚成功
    }

    [Fact]
    public void Select_DynamicOptionsBinding_CompatibleWithIdNameAndValueLabel()
    {
        // S-002 T25: 动态选项数据绑定，同时兼容 {id, name} 与 {value, label} 格式
        var selNode = new SelectNode
        {
            Id = "sel-opts",
            OptionsBinding = "$state.devices",
            Command = "select_device"
        };

        var state = JsonDocument.Parse("""
        {
            "devices": [
                { "id": "d-a", "name": "系统音频 A" },
                { "value": "d-b", "label": "系统音频 B" },
                "简单字符串设备 C"
            ]
        }
        """).RootElement;

        var selModel = (SelectElementModel)_engine.BuildElement(selNode, "ezwin.audio-device", state, (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal(3, selModel.Options.Count);
        Assert.Equal("d-a", selModel.Options[0].Value);
        Assert.Equal("系统音频 A", selModel.Options[0].Label);

        Assert.Equal("d-b", selModel.Options[1].Value);
        Assert.Equal("系统音频 B", selModel.Options[1].Label);

        Assert.Equal("简单字符串设备 C", selModel.Options[2].Value);
        Assert.Equal("简单字符串设备 C", selModel.Options[2].Label);
    }

    [Fact]
    public async Task Button_ConfirmInterception_RequiresDoubleAction()
    {
        // D-003 / S-002: confirmText 二次确认机制
        int executeCount = 0;
        CommandExecuteHandler executor = (_, _, _) =>
        {
            executeCount++;
            return Task.FromResult(CommandResult.Ok());
        };

        var btnNode = new ButtonNode
        {
            Id = "btn-dangerous",
            Label = "重置系统",
            ConfirmText = "确定要彻底重置吗？",
            Command = "system_reset"
        };

        var btnModel = (ButtonElementModel)_engine.BuildElement(btnNode, "ezwin.system", JsonDocument.Parse("{}").RootElement, executor);

        Assert.Equal("重置系统", btnModel.DisplayContent);
        Assert.False(btnModel.IsConfirming);

        // 第一次点击：进入确认态，绝不触发命令调用
        var res1 = await btnModel.ExecuteAsync();
        Assert.Null(res1);
        Assert.True(btnModel.IsConfirming);
        Assert.Equal("确定要彻底重置吗？", btnModel.DisplayContent);
        Assert.Equal(0, executeCount);

        // 第二次点击：触发真实命令执行，退出确认态
        var res2 = await btnModel.ExecuteAsync();
        Assert.NotNull(res2);
        Assert.True(res2!.Success);
        Assert.False(btnModel.IsConfirming);
        Assert.Equal(1, executeCount);
    }

    [Fact]
    public async Task CompositeForm_CollectFields_GathersInputStateValuesWithoutEmittingLiteralTemplate()
    {
        // D-003: 聚合表单提交时，未修改的受控 Input 保留 $state 解析后的初始值，绝不能把 "$state.xxx" 原文字符串发出
        Dictionary<string, object?>? receivedArgs = null;
        CommandExecuteHandler executor = (_, _, args) =>
        {
            receivedArgs = args as Dictionary<string, object?>;
            return Task.FromResult(CommandResult.Ok());
        };

        var formNode = new ColumnNode
        {
            Id = "form-col",
            Children = new List<UiNode>
            {
                new InputNode { Id = "inp-room", Field = "roomId", DefaultValue = "$state.initialRoom" },
                new SwitchNode { Id = "sw-esports", Field = "esportsMode", Value = "$state.defaultEsports" },
                new ButtonNode { Id = "btn-submit", Label = "一键加入", Command = "enter_channel" }
            }
        };

        var state = JsonDocument.Parse("""
        {
            "initialRoom": "87362133",
            "defaultEsports": true
        }
        """).RootElement;

        var colModel = (ColumnElementModel)_engine.BuildElement(formNode, "ezwin.esports-mode", state, executor);
        var submitBtn = colModel.FindDescendant<ButtonElementModel>(b => b.Id == "btn-submit");
        Assert.NotNull(submitBtn);

        // 用户未改动 Input，直接点击提交
        var result = await submitBtn!.ExecuteAsync();
        Assert.NotNull(result);
        Assert.True(result!.Success);

        Assert.NotNull(receivedArgs);
        Assert.True(receivedArgs!.ContainsKey("roomId"));
        Assert.Equal("87362133", receivedArgs["roomId"]);
        Assert.NotEqual("$state.initialRoom", receivedArgs["roomId"]); // 绝不包含字面量模板

        Assert.True(receivedArgs.ContainsKey("esportsMode"));
        Assert.Equal(true, receivedArgs["esportsMode"]);
    }

    [Fact]
    public async Task ControlDashboard_CommandFailure_SurfacesErrorToBannerAndNeverSwallowed()
    {
        var fakeHandler = new FakeHostHttpHandler
        {
            CommandHandler = (pluginId, commandId, _) => CommandResult.Fail("音频端点被独占锁定，切换失败", "DEVICE_LOCKED")
        };
        fakeHandler.CatalogResponse = new CatalogResponse
        {
            Plugins = new List<PluginCatalogItemDto>
            {
                new()
                {
                    Id = "ezwin.audio-device",
                    Name = "音频设备管理",
                    Version = "3.0.0",
                    Ui = new UiDescriptor
                    {
                        Root = new ButtonNode { Id = "btn-switch", Label = "切换输出", Command = "set_default_output" }
                    }
                }
            }
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");
        var dashboard = new ControlDashboardViewModel(client, _engine);

        await dashboard.InitializeAsync();
        Assert.Single(dashboard.Cards);
        Assert.False(dashboard.HasError);
        Assert.Null(dashboard.LastErrorMessage);

        var card = dashboard.Cards[0];
        var btn = card.UiModel?.FindDescendant<ButtonElementModel>(b => b.Id == "btn-switch");
        Assert.NotNull(btn);

        // Act: 点击触发失败命令
        var cmdResult = await btn!.ExecuteAsync();

        // Assert: 结果为失败，且 Dashboard 错误横幅显式弹出
        Assert.NotNull(cmdResult);
        Assert.False(cmdResult!.Success);
        Assert.True(dashboard.HasError);
        Assert.NotNull(dashboard.LastErrorMessage);
        Assert.Contains("音频端点被独占锁定，切换失败", dashboard.LastErrorMessage);

        // 关闭横幅
        dashboard.DismissError();
        Assert.False(dashboard.HasError);
        Assert.Null(dashboard.LastErrorMessage);
    }

    [Fact]
    public void JsonDeserializedNodes_WithJsonElementValue_CorrectlyUnpacksAndBindsState()
    {
        // GAP-DESK-02: 真实 HTTP JSON 反序列化后，node.Value 的动态运行时类型为 JsonElement
        // DeclarativeUiEngine.UnpackValue 保证将其解包为 string/double/bool，正确初始化 $state 绑定与初始值
        const string json = """
        {
            "type": "Column",
            "id": "col-json",
            "children": [
                { "type": "Slider", "id": "sld-vol", "label": "音量", "field": "volume", "command": "set_vol", "value": "$state.volume", "min": 0, "max": 100 },
                { "type": "Switch", "id": "sw-mute", "label": "静音", "field": "mute", "command": "set_mute", "value": "$state.isMuted" },
                { "type": "Select", "id": "sel-dev", "label": "设备", "field": "dev", "command": "set_dev", "optionsBinding": "$state.devices", "value": "$state.curDev" },
                { "type": "Input", "id": "inp-txt", "field": "name", "defaultValue": "$state.defaultName" }
            ]
        }
        """;

        var options = new System.Text.Json.JsonSerializerOptions
        {
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        var rootNode = System.Text.Json.JsonSerializer.Deserialize<UiNode>(json, options);
        Assert.NotNull(rootNode);

        var state = System.Text.Json.JsonDocument.Parse("""
        {
            "volume": 75,
            "isMuted": true,
            "curDev": "headphone",
            "defaultName": "InitialPC",
            "devices": [
                { "id": "speaker", "name": "扬声器" },
                { "id": "headphone", "name": "耳机" }
            ]
        }
        """).RootElement;

        var rootModel = _engine.BuildElement(rootNode!, "ezwin.test", state, (_, _, _) => Task.FromResult(CommandResult.Ok()));
        Assert.NotNull(rootModel);

        var slider = rootModel.FindDescendant<SliderElementModel>(m => m.Id == "sld-vol");
        Assert.NotNull(slider);
        Assert.Equal(75, slider!.CurrentValue);

        var sw = rootModel.FindDescendant<SwitchElementModel>(m => m.Id == "sw-mute");
        Assert.NotNull(sw);
        Assert.True(sw!.IsChecked);

        var select = rootModel.FindDescendant<SelectElementModel>(m => m.Id == "sel-dev");
        Assert.NotNull(select);
        Assert.Equal("headphone", select!.SelectedValue);

        var input = rootModel.FindDescendant<InputElementModel>(m => m.Id == "inp-txt");
        Assert.NotNull(input);
        Assert.Equal("InitialPC", input!.CurrentText);
    }
}
