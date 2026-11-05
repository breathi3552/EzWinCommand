using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EzWin.Protocol;
using TestPluginA;
using Xunit;

namespace EzWin.Host.Tests;

public class ClientDisconnectTests : IClassFixture<EzWinHostFixture>
{
    private readonly HttpClient _client;

    public ClientDisconnectTests(EzWinHostFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task ClientDisconnect_DoesNotCancelServerSideExecution()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"ezwin-test-{Guid.NewGuid()}.tmp");
        if (File.Exists(tempFile)) File.Delete(tempFile);

        try
        {
            // Warm up TestServer and plugin initialization before starting the client disconnect timer
            var warmup = await _client.GetAsync("/api/v3/identity");
            warmup.EnsureSuccessStatusCode();

            using var clientCts = new CancellationTokenSource();
            // Client cancels its HTTP request after 150 milliseconds (well before the 400ms server task finishes)
            clientCts.CancelAfter(TimeSpan.FromMilliseconds(150));

            var escapedPath = JsonSerializer.Serialize(tempFile);
            var payload = new StringContent(
                $$"""{"completionFile": {{escapedPath}}}""",
                Encoding.UTF8,
                "application/json");

            // The client experiences an aborted/canceled HTTP request
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await _client.PostAsync("/api/v3/commands/test.plugin-a/long_running", payload, clientCts.Token);
            });

            // But the server command continues running to completion in the background (400ms delay in plugin)
            await Task.Delay(800);

            Assert.True(File.Exists(tempFile), "Server-side command execution was unexpectedly canceled by client disconnect!");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
