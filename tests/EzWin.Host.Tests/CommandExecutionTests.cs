using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests;

public class CommandExecutionTests : IClassFixture<EzWinHostFixture>
{
    private readonly HttpClient _client;

    public CommandExecutionTests(EzWinHostFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task ExecuteCommand_ValidParameters_ReturnsSuccessResult()
    {
        var payload = new StringContent(
            """{"message": "Hello", "count": 2}""",
            Encoding.UTF8,
            "application/json");

        var response = await _client.PostAsync("/api/v3/commands/test.plugin-a/echo", payload);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.NotNull(result.Data);

        var json = JsonSerializer.Serialize(result.Data);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("HelloHello", doc.RootElement.GetProperty("reply").GetString());
    }

    [Fact]
    public async Task ExecuteCommand_MissingRequiredParameter_FailsSchemaValidationWithBadRequest()
    {
        // "message" is required by the schema; sending only count must fail
        var payload = new StringContent(
            """{"count": 2}""",
            Encoding.UTF8,
            "application/json");

        var response = await _client.PostAsync("/api/v3/commands/test.plugin-a/echo", payload);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
        Assert.Contains("required", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExecuteCommand_InvalidTypeParameter_FailsSchemaValidationWithBadRequest()
    {
        // "count" must be an integer >= 1; passing string violates schema
        var payload = new StringContent(
            """{"message": "test", "count": "not-an-integer"}""",
            Encoding.UTF8,
            "application/json");

        var response = await _client.PostAsync("/api/v3/commands/test.plugin-a/echo", payload);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal("INVALID_ARGUMENTS", result.ErrorCode);
    }

    [Fact]
    public async Task ExecuteCommand_NonExistentPlugin_ReturnsNotFound()
    {
        var response = await _client.PostAsync("/api/v3/commands/nonexistent-plugin/echo", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal("PLUGIN_NOT_FOUND", result.ErrorCode);
    }

    [Fact]
    public async Task ExecuteCommand_NonExistentCommand_ReturnsNotFound()
    {
        var response = await _client.PostAsync("/api/v3/commands/test.plugin-a/nonexistent-cmd", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal("COMMAND_NOT_FOUND", result.ErrorCode);
    }

    [Fact]
    public async Task ExecuteCommand_WhenExceedsTimeout_ReturnsGatewayTimeout()
    {
        var response = await _client.PostAsync("/api/v3/commands/test.plugin-a/timeout_test", null);
        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal("TIMEOUT", result.ErrorCode);
    }
}
