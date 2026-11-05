using System.Net;
using System.Net.Http.Json;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests.HostingTests;

public class SystemRestartEndpointTests : IClassFixture<EzWinHostFixture>
{
    private readonly HttpClient _client;

    public SystemRestartEndpointTests(EzWinHostFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task PostRestart_And_GetRestart_ReturnsStatus()
    {
        var postRes = await _client.PostAsJsonAsync("/api/v3/admin/system/restart", new HostRestartRequest
        {
            Reason = "Admin test restart"
        });

        Assert.Equal(HttpStatusCode.OK, postRes.StatusCode);
        var postDto = await postRes.Content.ReadFromJsonAsync<HostRestartResponse>();
        Assert.NotNull(postDto);
        Assert.True(postDto.Scheduled);
        Assert.Equal("Admin test restart", postDto.Reason);
        Assert.True(postDto.RestartCount >= 1);

        var getRes = await _client.GetAsync("/api/v3/admin/system/restart");
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        var getDto = await getRes.Content.ReadFromJsonAsync<HostRestartStatusResponse>();
        Assert.NotNull(getDto);
        Assert.True(getDto.IsRestartScheduled);
        Assert.Equal("Admin test restart", getDto.LastRestartReason);
        Assert.True(getDto.RestartCount >= 1);
    }
}
