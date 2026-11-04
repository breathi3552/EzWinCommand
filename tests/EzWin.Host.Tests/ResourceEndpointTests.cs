using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests;

public class ResourceEndpointTests : IClassFixture<EzWinHostFixture>
{
    private readonly HttpClient _client;

    public ResourceEndpointTests(EzWinHostFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task GetResource_ReturnsBinaryDataAndImmutableCacheHeader_WhenExists()
    {
        var rawContent = "Hello EzWin Binary Resource Artwork 12345!";
        var rawBytes = Encoding.UTF8.GetBytes(rawContent);
        var expectedHash = Convert.ToHexString(SHA256.HashData(rawBytes)).ToLowerInvariant();

        var regResp = await _client.PostAsJsonAsync("/api/v3/commands/test.plugin-a/register_resource", new
        {
            content = rawContent,
            contentType = "text/plain; charset=utf-8"
        });
        Assert.Equal(HttpStatusCode.OK, regResp.StatusCode);

        var regResult = await regResp.Content.ReadFromJsonAsync<CommandExecutionResponse>();
        Assert.NotNull(regResult);
        Assert.True(regResult.Success);
        var dataJson = JsonSerializer.Serialize(regResult.Data);
        using var doc = JsonDocument.Parse(dataJson);
        var hash = doc.RootElement.GetProperty("hash").GetString();
        Assert.Equal(expectedHash, hash);

        // Fetch resource from /api/v3/resources/{hash}
        var getResp = await _client.GetAsync($"/api/v3/resources/{hash}");
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        Assert.Equal("text/plain", getResp.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", getResp.Content.Headers.ContentType?.CharSet);

        // Assert Cache-Control header: public, max-age=31536000, immutable
        var cacheControl = getResp.Headers.CacheControl;
        Assert.NotNull(cacheControl);
        Assert.True(cacheControl.Public);
        Assert.Equal(TimeSpan.FromSeconds(31536000), cacheControl.MaxAge);
        Assert.Contains(getResp.Headers.GetValues("Cache-Control"), h => h.Contains("immutable"));

        var downloadedBytes = await getResp.Content.ReadAsByteArrayAsync();
        Assert.Equal(rawBytes, downloadedBytes);
    }

    [Fact]
    public async Task GetResource_Returns404_WhenNotFound()
    {
        var nonExistentHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
        var getResp = await _client.GetAsync($"/api/v3/resources/{nonExistentHash}");
        Assert.Equal(HttpStatusCode.NotFound, getResp.StatusCode);
    }
}
