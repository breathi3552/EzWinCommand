using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace EzWin.Host.Tests;

public class CatalogWireTests
{
    [Fact]
    public async Task PublishedCard_ProvidesStateBindingAndExecutableCommandWithFixedAndUserArguments()
    {
        using var host = new TestHostFixture();
        host.DeployPlugin("sample.plugin-a");
        using var client = host.CreateLoopbackClient();

        // 按独立客户端看到的 JSON 读取，避免共用 DTO 时两端一起改名仍通过。
        var catalog = await client.GetFromJsonAsync<JsonElement>("/api/v3/catalog");
        var plugin = catalog.GetProperty("plugins").EnumerateArray()
            .Single(p => p.GetProperty("id").GetString() == "sample.plugin-a");
        var root = plugin.GetProperty("ui").GetProperty("root");
        Assert.Equal("Section", root.GetProperty("type").GetString());
        JsonElement Control(string type) => root.GetProperty("children").EnumerateArray()
            .Single(node => node.GetProperty("type").GetString() == type);
        Assert.Equal("$state.status", Control("Text").GetProperty("value").GetString());

        var button = Control("Button");
        var args = button.GetProperty("args").Deserialize<Dictionary<string, object>>()!;
        args[Control("Input").GetProperty("field").GetString()!] = "你好";
        using var response = await client.PostAsJsonAsync(
            $"/api/v3/commands/{plugin.GetProperty("id")}/{button.GetProperty("command")}", args);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("你好你好", result.GetProperty("data").GetProperty("reply").GetString());
    }
}
