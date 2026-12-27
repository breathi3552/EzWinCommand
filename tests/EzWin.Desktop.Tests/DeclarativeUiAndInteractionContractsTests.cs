using System.Net;
using EzWin.Desktop.Renderer;
using EzWin.Desktop.Tests.Fakes;
using EzWin.Desktop.ViewModels;
using Xunit;

namespace EzWin.Desktop.Tests;

public class DeclarativeUiAndInteractionContractsTests
{
    [Fact]
    public async Task VolumeDragCoalescesPendingValuesAndRollsBackARejectedFinalValue()
    {
        const string command = "/api/v3/commands/local.audio/set_volume";
        using var host = new HostBoundary();
        host.Get("/api/v3/catalog", """
            {"plugins":[{"id":"local.audio","ui":{"root":
              {"type":"Slider","value":"$state.volume","field":"volume","command":"set_volume","step":1,"unit":"%"}
            }}]}
            """);
        host.Get("/api/v3/state", """{"revision":1,"states":{"local.audio":{"volume":40}}}""");
        var first = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Route(HttpMethod.Post, command, _ => { sent.TrySetResult(); return first.Task; });
        var dashboard = new ControlDashboardViewModel(host.Client);
        await dashboard.InitializeAsync();
        var volume = Assert.IsType<SliderElementModel>(Assert.Single(dashboard.Cards).UiModel);

        volume.OnDragStart();
        volume.OnDragDelta(60);
        await sent.Task.WaitAsync(HostBoundary.Deadline);
        Assert.Equal(60, volume.CurrentValue);
        host.Reply(HttpMethod.Post, command, """{"success":false,"errorCode":"DEVICE_BUSY","message":"Device is busy"}""", HttpStatusCode.Conflict);
        volume.OnDragDelta(74);
        var ended = volume.OnDragEndAsync(89.4);
        first.SetResult(HostBoundary.Json("""{"success":true}"""));

        Assert.Equal("DEVICE_BUSY", (await ended.WaitAsync(HostBoundary.Deadline))?.ErrorCode);
        Assert.Collection(host.Requests(HttpMethod.Post, command),
            request => request.AssertJson("""{"volume":60}"""),
            request => request.AssertJson("""{"volume":89}"""));
        Assert.Equal(40, volume.CurrentValue);
    }

    [Fact]
    public async Task DeviceSelectionUsesEndpointIdsAndOnlyChangesOnAuthoritativeState()
    {
        const string command = "/api/v3/commands/local.audio/set_output";
        using var host = new HostBoundary();
        host.Get("/api/v3/catalog", """
            {"plugins":[{"id":"local.audio","ui":{"root":
              {"type":"Select","value":"$state.current","optionsBinding":"$state.endpoints","field":"endpointId","command":"set_output"}
            }}]}
            """);
        host.Get("/api/v3/state", """
            {"revision":1,"states":{"local.audio":{"current":"spk-0","endpoints":[
              {"id":"spk-0","name":"Speakers"},{"id":"hph-9","name":"Headphones"}
            ]}}}
            """);
        host.Reply(HttpMethod.Post, command, """{"success":true}""");
        using var window = new MainWindowViewModel(host.Client);
        await window.InitializeAsync();
        using var stream = await host.ConnectionAsync();
        var select = Assert.IsType<SelectElementModel>(Assert.Single(window.Dashboard.Cards).UiModel);

        Assert.True((await select.SelectAsync(select.Options.Single(option => option.Label == "Headphones").Value))?.Success);
        Assert.Equal("spk-0", select.SelectedValue);
        stream.Send("state.changed", """
            {"revision":2,"pluginId":"local.audio","state":{"current":"hph-9","endpoints":[
              {"id":"spk-0","name":"Speakers"},{"id":"hph-9","name":"Headphones"}
            ]}}
            """.ReplaceLineEndings(" "));
        await stream.AfterFramesAsync();
        Assert.Equal("hph-9", select.SelectedValue);

        host.Reply(HttpMethod.Post, command, """{"success":false,"errorCode":"DEVICE_NOT_FOUND"}""", HttpStatusCode.NotFound);
        Assert.Equal("DEVICE_NOT_FOUND", (await select.SelectAsync("spk-0"))?.ErrorCode);
        Assert.Equal("hph-9", select.SelectedValue);
        Assert.Collection(host.Requests(HttpMethod.Post, command),
            request => request.AssertJson("""{"endpointId":"hph-9"}"""),
            request => request.AssertJson("""{"endpointId":"spk-0"}"""));
    }

    [Fact]
    public async Task WireContract_FormCommand()
    {
        var sample = Wire.Read("FormCommand");
        var request = sample["request"]!;
        var path = (string)request["path"]!;
        using var host = new HostBoundary();
        host.Get("/api/v3/catalog", $$"""{"plugins":[{{sample["plugin"]!.ToJsonString()}}]}""");
        host.Get("/api/v3/state", """{"revision":1,"states":{}}""");
        host.Reply(HttpMethod.Post, path, sample["response"]!.ToJsonString());
        var dashboard = new ControlDashboardViewModel(host.Client);
        await dashboard.InitializeAsync();
        var form = Assert.Single(dashboard.Cards).UiModel!;
        form.FindDescendant<InputElementModel>()!.CurrentText = (string)sample["input"]!;
        Assert.True((await form.FindDescendant<ButtonElementModel>()!.ConfirmAndExecuteAsync())?.Success);
        Assert.Single(host.Requests(HttpMethod.Post, path)).AssertJson(request["body"]!.ToJsonString());
    }

    [Fact]
    public async Task FormActionSendsEditedInputAndResolvedStateInTheSameCommand()
    {
        const string command = "/api/v3/commands/local.launcher/launch";
        using var host = new HostBoundary();
        host.Get("/api/v3/catalog", """
            {"plugins":[{"id":"local.launcher","ui":{"root":{"type":"Column","children":[
              {"type":"Input","field":"name","defaultValue":"$state.defaultApp"},
              {"type":"Switch","field":"minimized","value":"$state.minimized"},
              {"type":"Button","command":"launch"}
            ]}}}]}
            """);
        host.Get("/api/v3/state", """{"revision":1,"states":{"local.launcher":{"defaultApp":"Editor","minimized":true}}}""");
        host.Reply(HttpMethod.Post, command, """{"success":true}""");
        var dashboard = new ControlDashboardViewModel(host.Client);
        await dashboard.InitializeAsync();
        var form = Assert.Single(dashboard.Cards).UiModel!;
        var input = Assert.IsType<InputElementModel>(form.FindDescendant<InputElementModel>(_ => true));
        var launch = Assert.IsType<ButtonElementModel>(form.FindDescendant<ButtonElementModel>(_ => true));

        Assert.True((await launch.ConfirmAndExecuteAsync())?.Success);
        input.CurrentText = "Calculator";
        Assert.True((await launch.ConfirmAndExecuteAsync())?.Success);

        Assert.Collection(host.Requests(HttpMethod.Post, command),
            request => request.AssertJson("""{"name":"Editor","minimized":true}"""),
            request => request.AssertJson("""{"name":"Calculator","minimized":true}"""));
    }

    [Fact]
    public async Task RejectedMediaCommandIsVisibleAndNextSuccessClearsTheError()
    {
        const string command = "/api/v3/commands/local.player/pause";
        using var host = new HostBoundary();
        host.Get("/api/v3/catalog", """
            {"plugins":[{"id":"local.player","name":"Player","ui":{"root":{"type":"Button","command":"pause"}}}]}
            """);
        host.Reply(HttpMethod.Post, command, """{"success":false,"message":"No active player","errorCode":"NO_SESSION"}""", HttpStatusCode.Conflict);
        var dashboard = new ControlDashboardViewModel(host.Client);
        await dashboard.InitializeAsync();
        var pause = Assert.IsType<ButtonElementModel>(Assert.Single(dashboard.Cards).UiModel);

        Assert.Equal("NO_SESSION", (await pause.ConfirmAndExecuteAsync())?.ErrorCode);
        Assert.Contains("No active player", dashboard.LastErrorMessage);

        host.Reply(HttpMethod.Post, command, """{"success":true}""");
        Assert.True((await pause.ConfirmAndExecuteAsync())?.Success);
        Assert.False(dashboard.HasError);
    }
}
