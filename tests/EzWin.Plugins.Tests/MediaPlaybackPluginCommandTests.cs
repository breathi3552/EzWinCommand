using EzWin.Plugin.MediaPlayback;
using EzWin.Plugin.MediaPlayback.Internal;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class MediaPlaybackPluginCommandTests
{
    [Theory]
    [InlineData("play_pause")]
    [InlineData("previous")]
    [InlineData("next")]
    public async Task ExecuteAsync_WhenNoActiveSession_ReturnsFail(string commandId)
    {
        var backend = new FakeMediaSessionBackend();
        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var result = await plugin.ExecuteAsync(commandId, null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("NO_ACTIVE_SESSION", result.ErrorCode);
    }

    [Theory]
    [InlineData("play_pause")]
    [InlineData("previous")]
    [InlineData("next")]
    public async Task ExecuteAsync_WhenSessionActiveAndAccepted_ReturnsSuccess(string commandId)
    {
        var backend = new FakeMediaSessionBackend();
        backend.Sessions.Add(new MediaSessionInfo("session-1", "app.music", MediaPlaybackStatus.Playing, "Track", "Artist"));

        var recordedCommands = new List<string>();
        backend.PlayPauseHandler = _ => { recordedCommands.Add("play_pause"); return Task.FromResult(true); };
        backend.PreviousHandler = _ => { recordedCommands.Add("previous"); return Task.FromResult(true); };
        backend.NextHandler = _ => { recordedCommands.Add("next"); return Task.FromResult(true); };

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var result = await plugin.ExecuteAsync(commandId, null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains(commandId, recordedCommands);
    }

    [Theory]
    [InlineData("play_pause")]
    [InlineData("previous")]
    [InlineData("next")]
    public async Task ExecuteAsync_WhenPlayerRejects_ReturnsFail(string commandId)
    {
        var backend = new FakeMediaSessionBackend();
        backend.Sessions.Add(new MediaSessionInfo("session-1", "app.music", MediaPlaybackStatus.Playing, "Track", "Artist"));

        backend.PlayPauseHandler = _ => Task.FromResult(false);
        backend.PreviousHandler = _ => Task.FromResult(false);
        backend.NextHandler = _ => Task.FromResult(false);

        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var result = await plugin.ExecuteAsync(commandId, null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("OPERATION_FAILED", result.ErrorCode);
    }

    [Fact]
    public async Task ExecuteAsync_UnknownCommand_ReturnsFailWithCommandNotFound()
    {
        var backend = new FakeMediaSessionBackend();
        var plugin = new MediaPlaybackPlugin(backend);
        var hostContext = new TestPluginHostContext();

        await plugin.InitializeAsync(hostContext, CancellationToken.None);

        var result = await plugin.ExecuteAsync("unknown_cmd", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("COMMAND_NOT_FOUND", result.ErrorCode);
    }
}
