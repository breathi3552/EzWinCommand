using System.Text.Json;
using EzWin.PluginAbstractions.Ui;
using Xunit;

namespace EzWin.Protocol.Tests;

public class DeclarativeUiPolymorphismTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    public static IEnumerable<object[]> GetElevenStandardNodes()
    {
        yield return new object[]
        {
            "Section",
            new SectionNode
            {
                Id = "sec-1",
                Title = "音频设置",
                Collapsible = true,
                Collapsed = false,
                Children = new List<UiNode>
                {
                    new TextNode { Id = "txt-inner", Value = "音量调节", Variant = "subtitle" }
                }
            }
        };

        yield return new object[]
        {
            "Row",
            new RowNode
            {
                Id = "row-1",
                Justify = "space-between",
                Align = "center",
                Gap = "md",
                Children = new List<UiNode>
                {
                    new TextNode { Id = "lbl", Value = "静音" },
                    new SwitchNode { Id = "sw", Field = "isMuted", Value = "$state.muted", Command = "toggle_mute" }
                }
            }
        };

        yield return new object[]
        {
            "Column",
            new ColumnNode
            {
                Id = "col-1",
                Justify = "start",
                Align = "stretch",
                Gap = "sm",
                Children = new List<UiNode>
                {
                    new TextNode { Id = "title", Value = "播放中", Variant = "title" },
                    new ProgressNode { Id = "prog", Value = "$state.position", Max = 180, Label = "进度" }
                }
            }
        };

        yield return new object[]
        {
            "Text",
            new TextNode
            {
                Id = "txt-badge",
                Value = "Active",
                Variant = "badge"
            }
        };

        yield return new object[]
        {
            "Image",
            new ImageNode
            {
                Id = "img-cover",
                Source = "$state.coverHash",
                Icon = "music",
                Size = "md",
                Rounded = true
            }
        };

        yield return new object[]
        {
            "Progress",
            new ProgressNode
            {
                Id = "prog-bar",
                Value = 42.5,
                Max = 100.0,
                Label = "内存占用"
            }
        };

        yield return new object[]
        {
            "Button",
            new ButtonNode
            {
                Id = "btn-play",
                Label = "播放/暂停",
                Icon = "$state.playPauseIcon",
                Variant = "primary",
                ConfirmText = "确定要切换播放状态吗？",
                Command = "play_pause",
                Args = new { force = true },
                Field = "playAction"
            }
        };

        yield return new object[]
        {
            "Input",
            new InputNode
            {
                Id = "input-room",
                Field = "roomId",
                Label = "频道房间号",
                InputType = "number",
                Placeholder = "请输入8位纯数字房间号",
                DefaultValue = "$state.savedRoomId",
                Command = "update_room"
            }
        };

        yield return new object[]
        {
            "Switch",
            new SwitchNode
            {
                Id = "switch-oled",
                Field = "oledEnabled",
                Label = "护屏开关",
                Value = "$state.isActive",
                Command = "set_oled_active"
            }
        };

        yield return new object[]
        {
            "Select",
            new SelectNode
            {
                Id = "sel-device",
                Field = "endpointId",
                Label = "输出设备",
                Value = "$state.currentEndpointId",
                Options = new List<SelectOption>
                {
                    new() { Label = "扬声器 (Realtek Audio)", Value = "endpoint-1" },
                    new() { Label = "耳机 (HyperX Cloud II)", Value = "endpoint-2" }
                },
                OptionsBinding = "$state.availableEndpoints",
                Command = "set_default_output"
            }
        };

        yield return new object[]
        {
            "Slider",
            new SliderNode
            {
                Id = "slider-vol",
                Field = "volume",
                Label = "主音量",
                Value = "$state.masterVolume",
                Min = 0,
                Max = 100,
                Step = 1,
                Unit = "%",
                Command = "set_volume"
            }
        };
    }

    [Theory]
    [MemberData(nameof(GetElevenStandardNodes))]
    public void StandardElevenNodes_RoundTripJsonSerialization_PreservesTypeAndStructure(string expectedType, UiNode originalNode)
    {
        // Act: Serialize to JSON
        var json = JsonSerializer.Serialize<UiNode>(originalNode, JsonOptions);

        // Assert type discriminator exists
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("type", out var typeProp), "JSON must contain 'type' discriminator.");
        Assert.Equal(expectedType, typeProp.GetString());

        // Act: Deserialize back to polymorphic UiNode
        var deserialized = JsonSerializer.Deserialize<UiNode>(json, JsonOptions);

        // Assert concrete type matching
        Assert.NotNull(deserialized);
        Assert.Equal(originalNode.GetType(), deserialized.GetType());
        Assert.Equal(originalNode.Id, deserialized.Id);
    }

    [Fact]
    public void UnknownNodeTypeDiscriminator_ThrowsJsonExceptionOnDeserialization()
    {
        var rawJson = "{\"type\":\"NonExistentWidget\",\"id\":\"w-1\",\"title\":\"Bad Widget\"}";

        Assert.Throws<JsonException>(() =>
        {
            JsonSerializer.Deserialize<UiNode>(rawJson, JsonOptions);
        });
    }

    [Fact]
    public void MissingTypeDiscriminator_ThrowsExceptionOnDeserializationOfAbstractClass()
    {
        var rawJson = "{\"id\":\"no-type\",\"label\":\"Test\"}";

        Assert.Throws<NotSupportedException>(() =>
        {
            JsonSerializer.Deserialize<UiNode>(rawJson, JsonOptions);
        });
    }

    [Fact]
    public void CompositeUiTree_RoundTripSerialization_PreservesNestedHierarchy()
    {
        // Given: Complex D-003 Media card hierarchy
        var root = new ColumnNode
        {
            Id = "media-card",
            Children = new List<UiNode>
            {
                new RowNode
                {
                    Id = "media-header",
                    Children = new List<UiNode>
                    {
                        new ImageNode { Id = "cover", Source = "$state.coverHash", Icon = "music", Size = "md" },
                        new ColumnNode
                        {
                            Id = "track-meta",
                            Children = new List<UiNode>
                            {
                                new TextNode { Id = "title", Value = "$state.title", Variant = "title" },
                                new TextNode { Id = "artist", Value = "$state.artist", Variant = "caption" }
                            }
                        }
                    }
                },
                new RowNode
                {
                    Id = "media-controls",
                    Justify = "space-around",
                    Children = new List<UiNode>
                    {
                        new ButtonNode { Id = "prev", Icon = "skip-prev", Command = "prev" },
                        new ButtonNode { Id = "play", Icon = "$state.playIcon", Command = "play_pause", Variant = "primary" },
                        new ButtonNode { Id = "next", Icon = "skip-next", Command = "next" }
                    }
                }
            }
        };

        var descriptor = new UiDescriptor { Root = root };
        var json = JsonSerializer.Serialize(descriptor, JsonOptions);

        var restored = JsonSerializer.Deserialize<UiDescriptor>(json, JsonOptions);
        Assert.NotNull(restored?.Root);
        var col = Assert.IsType<ColumnNode>(restored.Root);
        Assert.Equal(2, col.Children.Count);

        var headerRow = Assert.IsType<RowNode>(col.Children[0]);
        Assert.Equal(2, headerRow.Children.Count);
        Assert.IsType<ImageNode>(headerRow.Children[0]);
        var metaCol = Assert.IsType<ColumnNode>(headerRow.Children[1]);
        Assert.Equal(2, metaCol.Children.Count);

        var controlsRow = Assert.IsType<RowNode>(col.Children[1]);
        Assert.Equal(3, controlsRow.Children.Count);
        var playBtn = Assert.IsType<ButtonNode>(controlsRow.Children[1]);
        Assert.Equal("$state.playIcon", playBtn.Icon);
        Assert.Equal("play_pause", playBtn.Command);
    }

    [Theory]
    [InlineData("$state.volume", true, "volume")]
    [InlineData("$state.playback.title", true, "playback.title")]
    [InlineData("$state.endpoints[0].id", true, "endpoints[0].id")]
    [InlineData("$state.playPauseIcon", true, "playPauseIcon")]
    [InlineData("volume", false, null)]
    [InlineData("state.volume", false, null)]
    [InlineData("$prop.volume", false, null)]
    [InlineData("", false, null)]
    public void StateBindingSyntaxContract_DistinguishesDynamicPathFromLiteral(string expression, bool isDynamicBinding, string? expectedPath)
    {
        // Contract: Dynamic bindings start with "$state." followed by a valid path
        const string prefix = "$state.";
        var matches = expression.StartsWith(prefix, StringComparison.Ordinal) && expression.Length > prefix.Length;

        Assert.Equal(isDynamicBinding, matches);
        if (isDynamicBinding)
        {
            var extractedPath = expression[prefix.Length..];
            Assert.Equal(expectedPath, extractedPath);
        }
    }

    [Fact]
    public void ActionDefinitions_CommandWithInlineArgsAndConfirmContract()
    {
        var button = new ButtonNode
        {
            Command = "reboot_pc",
            ConfirmText = "此操作将强制重启主机，是否继续？",
            Args = new Dictionary<string, object> { ["delaySeconds"] = 10, ["force"] = true }
        };

        var json = JsonSerializer.Serialize<UiNode>(button, JsonOptions);
        var node = JsonSerializer.Deserialize<UiNode>(json, JsonOptions) as ButtonNode;

        Assert.NotNull(node);
        Assert.Equal("reboot_pc", node.Command);
        Assert.Equal("此操作将强制重启主机，是否继续？", node.ConfirmText);
        Assert.NotNull(node.Args);
    }

    [Fact]
    public void ActionDefinitions_FieldContractForFormAggregation()
    {
        // Contract: Controls with 'field' provide arguments to composite form submit buttons
        var section = new SectionNode
        {
            Id = "esports-config-form",
            Children = new List<UiNode>
            {
                new InputNode { Field = "yyRoomId", DefaultValue = "87362133" },
                new SelectNode { Field = "headphoneEndpoint", Value = "ep-headphone" },
                new SwitchNode { Field = "launchSteam", Value = true },
                new SliderNode { Field = "initialVolume", Value = 80 },
                new ButtonNode { Command = "enter_esports", Label = "应用并进入" }
            }
        };

        var json = JsonSerializer.Serialize<UiNode>(section, JsonOptions);
        var restored = JsonSerializer.Deserialize<UiNode>(json, JsonOptions) as SectionNode;

        Assert.NotNull(restored);
        var fields = restored.Children
            .Select(c => c switch
            {
                InputNode inp => inp.Field,
                SelectNode sel => sel.Field,
                SwitchNode sw => sw.Field,
                SliderNode sl => sl.Field,
                ButtonNode btn => btn.Field,
                _ => null
            })
            .Where(f => !string.IsNullOrEmpty(f))
            .ToList();

        Assert.Equal(new[] { "yyRoomId", "headphoneEndpoint", "launchSteam", "initialVolume" }, fields);
    }
}
