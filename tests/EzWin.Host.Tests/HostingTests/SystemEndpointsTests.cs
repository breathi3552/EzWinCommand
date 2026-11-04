using System.Net;
using System.Net.Http.Json;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests.HostingTests;

public class SystemEndpointsTests : IClassFixture<EzWinHostFixture>
{
    private readonly HttpClient _client;

    public SystemEndpointsTests(EzWinHostFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task GetStartup_ReturnsOkAndValidDto()
    {
        var response = await _client.GetAsync("/api/v3/admin/system/startup");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var status = await response.Content.ReadFromJsonAsync<StartupStatusDto>();
        Assert.NotNull(status);
    }

    [Fact]
    public async Task PostStartup_UpdatesStartupState()
    {
        var postResponse = await _client.PostAsJsonAsync("/api/v3/admin/system/startup", new StartupUpdateRequest
        {
            Enabled = true
        });
        Assert.Equal(HttpStatusCode.OK, postResponse.StatusCode);

        var status = await postResponse.Content.ReadFromJsonAsync<StartupStatusDto>();
        Assert.NotNull(status);
        Assert.True(status.IsEnabled);

        var disableResponse = await _client.PostAsJsonAsync("/api/v3/admin/system/startup", new StartupUpdateRequest
        {
            Enabled = false
        });
        Assert.Equal(HttpStatusCode.OK, disableResponse.StatusCode);

        var disabledStatus = await disableResponse.Content.ReadFromJsonAsync<StartupStatusDto>();
        Assert.NotNull(disabledStatus);
        Assert.False(disabledStatus.IsEnabled);
    }

    [Fact]
    public async Task GetFirewall_ReturnsOkAndValidDto()
    {
        var response = await _client.GetAsync("/api/v3/admin/system/firewall");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var status = await response.Content.ReadFromJsonAsync<FirewallStatusDto>();
        Assert.NotNull(status);
        Assert.Equal(8080, status.Port);
    }

    [Fact]
    public async Task PostFirewall_ConfiguresRulesAndReturnsResults()
    {
        var postResponse = await _client.PostAsJsonAsync("/api/v3/admin/system/firewall", new FirewallConfigureRequest
        {
            Port = 8080,
            ConfigureTcp = true,
            ConfigureMdns = true
        });
        Assert.Equal(HttpStatusCode.OK, postResponse.StatusCode);

        var response = await postResponse.Content.ReadFromJsonAsync<FirewallConfigureResponse>();
        Assert.NotNull(response);
        Assert.NotEmpty(response.Results);
    }
}
