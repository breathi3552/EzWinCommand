using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EzWin.PluginAbstractions;
using Json.Schema;
using Xunit;

namespace EzWin.Protocol.Tests;

public class PluginManifestAndSchemaValidationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Theory]
    [InlineData("ezwin.audio-device", "1.0.0", "音频设备", "EzWin.Plugin.AudioDevice.dll", true)]
    [InlineData("ezwin.media-playback", "2.1.0-beta", "媒体控制", "EzWin.Plugin.MediaPlayback.dll", true)]
    [InlineData("test.plugin-a", "0.9.0", "测试插件A", "TestPluginA.dll", true)]
    [InlineData("", "1.0.0", "无ID插件", "Plugin.dll", false)]
    [InlineData("   ", "1.0.0", "空白ID插件", "Plugin.dll", false)]
    [InlineData("ezwin.audio", "1.0.0", "无入口插件", "", false)]
    [InlineData("ezwin.audio", "1.0.0", "空白入口插件", "   ", false)]
    public void PluginManifest_RequiredFieldsValidationContract(
        string id, string version, string name, string entryAssembly, bool isValid)
    {
        var manifestJson = $$"""
        {
            "id": "{{id}}",
            "version": "{{version}}",
            "name": "{{name}}",
            "entryAssembly": "{{entryAssembly}}",
            "minHostVersion": "1.0.0"
        }
        """;

        var manifest = JsonSerializer.Deserialize<PluginManifest>(manifestJson, JsonOptions);
        Assert.NotNull(manifest);

        var hasValidId = !string.IsNullOrWhiteSpace(manifest.Id);
        var hasValidEntryAssembly = !string.IsNullOrWhiteSpace(manifest.EntryAssembly);
        var satisfiesContract = hasValidId && hasValidEntryAssembly;

        Assert.Equal(isValid, satisfiesContract);
    }

    [Theory]
    [InlineData("ezwin.audio-device", true)]
    [InlineData("ezwin.media-playback", true)]
    [InlineData("ezwin.oled-screen-saver", true)]
    [InlineData("ezwin.application-launcher", true)]
    [InlineData("ezwin.esports-mode", true)]
    [InlineData("test.plugin-a", true)]
    [InlineData("com.example.my-plugin-1", true)]
    [InlineData("AudioDevice", false)] // No uppercase permitted in package identifier
    [InlineData("ezwin audio", false)] // No spaces
    [InlineData("ezwin/audio", false)] // No path separators
    [InlineData("ezwin", false)] // Must be multi-segment dotted namespace
    public void PluginIdentifier_NamingConventionContract(string pluginId, bool isValidNamespace)
    {
        // Contract: Reverse-domain style dotted identifier: segments must be lowercase alphanumeric with hyphens
        var regex = new Regex(@"^[a-z0-9]+(\.[a-z0-9-]+)+$", RegexOptions.Compiled);
        var matches = regex.IsMatch(pluginId);

        Assert.Equal(isValidNamespace, matches);
    }

    [Theory]
    [InlineData("{\"volume\": 0}", true)]
    [InlineData("{\"volume\": 100}", true)]
    [InlineData("{\"volume\": 50}", true)]
    [InlineData("{\"volume\": -1}", false)]
    [InlineData("{\"volume\": 101}", false)]
    [InlineData("{\"volume\": \"50\"}", false)]
    [InlineData("{}", false)]
    [InlineData("{\"other\": 10}", false)]
    public void NumericBoundsSchema_EvaluatesLargeInputSpaceCorrectly(string inputJson, bool expectedValid)
    {
        // Given: Volume parameter JSON Schema [0, 100] integer
        const string schemaText = """
        {
            "type": "object",
            "properties": {
                "volume": {
                    "type": "integer",
                    "minimum": 0,
                    "maximum": 100
                }
            },
            "required": ["volume"]
        }
        """;

        var schema = JsonSchema.FromText(schemaText);
        var jsonNode = JsonNode.Parse(inputJson);

        var result = schema.Evaluate(jsonNode, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List
        });

        Assert.Equal(expectedValid, result.IsValid);
    }

    [Theory]
    [InlineData("{\"role\": \"Console\"}", true)]
    [InlineData("{\"role\": \"Multimedia\"}", true)]
    [InlineData("{\"role\": \"Communications\"}", true)]
    [InlineData("{\"role\": \"Gaming\"}", false)]
    [InlineData("{\"role\": \"console\"}", false)] // Case-sensitive enum
    [InlineData("{\"role\": 123}", false)]
    [InlineData("{}", false)]
    public void EnumSchema_EvaluatesAllowedValuesStrictly(string inputJson, bool expectedValid)
    {
        const string schemaText = """
        {
            "type": "object",
            "properties": {
                "role": {
                    "type": "string",
                    "enum": ["Console", "Multimedia", "Communications"]
                }
            },
            "required": ["role"]
        }
        """;

        var schema = JsonSchema.FromText(schemaText);
        var jsonNode = JsonNode.Parse(inputJson);

        var result = schema.Evaluate(jsonNode, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List
        });

        Assert.Equal(expectedValid, result.IsValid);
    }

    [Theory]
    [InlineData("{\"code\": \"1234\"}", true)]
    [InlineData("{\"code\": \"0000\"}", true)]
    [InlineData("{\"code\": \"9999\"}", true)]
    [InlineData("{\"code\": \"123\"}", false)] // 3 digits
    [InlineData("{\"code\": \"12345\"}", false)] // 5 digits
    [InlineData("{\"code\": \"12ab\"}", false)] // Non-digits
    [InlineData("{\"code\": \" 123\"}", false)]
    [InlineData("{\"code\": \"123 \"}", false)]
    [InlineData("{}", false)]
    public void FourDigitCodePatternSchema_MatchesStrictAsciiDigitsOnly(string inputJson, bool expectedValid)
    {
        const string schemaText = """
        {
            "type": "object",
            "properties": {
                "code": {
                    "type": "string",
                    "pattern": "^\\d{4}$"
                }
            },
            "required": ["code"]
        }
        """;

        var schema = JsonSchema.FromText(schemaText);
        var jsonNode = JsonNode.Parse(inputJson);

        var result = schema.Evaluate(jsonNode, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List
        });

        Assert.Equal(expectedValid, result.IsValid);
    }

    [Theory]
    [InlineData("{\"whitelist\": []}", true)]
    [InlineData("{\"whitelist\": [{\"id\": \"notepad\", \"path\": \"notepad.exe\"}]}", true)]
    [InlineData("{\"whitelist\": [{\"id\": \"calc\", \"path\": \"calc.exe\"}, {\"id\": \"steam\", \"path\": \"steam://\"}]}", true)]
    [InlineData("{\"whitelist\": [{\"id\": \"notepad\"}]}", false)] // missing required 'path'
    [InlineData("{\"whitelist\": [{\"path\": \"notepad.exe\"}]}", false)] // missing required 'id'
    [InlineData("{\"whitelist\": \"not-an-array\"}", false)]
    [InlineData("{\"whitelist\": [], \"extraProperty\": 123}", false)] // additionalProperties false
    [InlineData("{}", false)]
    public void ObjectArrayWhitelistSchema_EnforcesStrictItemStructureAndAdditionalProperties(string inputJson, bool expectedValid)
    {
        const string schemaText = """
        {
            "type": "object",
            "properties": {
                "whitelist": {
                    "type": "array",
                    "items": {
                        "type": "object",
                        "properties": {
                            "id": { "type": "string" },
                            "path": { "type": "string" }
                        },
                        "required": ["id", "path"]
                    }
                }
            },
            "required": ["whitelist"],
            "additionalProperties": false
        }
        """;

        var schema = JsonSchema.FromText(schemaText);
        var jsonNode = JsonNode.Parse(inputJson);

        var result = schema.Evaluate(jsonNode, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List
        });

        Assert.Equal(expectedValid, result.IsValid);
    }
}
