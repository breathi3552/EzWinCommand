using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace EzWin.Host.Tests;

public class CatalogWireTests
{
    private static async Task AssertCatalogAsync(HttpClient client, JsonNode sample)
    {
        var catalog = await client.GetFromJsonAsync<JsonNode>("/api/v3/catalog");
        var plugin = Assert.Single(catalog!["plugins"]!.AsArray());
        Wire.AssertIncludes(plugin!, sample["plugin"]!);
    }

    [Fact]
    public async Task WireContract_FormCommand()
    {
        var sample = Wire.Read("FormCommand");
        using var host = new TestHostFixture();
        host.DeployPlugin("sample.plugin-a");
        using var client = host.CreateLoopbackClient();
        await AssertCatalogAsync(client, sample);

        var request = sample["request"]!;
        using var message = new HttpRequestMessage(new HttpMethod((string)request["method"]!), (string)request["path"]!)
        {
            Content = JsonContent.Create(request["body"])
        };
        using var response = await client.SendAsync(message);
        Wire.AssertIncludes(await response.JsonAsync(), sample["response"]!);
    }

    [Fact]
    public async Task WireContract_ParameterlessCommand()
    {
        var sample = Wire.Read("ParameterlessCommand");
        // 只读加载构建产物；插件序列化缓存可以在测试进程退出前一直持有 DLL。
        using var host = new TestHostFixture(new Dictionary<string, string?>
        {
            ["Plugins:Directory"] = Path.Combine(AppContext.BaseDirectory, "contract-plugins")
        });
        using var client = host.CreateLoopbackClient();
        await AssertCatalogAsync(client, sample);
        var snapshot = await client.GetFromJsonAsync<JsonNode>("/api/v3/state");
        Wire.AssertIncludes(snapshot!["states"]!["ezwin.esports-mode"]!, sample["initial"]!);

        // 空请求应到达插件的房间号校验，不执行音频切换或启动游戏。
        var request = sample["request"]!.AsObject();
        Assert.False(request.ContainsKey("body"));
        var path = (string)request["path"]!;
        using var message = new HttpRequestMessage(new HttpMethod((string)request["method"]!), path);
        using var response = await client.SendAsync(message);
        Wire.AssertIncludes(await response.JsonAsync(), sample["unconfigured"]!);
        using var invalid = await client.PostAsync(path, new StringContent("null", System.Text.Encoding.UTF8, "application/json"));
        var error = await invalid.JsonAsync(System.Net.HttpStatusCode.BadRequest);
        Assert.Equal("INVALID_ARGUMENTS", (string?)error["errorCode"]);
    }

    [Fact]
    public async Task WireContract_StateChanged()
    {
        var sample = Wire.Read("StateChanged");
        using var host = new TestHostFixture();
        host.DeployPlugin("sample.plugin-a");
        using var client = host.CreateLoopbackClient();
        var snapshot = await client.GetFromJsonAsync<JsonNode>("/api/v3/state");
        var revision = (long)snapshot!["revision"]!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var events = await HostEvents.OpenAsync(client, deadline.Token, revision);
        using var publish = await client.PluginCommandAsync("sample.plugin-a", "publish", """{"status":"updated"}""", deadline.Token);
        publish.EnsureSuccessStatusCode();
        var frame = await events.ReadAsync(deadline.Token);
        Assert.NotNull(frame);
        Assert.Equal((string?)sample["event"], frame.Type);
        Assert.Equal(revision + 1, frame.Revision);
        // 样本使用示例修订号，真实值取决于宿主启动时发布了几次状态。
        sample["data"]!["revision"] = revision + 1;
        Wire.AssertIncludes(frame.Payload, sample["data"]!);
    }
}
