using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests;

public class PluginConfigTests : IDisposable
{
    private readonly TestHostEnvironment _env;

    public PluginConfigTests()
    {
        _env = new TestHostEnvironment();
    }

    public void Dispose()
    {
        _env.Dispose();
    }

    [Fact]
    public async Task AdminPluginConfig_GetAndPut_ValidatesSchema_AndPersistsAndHotReloads()
    {
        using var factory = _env.CreateFactory();
        var client = factory.CreateClient();

        // 1. Initial GET /api/v3/admin/plugins/test.plugin-a/config
        var getRes = await client.GetAsync("/api/v3/admin/plugins/test.plugin-a/config");
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        var initialContent = await getRes.Content.ReadAsStringAsync();
        Assert.True(string.IsNullOrWhiteSpace(initialContent) || initialContent.Trim() == "{}");

        // 2. PUT with invalid schema: missing required "serverUrl"
        var invalidJson = """{ "intervalSeconds": 5 }""";
        var putInvalidRes = await client.PutAsync(
            "/api/v3/admin/plugins/test.plugin-a/config",
            new StringContent(invalidJson, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, putInvalidRes.StatusCode);

        // Verify config file was NOT created
        var configFile = Path.Combine(_env.ConfigDir, "test.plugin-a.json");
        Assert.False(File.Exists(configFile));

        // 3. PUT with valid config
        var validJson = """
        {
          "serverUrl": "https://api.ezwin.local",
          "intervalSeconds": 15
        }
        """;
        var putValidRes = await client.PutAsync(
            "/api/v3/admin/plugins/test.plugin-a/config",
            new StringContent(validJson, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, putValidRes.StatusCode);

        // 4. Verify file was persisted atomically in data/config/<plugin-id>.json
        Assert.True(File.Exists(configFile));
        var persistedText = File.ReadAllText(configFile);
        var parsedNode = JsonNode.Parse(persistedText);
        Assert.NotNull(parsedNode);
        Assert.Equal("https://api.ezwin.local", parsedNode["serverUrl"]?.GetValue<string>());
        Assert.Equal(15, parsedNode["intervalSeconds"]?.GetValue<int>());

        // Verify config is NOT located inside the plugin code directory
        var pluginCodeDir = Path.Combine(_env.PluginsDir, "test.plugin-a");
        Assert.False(File.Exists(Path.Combine(pluginCodeDir, "test.plugin-a.json")));

        // 5. Verify hot reload: IPluginHostContext.GetConfigJson() returns updated config via get_config command
        var cmdRes = await client.PostAsync("/api/v3/commands/test.plugin-a/get_config", null);
        Assert.Equal(HttpStatusCode.OK, cmdRes.StatusCode);
        var cmdResult = await cmdRes.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(cmdResult);
        Assert.True(cmdResult.Success);
        var resDataNode = JsonSerializer.SerializeToNode(cmdResult.Data);
        var configStr = resDataNode?["config"]?.GetValue<string>();
        Assert.NotNull(configStr);
        var runtimeParsed = JsonNode.Parse(configStr);
        Assert.Equal("https://api.ezwin.local", runtimeParsed?["serverUrl"]?.GetValue<string>());

        // 6. Verify subsequent GET returns the new config
        getRes = await client.GetAsync("/api/v3/admin/plugins/test.plugin-a/config");
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        var returnedJson = await getRes.Content.ReadAsStringAsync();
        var returnedNode = JsonNode.Parse(returnedJson);
        Assert.Equal("https://api.ezwin.local", returnedNode?["serverUrl"]?.GetValue<string>());
    }

    [Fact]
    public async Task HostStartup_PreloadsExistingPluginConfig_BeforeInitialization()
    {
        // 1. Pre-create config file in data/config/test.plugin-a.json
        var configFile = Path.Combine(_env.ConfigDir, "test.plugin-a.json");
        var existingConfig = """
        {
          "serverUrl": "https://preloaded.ezwin.local",
          "intervalSeconds": 30
        }
        """;
        File.WriteAllText(configFile, existingConfig);

        // 2. Start host
        using var factory = _env.CreateFactory();
        var client = factory.CreateClient();

        // 3. Verify get_config command immediately returns preloaded config
        var cmdRes = await client.PostAsync("/api/v3/commands/test.plugin-a/get_config", null);
        Assert.Equal(HttpStatusCode.OK, cmdRes.StatusCode);
        var cmdResult = await cmdRes.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(cmdResult);
        Assert.True(cmdResult.Success);
        var resDataNode = JsonSerializer.SerializeToNode(cmdResult.Data);
        var configStr = resDataNode?["config"]?.GetValue<string>();
        Assert.NotNull(configStr);
        var runtimeParsed = JsonNode.Parse(configStr);
        Assert.Equal("https://preloaded.ezwin.local", runtimeParsed?["serverUrl"]?.GetValue<string>());
    }
}
