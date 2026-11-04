using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Host.Tests;

public class StateSnapshotTests : IClassFixture<EzWinHostFixture>
{
    private readonly HttpClient _client;

    public StateSnapshotTests(EzWinHostFixture fixture)
    {
        _client = fixture.CreateClient();
    }

    [Fact]
    public async Task GetState_ReturnsGlobalSnapshotAndMonotonicRevision()
    {
        var response = await _client.GetAsync("/api/v3/state");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var snapshot = await response.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(snapshot);
        Assert.True(snapshot.Revision >= 2, $"Expected revision >= 2 from init, got {snapshot.Revision}");
        Assert.True(snapshot.States.ContainsKey("test.plugin-a"), "Expected test.plugin-a in states");
        Assert.True(snapshot.States.ContainsKey("test.plugin-b"), "Expected test.plugin-b in states");

        var stateA = JsonSerializer.Serialize(snapshot.States["test.plugin-a"]);
        Assert.Contains("ready", stateA);
    }

    [Fact]
    public async Task PublishState_MonotonicallyIncrementsRevisionAndUpdatesSnapshot()
    {
        var initialResp = await _client.GetAsync("/api/v3/state");
        var initialSnapshot = await initialResp.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(initialSnapshot);
        var initialRevision = initialSnapshot.Revision;

        // Publish new state on plugin A
        var cmdResp1 = await _client.PostAsJsonAsync("/api/v3/commands/test.plugin-a/publish_state", new
        {
            count = 42,
            mode = "turbo"
        });
        Assert.Equal(HttpStatusCode.OK, cmdResp1.StatusCode);

        var snapResp1 = await _client.GetAsync("/api/v3/state");
        var snap1 = await snapResp1.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(snap1);
        Assert.True(snap1.Revision > initialRevision, $"Revision {snap1.Revision} should be > {initialRevision}");

        var stateA = JsonSerializer.Serialize(snap1.States["test.plugin-a"]);
        Assert.Contains("turbo", stateA);
        Assert.Contains("42", stateA);

        // Publish new state on plugin B
        var cmdResp2 = await _client.PostAsJsonAsync("/api/v3/commands/test.plugin-b/publish_state", new
        {
            metric = 99
        });
        Assert.Equal(HttpStatusCode.OK, cmdResp2.StatusCode);

        var snapResp2 = await _client.GetAsync("/api/v3/state");
        var snap2 = await snapResp2.Content.ReadFromJsonAsync<StateSnapshotResponse>();
        Assert.NotNull(snap2);
        Assert.True(snap2.Revision > snap1.Revision, $"Revision {snap2.Revision} should be > {snap1.Revision}");

        var stateB = JsonSerializer.Serialize(snap2.States["test.plugin-b"]);
        Assert.Contains("99", stateB);

        // Plugin A state should still be retained from previous update
        var retainedA = JsonSerializer.Serialize(snap2.States["test.plugin-a"]);
        Assert.Contains("turbo", retainedA);
    }
}
