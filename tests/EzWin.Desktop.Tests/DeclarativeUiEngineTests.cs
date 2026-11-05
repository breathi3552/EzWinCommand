using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.Desktop.Renderer;
using EzWin.PluginAbstractions;
using EzWin.PluginAbstractions.Ui;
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
    public void DesktopUiControlFactory_CreateControl_CreatesCorrespondingWpfElements()
    {
        RunInSta(() =>
        {
            var textModel = new TextElementModel { ResolvedText = "Hello" };
            var control = DesktopUiControlFactory.CreateControl(textModel);
            Assert.NotNull(control);
            Assert.IsType<System.Windows.Controls.TextBlock>(control);

            var engineControl = DeclarativeUiEngine.CreateControl(textModel);
            Assert.NotNull(engineControl);
            Assert.IsType<System.Windows.Controls.TextBlock>(engineControl);
        });
    }

    private static void RunInSta(Action action)
    {
        Exception? ex = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                ex = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (ex != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).Throw();
        }
    }
}
