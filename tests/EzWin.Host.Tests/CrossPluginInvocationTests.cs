using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests;

public class CrossPluginInvocationTests : IClassFixture<EzWinHostFixture>
{
    private readonly HttpClient _client;

    public CrossPluginInvocationTests(EzWinHostFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task InvokeCommandAsync_CanCallAnotherPluginAndReceiveResult()
    {
        var payload = new StringContent(
            """{"a": 15, "b": 25}""",
            Encoding.UTF8,
            "application/json");

        var response = await _client.PostAsync("/api/v3/commands/test.plugin-a/call_plugin_b", payload);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.NotNull(result.Data);

        var json = JsonSerializer.Serialize(result.Data);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(40.0, doc.RootElement.GetProperty("sum").GetDouble());
    }
}
