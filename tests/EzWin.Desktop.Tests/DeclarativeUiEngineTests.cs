using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.Desktop.Renderer;
using EzWin.Plugin.OledScreenSaver;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
using EzWin.Plugins.Tests.Fakes;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Desktop.Tests;

public class DeclarativeUiEngineTests
{
    [Fact]
    public void StatePathResolver_ResolvesSimpleAndNestedValuesAndTemplates()
    {
        var stateJson = JsonSerializer.SerializeToElement(new
        {
            volume = 75,
            track = new { title = "Never Gonna Give You Up", artist = "Rick Astley" },
            isPlaying = true
        });

        var volume = StatePathResolver.ResolveValue("$state.volume", stateJson);
        Assert.Equal("75", volume?.ToString());

        var title = StatePathResolver.ResolveValue("$state.track.title", stateJson);
        Assert.Equal("Never Gonna Give You Up", title?.ToString());

        var interpolated = StatePathResolver.ResolveTemplate("Now Playing: $state.track.title - $state.track.artist (Vol: $state.volume%)", stateJson);
        Assert.Equal("Now Playing: Never Gonna Give You Up - Rick Astley (Vol: 75%)", interpolated);
    }

    [Fact]
    public void Section_Collapsible_CanToggleCollapse()
    {
        var node = new SectionNode
        {
            Title = "Advanced Settings",
            Collapsible = true,
            Collapsed = true,
            Children = new List<UiNode>
            {
                new TextNode { Value = "Inside section" }
            }
        };

        var engine = new DeclarativeUiEngine();
        var model = (SectionElementModel)engine.BuildElement(node, "test.plugin", JsonDocument.Parse("{}").RootElement, (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.True(model.Collapsible);
        Assert.True(model.IsCollapsed);

        model.ToggleCollapse();
        Assert.False(model.IsCollapsed);

        model.ToggleCollapse();
        Assert.True(model.IsCollapsed);
    }

    [Fact]
    public async Task Button_LoadingState_PreventsConcurrentExecution()
    {
        var node = new ButtonNode
        {
            Label = "Run Task",
            Command = "run_task"
        };

        var executionTcs = new TaskCompletionSource<CommandResult>();
        int executionCount = 0;

        var engine = new DeclarativeUiEngine();
        var model = (ButtonElementModel)engine.BuildElement(node, "test.plugin", JsonDocument.Parse("{}").RootElement, (pluginId, cmdId, args) =>
        {
            Interlocked.Increment(ref executionCount);
            return executionTcs.Task;
        });

        Assert.False(model.IsLoading);
        Assert.True(model.IsEnabled);

        var firstClickTask = model.ExecuteAsync();

        Assert.True(model.IsLoading);
        Assert.False(model.IsEnabled);

        // Try second click while executing
        var secondClickTask = model.ExecuteAsync();
        Assert.Equal(1, executionCount);

        // Finish execution
        executionTcs.SetResult(CommandResult.Ok());
        await firstClickTask;
        await secondClickTask;

        Assert.False(model.IsLoading);
        Assert.True(model.IsEnabled);
        Assert.Equal(1, executionCount);
    }

    [Fact]
    public async Task Button_SecondaryConfirmation_RequiresConfirmationBeforeCommand()
    {
        var node = new ButtonNode
        {
            Label = "Delete All",
            ConfirmText = "Are you sure you want to delete all?",
            Command = "delete_all"
        };

        bool executed = false;
        var engine = new DeclarativeUiEngine();
        var model = (ButtonElementModel)engine.BuildElement(node, "test.plugin", JsonDocument.Parse("{}").RootElement, (_, _, _) =>
        {
            executed = true;
            return Task.FromResult(CommandResult.Ok());
        });

        Assert.Equal("Are you sure you want to delete all?", model.ConfirmText);
        Assert.False(model.IsConfirming);

        // Clicking first time triggers confirmation request
        await model.ExecuteAsync();
        Assert.False(executed);
        Assert.True(model.IsConfirming);

        // Confirming executes the command
        await model.ConfirmAndExecuteAsync();
        Assert.True(executed);
        Assert.False(model.IsConfirming);
    }

    [Fact]
    public async Task Input_SingleInput_DirectSubmitSendsValue()
    {
        var node = new InputNode
        {
            Field = "query",
            Command = "search",
            DefaultValue = "init"
        };

        object? capturedArgs = null;
        var engine = new DeclarativeUiEngine();
        var model = (InputElementModel)engine.BuildElement(node, "test.plugin", JsonDocument.Parse("{}").RootElement, (_, _, args) =>
        {
            capturedArgs = args;
            return Task.FromResult(CommandResult.Ok());
        });

        model.CurrentText = "EzWinCommand";
        await model.SubmitAsync();

        Assert.NotNull(capturedArgs);
        var json = JsonSerializer.Serialize(capturedArgs);
        Assert.Contains("EzWinCommand", json);
    }

    [Fact]
    public async Task InputElementModel_StateDefaultValueResolution_And_DirtyTracking()
    {
        var node = new InputNode
        {
            Field = "nickname",
            Command = "update_nickname",
            DefaultValue = "$state.user.nickname"
        };

        var state1 = JsonDocument.Parse(@"{""user"":{""nickname"":""Alice""}}").RootElement;
        var state2 = JsonDocument.Parse(@"{""user"":{""nickname"":""Bob""}}").RootElement;
        var state3 = JsonDocument.Parse(@"{""user"":{""nickname"":""Charlie""}}").RootElement;

        object? submittedArgs = null;
        var engine = new DeclarativeUiEngine();
        var model = (InputElementModel)engine.BuildElement(node, "test.plugin", state1, (_, _, args) =>
        {
            submittedArgs = args;
            return Task.FromResult(CommandResult.Ok());
        });

        // 1. Initial build resolves $state.user.nickname to "Alice", not dirty
        Assert.Equal("Alice", model.CurrentText);
        Assert.Equal("Alice", model.Value);
        Assert.False(model.IsDirty);

        // 2. Refresh from state2 updates to "Bob" because not dirty
        engine.RefreshElement(model, state2);
        Assert.Equal("Bob", model.CurrentText);
        Assert.Equal("Bob", model.Value);
        Assert.False(model.IsDirty);

        // 3. User manually types new value -> marks dirty
        model.Value = "CustomDirtyValue";
        Assert.True(model.IsDirty);
        Assert.Equal("CustomDirtyValue", model.CurrentText);

        // 4. Refresh from state3 does NOT overwrite dirty user input
        engine.RefreshElement(model, state3);
        Assert.Equal("CustomDirtyValue", model.CurrentText);
        Assert.True(model.IsDirty);

        // 5. SubmitAsync resets dirty on success
        await model.SubmitAsync();
        Assert.False(model.IsDirty);
        Assert.NotNull(submittedArgs);
        Assert.Contains("CustomDirtyValue", JsonSerializer.Serialize(submittedArgs));

        // 6. Next refresh from state3 now syncs to "Charlie"
        engine.RefreshElement(model, state3);
        Assert.Equal("Charlie", model.CurrentText);
        Assert.Equal("Charlie", model.Value);
    }

    [Fact]
    public void InputElementModel_LiteralDefaultValue_Preserved()
    {
        var node = new InputNode
        {
            Field = "title",
            DefaultValue = "DefaultLiteral"
        };

        var engine = new DeclarativeUiEngine();
        var model = (InputElementModel)engine.BuildElement(node, "test.plugin", JsonDocument.Parse("{}").RootElement, (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal("DefaultLiteral", model.CurrentText);
        Assert.Equal("DefaultLiteral", model.Value);
        Assert.False(model.IsDirty);
    }

    [Fact]
    public void InputElementModel_PasswordType_DescribesPasswordBox()
    {
        var pwd = new InputElementModel { InputType = "password", Placeholder = "Enter password" };
        var desc = DesktopUiControlFactory.Describe(pwd);

        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.PasswordBox), desc.TargetControlType);
        Assert.Equal(nameof(Microsoft.UI.Xaml.Controls.PasswordBox), desc.ControlTypeName);
        Assert.Equal("Input", desc.Category);
    }

    [Fact]
    public async Task MultiFieldCompositeSubmit_CollectsContainerFields()
    {
        var section = new SectionNode
        {
            Title = "Esports Mode Config",
            Children = new List<UiNode>
            {
                new InputNode { Field = "roomId", DefaultValue = "998877" },
                new SelectNode
                {
                    Field = "targetDevice",
                    Options = new List<SelectOption>
                    {
                        new() { Label = "Headphones", Value = "hp_1" },
                        new() { Label = "Speakers", Value = "sp_1" }
                    },
                    Value = "hp_1"
                },
                new ButtonNode
                {
                    Label = "Apply Settings",
                    Command = "configure_mode"
                }
            }
        };

        object? capturedArgs = null;
        var engine = new DeclarativeUiEngine();
        var rootModel = (SectionElementModel)engine.BuildElement(section, "ezwin.esports-mode", JsonDocument.Parse("{}").RootElement, (_, _, args) =>
        {
            capturedArgs = args;
            return Task.FromResult(CommandResult.Ok());
        });

        var input = rootModel.FindDescendant<InputElementModel>(m => m.Field == "roomId")!;
        var select = rootModel.FindDescendant<SelectElementModel>(m => m.Field == "targetDevice")!;
        var button = rootModel.FindDescendant<ButtonElementModel>(m => m.Label == "Apply Settings")!;

        input.CurrentText = "123456";
        select.SelectedValue = "sp_1";

        await button.ExecuteAsync();

        Assert.NotNull(capturedArgs);
        var doc = JsonNode.Parse(JsonSerializer.Serialize(capturedArgs))!;
        Assert.Equal("123456", doc["roomId"]?.ToString());
        Assert.Equal("sp_1", doc["targetDevice"]?.ToString());
    }

    [Fact]
    public void Select_DynamicOptionsBinding_ResolvesFromState()
    {
        var node = new SelectNode
        {
            Field = "endpointId",
            OptionsBinding = "$state.devices",
            Value = "$state.activeId",
            Command = "switch_device"
        };

        var state = JsonSerializer.SerializeToElement(new
        {
            activeId = "dev2",
            devices = new[]
            {
                new { id = "dev1", name = "Realtek Audio" },
                new { id = "dev2", name = "USB Headset" }
            }
        });

        var engine = new DeclarativeUiEngine();
        var model = (SelectElementModel)engine.BuildElement(node, "ezwin.audio-device", state, (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal(2, model.Options.Count);
        Assert.Equal("dev1", model.Options[0].Value);
        Assert.Equal("Realtek Audio", model.Options[0].Label);
        Assert.Equal("dev2", model.Options[1].Value);
        Assert.Equal("USB Headset", model.Options[1].Label);
        Assert.Equal("dev2", model.SelectedValue);
    }

    [Fact]
    public async Task Slider_DraggingSuppressesExternalPushJump_AndFailureRollsBack()
    {
        var node = new SliderNode
        {
            Field = "volume",
            Command = "set_volume",
            Value = "$state.volume",
            Min = 0,
            Max = 100
        };

        var state = JsonSerializer.SerializeToElement(new { volume = 50 });

        bool shouldFailCommand = false;
        var commandInvocations = new List<double>();

        var engine = new DeclarativeUiEngine();
        var model = (SliderElementModel)engine.BuildElement(node, "ezwin.audio-device", state, (_, _, args) =>
        {
            var json = JsonSerializer.Serialize(args);
            var parsed = JsonNode.Parse(json);
            var val = (double)(parsed?["volume"] ?? parsed?["value"] ?? 0);
            commandInvocations.Add(val);

            if (shouldFailCommand)
            {
                return Task.FromResult(CommandResult.Fail("FAILED", "Hardware error"));
            }
            return Task.FromResult(CommandResult.Ok());
        });

        Assert.Equal(50, model.CurrentValue);
        Assert.Equal(50, model.AuthoritativeValue);

        // 1. User starts dragging
        model.OnDragStart();
        Assert.True(model.IsDragging);

        // Local preview updates immediately
        model.OnDragDelta(65);
        Assert.Equal(65, model.CurrentValue);

        // 2. External SSE state arrives while dragging (e.g. background volume changed to 30)
        var externalState = JsonSerializer.SerializeToElement(new { volume = 30 });
        model.UpdateState(externalState);

        // External update MUST NOT overwrite current value while dragging
        Assert.Equal(65, model.CurrentValue);

        // 3. User finishes dragging with failure
        shouldFailCommand = true;
        await model.OnDragEndAsync(65);

        // After failure, slider MUST roll back to authoritative value (30)
        Assert.Equal(30, model.CurrentValue);
        Assert.Equal(30, model.AuthoritativeValue);
    }

    [Fact]
    public async Task Slider_ThrottlesHighFrequencyUpdates_Around100ms()
    {
        var node = new SliderNode
        {
            Field = "volume",
            Command = "set_volume",
            Value = 50
        };

        var commandsSent = new List<DateTimeOffset>();
        var engine = new DeclarativeUiEngine();
        var model = (SliderElementModel)engine.BuildElement(node, "ezwin.audio-device", JsonDocument.Parse("{}").RootElement, (_, _, _) =>
        {
            commandsSent.Add(DateTimeOffset.UtcNow);
            return Task.FromResult(CommandResult.Ok());
        });

        model.OnDragStart();
        for (int i = 51; i <= 60; i++)
        {
            model.OnDragDelta(i);
            await Task.Delay(15); // rapid gestures
        }
        await model.OnDragEndAsync(60);

        // In 150ms of rapid gestures, throttling must keep sent commands low, not 10 individual requests
        Assert.True(commandsSent.Count < 10);
        Assert.NotEmpty(commandsSent);
    }

    [Fact]
    public void StatePathResolver_ResolveResourceUrl_HandlesDirectHashAndPathsAndAbsoluteUrls()
    {
        var baseUrl = "http://192.168.1.100:8080/";

        Assert.Equal("http://192.168.1.100:8080/api/v3/resources/hash123",
            StatePathResolver.ResolveResourceUrl("hash123", baseUrl));

        Assert.Equal("http://192.168.1.100:8080/api/v3/resources/hash123",
            StatePathResolver.ResolveResourceUrl("/api/v3/resources/hash123", baseUrl));

        Assert.Equal("http://192.168.1.100:8080/api/v3/resources/hash123",
            StatePathResolver.ResolveResourceUrl("api/v3/resources/hash123", baseUrl));

        Assert.Equal("https://example.com/art.png",
            StatePathResolver.ResolveResourceUrl("https://example.com/art.png", baseUrl));

        Assert.Null(StatePathResolver.ResolveResourceUrl(null, baseUrl));
        Assert.Null(StatePathResolver.ResolveResourceUrl("", baseUrl));
        Assert.Null(StatePathResolver.ResolveResourceUrl("   ", baseUrl));
    }

    [Fact]
    public void ImageElementModel_RefreshFromState_ResolvesResourceUrlWithHostBaseUrl()
    {
        var model = new ImageElementModel
        {
            RawSource = "$state.coverHash"
        };

        var state = JsonSerializer.SerializeToElement(new { coverHash = "cover_abc" });
        model.RefreshFromState(state, "http://localhost:5000");

        Assert.Equal("http://localhost:5000/api/v3/resources/cover_abc", model.ResolvedSource);

        // Dynamic update using UpdateState preserves BaseUrl
        var updatedState = JsonSerializer.SerializeToElement(new { coverHash = "cover_xyz" });
        model.UpdateState(updatedState);
        Assert.Equal("http://localhost:5000/api/v3/resources/cover_xyz", model.ResolvedSource);
    }

    [Fact]
    public void UiElementModel_RefreshFromState_PolymorphicDispatchRecursivelyUpdatesHierarchy()
    {
        var section = new SectionElementModel { Title = "Status" };
        var text = new TextElementModel { RawTemplate = "User: $state.user" };
        var progress = new ProgressElementModel { RawValue = "$state.pct", RawLabel = "$state.pct%" };
        var sw = new SwitchElementModel { RawValueBinding = "$state.enabled" };
        var slider = new SliderElementModel { RawValueBinding = "$state.volume" };
        var select = new SelectElementModel { OptionsBinding = "$state.items", RawValueBinding = "$state.selectedItem" };

        section.Children.Add(text);
        section.Children.Add(progress);
        section.Children.Add(sw);
        section.Children.Add(slider);
        section.Children.Add(select);

        var state = JsonSerializer.SerializeToElement(new
        {
            user = "Alice",
            pct = 85.0,
            enabled = true,
            volume = 42.0,
            selectedItem = "item2",
            items = new[]
            {
                new { id = "item1", name = "First" },
                new { id = "item2", name = "Second" }
            }
        });

        // Polymorphic invocation on base class UiElementModel
        UiElementModel root = section;
        root.RefreshFromState(state, "http://localhost:5000");

        Assert.Equal("User: Alice", text.ResolvedText);
        Assert.Equal(85.0, progress.ResolvedValue);
        Assert.Equal("85%", progress.ResolvedLabel);
        Assert.True(sw.IsChecked);
        Assert.Equal(42.0, slider.CurrentValue);
        Assert.Equal("item2", select.SelectedValue);
        Assert.Equal(2, select.Options.Count);
    }

    [Fact]
    public void DeclarativeUiEngine_RefreshElement_DispatchesPolymorphically()
    {
        var engine = new DeclarativeUiEngine();
        var textNode = new TextNode { Value = "Count: $state.count" };
        var model = engine.BuildElement(textNode, "test.plugin", JsonSerializer.SerializeToElement(new { count = 1 }), (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal("Count: 1", ((TextElementModel)model).ResolvedText);

        engine.RefreshElement(model, JsonSerializer.SerializeToElement(new { count = 5 }));
        Assert.Equal("Count: 5", ((TextElementModel)model).ResolvedText);
    }

    [Fact]
    public void DesktopUiControlFactory_Describe_MapsAllElevenModelsToWinUi3ControlTypes()
    {
        // 1. Collapsible Section -> Expander
        var collSection = new SectionElementModel { Collapsible = true, Title = "Collapsible" };
        var collDesc = DesktopUiControlFactory.Describe(collSection);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.Expander), collDesc.TargetControlType);
        Assert.Equal(nameof(Microsoft.UI.Xaml.Controls.Expander), collDesc.ControlTypeName);
        Assert.Equal("Layout", collDesc.Category);

        // 2. Fixed Section -> Border
        var fixedSection = new SectionElementModel { Collapsible = false, Title = "Fixed" };
        var fixedDesc = DesktopUiControlFactory.Describe(fixedSection);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.Border), fixedDesc.TargetControlType);
        Assert.Equal(nameof(Microsoft.UI.Xaml.Controls.Border), fixedDesc.ControlTypeName);
        Assert.Equal("Layout", fixedDesc.Category);

        // 3. Row -> StackPanel
        var row = new RowElementModel();
        var rowDesc = DesktopUiControlFactory.Describe(row);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.StackPanel), rowDesc.TargetControlType);
        Assert.Equal("Layout", rowDesc.Category);

        // 4. Column -> StackPanel
        var col = new ColumnElementModel();
        var colDesc = DesktopUiControlFactory.Describe(col);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.StackPanel), colDesc.TargetControlType);
        Assert.Equal("Layout", colDesc.Category);

        // 5. Text -> TextBlock
        var text = new TextElementModel { ResolvedText = "Hello WinUI 3" };
        var textDesc = DesktopUiControlFactory.Describe(text);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.TextBlock), textDesc.TargetControlType);
        Assert.Equal("Display", textDesc.Category);

        // 6. Image -> Image
        var img = new ImageElementModel { ResolvedSource = "http://localhost/icon.png" };
        var imgDesc = DesktopUiControlFactory.Describe(img);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.Image), imgDesc.TargetControlType);
        Assert.Equal("Display", imgDesc.Category);

        // 7. Progress -> ProgressBar
        var progress = new ProgressElementModel { ResolvedValue = 42 };
        var progDesc = DesktopUiControlFactory.Describe(progress);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.ProgressBar), progDesc.TargetControlType);
        Assert.Equal("Display", progDesc.Category);

        // 8. Button -> Button
        var btn = new ButtonElementModel { Label = "Click Me" };
        var btnDesc = DesktopUiControlFactory.Describe(btn);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.Button), btnDesc.TargetControlType);
        Assert.Equal("Action", btnDesc.Category);

        // 9. Input -> TextBox
        var inp = new InputElementModel { CurrentText = "Query" };
        var inpDesc = DesktopUiControlFactory.Describe(inp);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.TextBox), inpDesc.TargetControlType);
        Assert.Equal("Input", inpDesc.Category);

        // 10. Switch -> ToggleSwitch (WinUI 3 native)
        var sw = new SwitchElementModel { Label = "Toggle", IsChecked = true };
        var swDesc = DesktopUiControlFactory.Describe(sw);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.ToggleSwitch), swDesc.TargetControlType);
        Assert.Equal("Input", swDesc.Category);

        // 11. Select -> ComboBox
        var sel = new SelectElementModel { SelectedValue = "opt1" };
        var selDesc = DesktopUiControlFactory.Describe(sel);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.ComboBox), selDesc.TargetControlType);
        Assert.Equal("Input", selDesc.Category);

        // 12. Slider -> Slider
        var slider = new SliderElementModel { CurrentValue = 50 };
        var sliderDesc = DesktopUiControlFactory.Describe(slider);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.Slider), sliderDesc.TargetControlType);
        Assert.Equal("Input", sliderDesc.Category);
    }

    [Fact]
    public void DeclarativeUiEngine_DescribeControl_DelegatesToControlFactory()
    {
        var text = new TextElementModel { ResolvedText = "Engine Delegation" };
        var desc = DeclarativeUiEngine.DescribeControl(text);

        Assert.NotNull(desc);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.TextBlock), desc.TargetControlType);
        Assert.Same(text, desc.SourceModel);
    }

    private class CustomUnknownUiModel : UiElementModel
    {
        public override void RefreshFromState(System.Text.Json.JsonElement stateRoot, string hostBaseUrl = "") { }

        public override DesktopUiControlDescriptor DescribeControl() =>
            new(typeof(Microsoft.UI.Xaml.Controls.TextBlock), nameof(Microsoft.UI.Xaml.Controls.TextBlock), "Unknown", this);
    }

    [Fact]
    public void DesktopUiControlFactory_Describe_UnknownModel_MapsToTextBlock()
    {
        var unknown = new CustomUnknownUiModel();
        var desc = DesktopUiControlFactory.Describe(unknown);

        Assert.NotNull(desc);
        Assert.Equal(typeof(Microsoft.UI.Xaml.Controls.TextBlock), desc.TargetControlType);
        Assert.Equal("Unknown", desc.Category);
        Assert.Same(unknown, desc.SourceModel);
    }

    [Fact]
    public void Button_WithOnlyIcon_DisplayContentIsSemanticSymbolNotAction()
    {
        var node = new ButtonNode
        {
            Icon = "skip-prev"
        };

        var engine = new DeclarativeUiEngine();
        var model = (ButtonElementModel)engine.BuildElement(
            node,
            "test.plugin",
            JsonDocument.Parse("{}").RootElement,
            (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal("⏮", model.DisplayContent);
        Assert.NotEqual("Action", model.DisplayContent);
    }

    [Fact]
    public void Button_WithDynamicStateIcon_UpdatesDisplayContentOnStateChange()
    {
        var node = new ButtonNode
        {
            Icon = "$state.playPauseIcon"
        };

        var engine = new DeclarativeUiEngine();
        var statePlaying = JsonDocument.Parse("{\"playPauseIcon\":\"play\"}").RootElement;
        var model = (ButtonElementModel)engine.BuildElement(
            node,
            "test.plugin",
            statePlaying,
            (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal("▶", model.DisplayContent);

        var statePaused = JsonDocument.Parse("{\"playPauseIcon\":\"pause\"}").RootElement;
        engine.RefreshElement(model, statePaused);

        Assert.Equal("⏸", model.DisplayContent);
    }

    [Fact]
    public void Button_WithIconAndLabel_CombinesSymbolAndLabel()
    {
        var node = new ButtonNode
        {
            Icon = "shield-moon",
            Label = "进入护屏"
        };

        var engine = new DeclarativeUiEngine();
        var model = (ButtonElementModel)engine.BuildElement(
            node,
            "test.plugin",
            JsonDocument.Parse("{}").RootElement,
            (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal("🌙 进入护屏", model.DisplayContent);
    }

    [Fact]
    public void Image_WithEmptySourceAndIcon_HasValidImageUriFalseAndReturnsPlaceholderSymbol()
    {
        var node = new ImageNode
        {
            Source = null,
            Icon = "music"
        };

        var engine = new DeclarativeUiEngine();
        var model = (ImageElementModel)engine.BuildElement(
            node,
            "test.plugin",
            JsonDocument.Parse("{}").RootElement,
            (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.False(model.HasValidImageUri);
        Assert.Equal("🎵", model.PlaceholderSymbol);
    }

    [Theory]
    [InlineData("play", "▶")]
    [InlineData("pause", "⏸")]
    [InlineData("skip-prev", "⏮")]
    [InlineData("previous", "⏮")]
    [InlineData("skip-next", "⏭")]
    [InlineData("next", "⏭")]
    [InlineData("shield-moon", "🌙")]
    [InlineData("display", "🌙")]
    [InlineData("moon", "🌙")]
    [InlineData("rocket", "🚀")]
    [InlineData("launch", "🚀")]
    [InlineData("esports", "🎮")]
    [InlineData("gamepad", "🎮")]
    [InlineData("volume", "🔊")]
    [InlineData("audio", "🔊")]
    [InlineData("speaker", "🔊")]
    [InlineData("music", "🎵")]
    [InlineData("media", "🎵")]
    [InlineData("image", "🖼️")]
    [InlineData("photo", "🖼️")]
    [InlineData("custom-tag", "[custom-tag]")]
    public void SemanticIconMapper_MapsAllStandardSemanticIcons(string input, string expected)
    {
        Assert.Equal(expected, SemanticIconMapper.FormatSymbol(input));
    }

    [Fact]
    public void SemanticIconMapper_StateExpression_ReturnsFallback()
    {
        Assert.Equal("default", SemanticIconMapper.FormatSymbol("$state.icon", "default"));
        Assert.Equal(string.Empty, SemanticIconMapper.FormatSymbol(null));
        Assert.Equal(string.Empty, SemanticIconMapper.FormatSymbol("   "));
    }

    [Fact]
    public void Button_DisplayContent_HandlesLoadingConfirmingAndFallbackMatrix()
    {
        // 1. 无 Icon 无 Label -> "Action"
        var btnEmpty = new ButtonElementModel();
        Assert.Equal("Action", btnEmpty.DisplayContent);

        // 2. 仅 Label -> Label
        var btnLabel = new ButtonElementModel { Label = "Start" };
        Assert.Equal("Start", btnLabel.DisplayContent);

        // 3. IsLoading 优先
        btnLabel.IsLoading = true;
        Assert.Equal("Loading...", btnLabel.DisplayContent);

        // 4. IsConfirming
        btnLabel.IsLoading = false;
        btnLabel.IsConfirming = true;
        Assert.Equal("Confirm?", btnLabel.DisplayContent);

        btnLabel.ConfirmText = "Are you sure?";
        Assert.Equal("Are you sure?", btnLabel.DisplayContent);
    }

    [Fact]
    public void Image_HasValidImageUri_RespondsToSourceChanges()
    {
        var model = new ImageElementModel { Icon = "photo" };
        Assert.False(model.HasValidImageUri);
        Assert.Equal("🖼️", model.PlaceholderSymbol);

        model.ResolvedSource = "https://example.com/cover.png";
        Assert.True(model.HasValidImageUri);

        model.ResolvedSource = "";
        Assert.False(model.HasValidImageUri);
    }

    [Fact]
    public void SliderElementModel_FormattedValueText_UpdatesOnStateAndDragDelta()
    {
        var node = new SliderNode
        {
            Field = "volume",
            Label = "Master Volume",
            Unit = "%",
            Value = "$state.volume",
            Min = 0,
            Max = 100
        };

        var state = JsonSerializer.SerializeToElement(new { volume = 65 });
        var engine = new DeclarativeUiEngine();
        var model = (SliderElementModel)engine.BuildElement(
            node,
            "ezwin.audio-device",
            state,
            (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal("Master Volume", model.Label);
        Assert.Equal(65, model.CurrentValue);
        Assert.Equal("%", model.Unit);
        Assert.Equal("65%", model.FormattedValueText);

        var changedProperties = new List<string?>();
        model.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

        // 1. Dragging updates FormattedValueText
        model.OnDragStart();
        model.OnDragDelta(80);
        Assert.Equal(80, model.CurrentValue);
        Assert.Equal("80%", model.FormattedValueText);
        Assert.Contains(nameof(SliderElementModel.FormattedValueText), changedProperties);

        // 2. State update updates FormattedValueText
        changedProperties.Clear();
        model.IsDragging = false;
        model.UpdateState(JsonSerializer.SerializeToElement(new { volume = 45 }));
        Assert.Equal(45, model.CurrentValue);
        Assert.Equal("45%", model.FormattedValueText);
        Assert.Contains(nameof(SliderElementModel.FormattedValueText), changedProperties);
    }

    [Fact]
    public void ProgressElementModel_FormattedProgressText_DisplaysCurrentAndMax()
    {
        var node = new ProgressNode
        {
            Label = "Countdown",
            Value = "$state.remaining",
            Max = 60
        };

        var state = JsonSerializer.SerializeToElement(new { remaining = 4 });
        var engine = new DeclarativeUiEngine();
        var model = (ProgressElementModel)engine.BuildElement(
            node,
            "ezwin.oled-screen-saver",
            state,
            (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal("Countdown", model.Label);
        Assert.Equal(4, model.ResolvedValue);
        Assert.Equal(60, model.Max);
        Assert.Equal("4 / 60", model.FormattedProgressText);

        // Dynamic state update
        model.UpdateState(JsonSerializer.SerializeToElement(new { remaining = 15.5 }));
        Assert.Equal(15.5, model.ResolvedValue);
        Assert.Equal("15.5 / 60", model.FormattedProgressText);
    }

    [Fact]
    public void DeclarativeUiEngine_ConvertInputNode_MapsLabelToInputElementModel()
    {
        var node = new InputNode
        {
            Field = "targetUrl",
            Label = "Server URL",
            Placeholder = "https://example.com",
            DefaultValue = "https://default.local"
        };

        var engine = new DeclarativeUiEngine();
        var model = (InputElementModel)engine.BuildElement(
            node,
            "test.plugin",
            JsonDocument.Parse("{}").RootElement,
            (_, _, _) => Task.FromResult(CommandResult.Ok()));

        Assert.Equal("Server URL", model.Label);
        Assert.Equal("targetUrl", model.Field);
        Assert.Equal("https://default.local", model.CurrentText);
        Assert.Equal("https://example.com", model.Placeholder);
    }

    [Fact]
    public void SwitchElementModel_RefreshFromState_DoesNotInvokeCommand()
    {
        int commandCalls = 0;
        var sw = new SwitchElementModel
        {
            PluginId = "ezwin.audio-device",
            Command = "set_mute",
            Field = "isMuted",
            RawValueBinding = "$state.isMuted",
            Executor = (_, _, _) =>
            {
                commandCalls++;
                return Task.FromResult(CommandResult.Ok());
            }
        };

        var state = JsonSerializer.SerializeToElement(new { isMuted = true });
        sw.RefreshFromState(state);

        Assert.True(sw.IsChecked);
        Assert.Equal(0, commandCalls);
    }

    [Fact]
    public void SelectElementModel_RefreshFromState_BindsOptionsAndSelectedValue_WithoutCommandInvocation()
    {
        int commandCalls = 0;
        var sel = new SelectElementModel
        {
            PluginId = "ezwin.audio-device",
            Command = "set_default_output",
            Field = "endpointId",
            RawValueBinding = "$state.defaultOutputId",
            OptionsBinding = "$state.outputDevices",
            Executor = (_, _, _) =>
            {
                commandCalls++;
                return Task.FromResult(CommandResult.Ok());
            }
        };

        var state = JsonSerializer.SerializeToElement(new
        {
            defaultOutputId = "dev-2",
            outputDevices = new[]
            {
                new { id = "dev-1", name = "Speaker" },
                new { id = "dev-2", name = "Headphones" }
            }
        });

        sel.RefreshFromState(state);

        Assert.Equal("dev-2", sel.SelectedValue);
        Assert.Equal(2, sel.Options.Count);
        Assert.Equal(0, commandCalls);
    }

    [Fact]
    public void ProgressElementModel_SupportsDynamicRawMaxBinding()
    {
        var model = new ProgressElementModel
        {
            RawValue = "$state.remainingSeconds",
            RawMax = "$state.totalSeconds",
            RawLabel = "$state.statusText"
        };

        var state1 = JsonSerializer.SerializeToElement(new
        {
            remainingSeconds = 5,
            totalSeconds = 5,
            statusText = "将在 5 秒后关闭显示器"
        });
        model.RefreshFromState(state1);

        Assert.Equal(5, model.ResolvedValue);
        Assert.Equal(5, model.Max);
        Assert.Equal("5 / 5", model.FormattedProgressText);
        Assert.Equal("将在 5 秒后关闭显示器", model.Label);

        var state2 = JsonSerializer.SerializeToElement(new
        {
            remainingSeconds = 48,
            totalSeconds = 60,
            statusText = "唤醒再保护倒计时 48s"
        });
        model.RefreshFromState(state2);

        Assert.Equal(48, model.ResolvedValue);
        Assert.Equal(60, model.Max);
        Assert.Equal("48 / 60", model.FormattedProgressText);
        Assert.Equal("唤醒再保护倒计时 48s", model.Label);
    }

    [Fact]
    public async Task DeclarativeUiEngine_OledScreenSaverCard_SyncsWithPerSecondTickerStateUpdates()
    {
        var fakeBackend = new FakeOledScreenSaverBackend();
        var fakeTicker = new TestOledTicker();
        var hostContext = new TestPluginHostContext();
        var plugin = new OledScreenSaverPlugin(fakeBackend, () => fakeTicker);

        await plugin.InitializeAsync(hostContext);
        var initialDoc = JsonSerializer.SerializeToElement(hostContext.PublishedStates[^1]);

        var descriptor = plugin.Describe();
        Assert.NotNull(descriptor.Ui?.Root);

        var engine = new DeclarativeUiEngine();
        var root = (ColumnElementModel)engine.BuildElement(
            descriptor.Ui.Root,
            "ezwin.oled-screen-saver",
            initialDoc,
            (pluginId, cmdId, args) => plugin.ExecuteAsync(cmdId, args != null ? JsonSerializer.Serialize(args) : null));

        var progress = root.FindDescendant<ProgressElementModel>();
        Assert.NotNull(progress);
        Assert.Equal("护屏倒计时（秒）", progress.Label);
        Assert.Equal(60.0, progress.Max);
        Assert.Equal(0, progress.ResolvedValue);
        Assert.Equal("0 / 60", progress.FormattedProgressText);

        var badge = root.FindDescendant<TextElementModel>(t => t.Variant == "badge");
        Assert.NotNull(badge);
        Assert.Equal("未启用", badge.ResolvedText);

        var startButton = root.FindDescendant<ButtonElementModel>(b => b.Command == "start_protection");
        Assert.NotNull(startButton);

        // Click "进入护屏" via UI element model
        await startButton.ExecuteAsync();

        // State update after start: remaining 5, total 5
        var startStateDoc = JsonSerializer.SerializeToElement(hostContext.PublishedStates[^1]);
        root.UpdateState(startStateDoc);
        Assert.Equal(5, progress.ResolvedValue);
        Assert.Equal(60.0, progress.Max);
        Assert.Equal("5 / 60", progress.FormattedProgressText);
        Assert.Equal("将在 5 秒后关闭显示器", badge.ResolvedText);

        // Per-second ticks from 4 down to 1
        for (int s = 4; s >= 1; s--)
        {
            fakeTicker.Tick(1);
            var tickDoc = JsonSerializer.SerializeToElement(hostContext.PublishedStates[^1]);
            root.UpdateState(tickDoc);
            Assert.Equal(s, progress.ResolvedValue);
            Assert.Equal($"{s} / 60", progress.FormattedProgressText);
            Assert.Equal($"将在 {s} 秒后关闭显示器", badge.ResolvedText);
        }

        // Final tick to 0 -> ScreenOff
        fakeTicker.Tick(1);
        var offDoc = JsonSerializer.SerializeToElement(hostContext.PublishedStates[^1]);
        root.UpdateState(offDoc);
        Assert.Equal(0, progress.ResolvedValue);
        Assert.Equal("0 / 60", progress.FormattedProgressText);
        Assert.Equal("显示器已关闭，等待唤醒...", badge.ResolvedText);

        // Display wakes up -> enters WakeCountdown (60 seconds)
        fakeBackend.SimulateDisplayPowerOn();
        var wakeDoc = JsonSerializer.SerializeToElement(hostContext.PublishedStates[^1]);
        root.UpdateState(wakeDoc);
        Assert.Equal(60, progress.ResolvedValue);
        Assert.Equal("60 / 60", progress.FormattedProgressText);
        Assert.Equal("唤醒再保护倒计时 60s", badge.ResolvedText);

        // Wake countdown ticks down
        fakeTicker.Tick(1);
        var wakeTickDoc = JsonSerializer.SerializeToElement(hostContext.PublishedStates[^1]);
        root.UpdateState(wakeTickDoc);
        Assert.Equal(59, progress.ResolvedValue);
        Assert.Equal("59 / 60", progress.FormattedProgressText);
        Assert.Equal("唤醒再保护倒计时 59s", badge.ResolvedText);

        // Press physical key -> returns to Idle
        fakeBackend.SimulateKeyDown();
        var finalIdleDoc = JsonSerializer.SerializeToElement(hostContext.PublishedStates[^1]);
        root.UpdateState(finalIdleDoc);
        Assert.Equal(0, progress.ResolvedValue);
        Assert.Equal("0 / 60", progress.FormattedProgressText);
        Assert.Equal("未启用", badge.ResolvedText);
    }
}
