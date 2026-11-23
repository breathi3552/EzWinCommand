using EzWin.Plugin.MediaPlayback;
using EzWin.Plugin.MediaPlayback.Internal;
using EzWin.PluginAbstractions.Ui;
using EzWin.Plugins.Tests.Fakes;
using Xunit;

namespace EzWin.Plugins.Tests;

public class MediaPlaybackPluginTests
{
    private readonly FakeMediaSessionBackend _backend;
    private readonly TestPluginHostContext _hostContext;
    private readonly MediaPlaybackPlugin _plugin;

    public MediaPlaybackPluginTests()
    {
        _backend = new FakeMediaSessionBackend();
        _hostContext = new TestPluginHostContext();
        _plugin = new MediaPlaybackPlugin(_backend);
    }

    [Fact]
    public void Describe_ExportsDeclarativeUiAndCommands_WithPlaceholderIconAndDynamicBinding()
    {
        // 验证 PLUG-MEDIA-01, S-002 T27, RISK-05: 声明式 UI 树包含 music 占位图标与 $state.playPauseIcon 动态绑定
        var descriptor = _plugin.Describe();

        Assert.NotNull(descriptor);
        var commandIds = descriptor.Commands.Select(c => c.Id).ToHashSet();
        Assert.Contains("play_pause", commandIds);
        Assert.Contains("previous", commandIds);
        Assert.Contains("next", commandIds);
        Assert.Contains("refresh", commandIds);

        var root = descriptor.Ui?.Root as ColumnNode;
        Assert.NotNull(root);

        // 验证 Image 节点：source 绑定 $state.coverHash，默认 icon 为 music
        var firstRow = root.Children.OfType<RowNode>().FirstOrDefault();
        Assert.NotNull(firstRow);
        var imageNode = firstRow.Children.OfType<ImageNode>().FirstOrDefault();
        Assert.NotNull(imageNode);
        Assert.Equal("$state.coverHash", imageNode.Source);
        Assert.Equal("music", imageNode.Icon);

        // 验证播放/暂停按钮动态绑定 $state.playPauseIcon
        var secondRow = root.Children.OfType<RowNode>().Skip(1).FirstOrDefault();
        Assert.NotNull(secondRow);
        var playPauseBtn = secondRow.Children.OfType<ButtonNode>().FirstOrDefault(b => b.Command == "play_pause");
        Assert.NotNull(playPauseBtn);
        Assert.Equal("$state.playPauseIcon", playPauseBtn.Icon);
    }

    [Fact]
    public async Task InitializeAsync_WhenNoActiveSession_PublishesFriendlyEmptyState()
    {
        // 验证 MEDIA-03, MEDIA-10, PLUG-MEDIA-01: 无活跃媒体会话时的优雅空状态
        _backend.Sessions.Clear();

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        Assert.Single(_hostContext.PublishedStates);
        var stateElem = _hostContext.PublishedStateElements.Single();

        Assert.False(stateElem.GetProperty("hasActiveSession").GetBoolean());
        Assert.Equal("当前无媒体播放", stateElem.GetProperty("title").GetString());
        Assert.Equal("打开音乐或视频应用后将在此同步", stateElem.GetProperty("artist").GetString());
        Assert.Equal("Stopped", stateElem.GetProperty("playbackStatus").GetString());
        Assert.Equal("play", stateElem.GetProperty("playPauseIcon").GetString());
        Assert.False(stateElem.GetProperty("isPlaying").GetBoolean());
        Assert.Null(stateElem.GetProperty("coverHash").GetString());
    }

    [Theory]
    [InlineData("play_pause")]
    [InlineData("previous")]
    [InlineData("next")]
    public async Task ExecuteAsync_WhenNoActiveSession_ReturnsNoActiveSessionGracefully(string commandId)
    {
        // 验证 MEDIA-07: 无会话时播控指令明确失败，不伪装成功也不崩溃
        _backend.Sessions.Clear();
        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync(commandId, null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("NO_ACTIVE_SESSION", result.ErrorCode);
    }

    [Fact]
    public async Task InitializeAsync_WithActiveSession_PublishesTrackInfoAndPlayingStatus()
    {
        // 验证 MEDIA-01, MEDIA-03: 正确发布活动播放器的曲目与状态
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-spotify",
            SourceAppId: "Spotify.exe",
            Status: MediaPlaybackStatus.Playing,
            Title: "In the End",
            Artist: "Linkin Park",
            AlbumTitle: "Hybrid Theory"
        ));

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var stateElem = _hostContext.PublishedStateElements.Last();
        Assert.True(stateElem.GetProperty("hasActiveSession").GetBoolean());
        Assert.Equal("In the End", stateElem.GetProperty("title").GetString());
        Assert.Equal("Linkin Park", stateElem.GetProperty("artist").GetString());
        Assert.Equal("Hybrid Theory", stateElem.GetProperty("album").GetString());
        Assert.Equal("Playing", stateElem.GetProperty("playbackStatus").GetString());
        Assert.Equal("pause", stateElem.GetProperty("playPauseIcon").GetString());
        Assert.True(stateElem.GetProperty("isPlaying").GetBoolean());
    }

    [Fact]
    public async Task MultiSessionSelection_PrioritizesPlayingOverPaused()
    {
        // 验证 MEDIA-02: 多播放器存在时，优先选择处于 Playing 状态的播放器
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-chrome",
            SourceAppId: "chrome.exe",
            Status: MediaPlaybackStatus.Paused,
            Title: "Paused Video",
            Artist: "YouTube"
        ));
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-cloudmusic",
            SourceAppId: "cloudmusic.exe",
            Status: MediaPlaybackStatus.Playing,
            Title: "晴天",
            Artist: "周杰伦"
        ));

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var stateElem = _hostContext.PublishedStateElements.Last();
        Assert.Equal("晴天", stateElem.GetProperty("title").GetString());
        Assert.Equal("周杰伦", stateElem.GetProperty("artist").GetString());
    }

    [Fact]
    public async Task ReadArtworkAsync_ValidArtwork_RegistersResourceAndUpdatesCoverHash()
    {
        // 验证 MEDIA-08: 提取专辑封面并注册为内容寻址 Hash 资源
        var fakeArtwork = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x01, 0x02, 0x03, 0x04 };
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-1",
            SourceAppId: "MusicPlayer",
            Status: MediaPlaybackStatus.Playing,
            Title: "Song A",
            Artist: "Artist A"
        ));
        _backend.Artworks["session-1"] = new MediaArtworkData(fakeArtwork, "image/png");

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        // 等待异步拉取封面完成
        await Task.Delay(50);

        var latestState = _hostContext.PublishedStateElements.Last();
        var coverHash = latestState.GetProperty("coverHash").GetString();
        Assert.NotNull(coverHash);
        Assert.False(string.IsNullOrWhiteSpace(coverHash));
    }

    [Fact]
    public async Task ReadArtworkAsync_Exceeds5MiB_IgnoresArtworkGracefully()
    {
        // 验证 MEDIA-09: 超过 5 MiB 限制的封面被安全忽略，不注册资源
        var oversizedArtwork = new byte[5 * 1024 * 1024 + 1];
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-oversized",
            SourceAppId: "MusicPlayer",
            Status: MediaPlaybackStatus.Playing,
            Title: "Song Big",
            Artist: "Artist Big"
        ));
        _backend.Artworks["session-oversized"] = new MediaArtworkData(oversizedArtwork, "image/jpeg");

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        await Task.Delay(50);

        var latestState = _hostContext.PublishedStateElements.Last();
        Assert.Null(latestState.GetProperty("coverHash").GetString());
    }

    [Fact]
    public async Task StateDeduplication_IdenticalStateEvents_DoNotTriggerDuplicatePublish()
    {
        // 验证 MEDIA-16: 状态去重，同一曲目相同状态不重复推送
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-1",
            SourceAppId: "Player",
            Status: MediaPlaybackStatus.Playing,
            Title: "Static Song",
            Artist: "Static Artist"
        ));

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        var initialCount = _hostContext.PublishedStates.Count;

        // 连续触发两次未发生变化的会话事件
        _backend.TriggerSessionsChanged();
        _backend.TriggerSessionsChanged();

        Assert.Equal(initialCount, _hostContext.PublishedStates.Count);
    }

    [Fact]
    public async Task ExecuteAsync_PlayPause_InvokesBackendTryPlayPause()
    {
        // 验证 PLUG-MEDIA-02, MEDIA-04: 执行 play_pause 指令
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-play",
            SourceAppId: "Player",
            Status: MediaPlaybackStatus.Playing,
            Title: "Song",
            Artist: "Artist"
        ));

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("play_pause", null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains("session-play", _backend.PlayPauseCalls);
    }

    [Fact]
    public async Task ExecuteAsync_NextAndPrevious_InvokesBackendSkipMethods()
    {
        // 验证 PLUG-MEDIA-02, MEDIA-05, MEDIA-06: 切歌指令
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-skip",
            SourceAppId: "Player",
            Status: MediaPlaybackStatus.Playing,
            Title: "Song",
            Artist: "Artist"
        ));

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var nextResult = await _plugin.ExecuteAsync("next", null, CancellationToken.None);
        Assert.True(nextResult.Success);
        Assert.Contains("session-skip", _backend.SkipNextCalls);

        var prevResult = await _plugin.ExecuteAsync("previous", null, CancellationToken.None);
        Assert.True(prevResult.Success);
        Assert.Contains("session-skip", _backend.SkipPreviousCalls);
    }
    [Fact]
    public async Task ExecuteAsync_PreviousCommand_PerTicket06AndD004_Succeeds()
    {
        // 验证 D-004 与 Ticket 06 规范定义的 'previous' 命令契约
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-prev",
            SourceAppId: "Player",
            Status: MediaPlaybackStatus.Playing,
            Title: "Song",
            Artist: "Artist"
        ));

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("previous", null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Contains("session-prev", _backend.SkipPreviousCalls);
    }

    [Fact]
    public async Task ExecuteAsync_WhenBackendRejectsOperation_ReturnsOperationFailed()
    {
        // 验证 MEDIA-07: 当底层播放器拒绝操作时返回 OPERATION_FAILED
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-reject",
            SourceAppId: "Player",
            Status: MediaPlaybackStatus.Playing,
            Title: "Song",
            Artist: "Artist"
        ));
        _backend.PlayPauseResult = false;

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);

        var result = await _plugin.ExecuteAsync("play_pause", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("OPERATION_FAILED", result.ErrorCode);
    }

    [Fact]
    public async Task StopAsync_StopsBackend_AndSuppressesSubsequentEvents()
    {
        // 验证 MEDIA-19: 退出停止后停止会话监听并抑制后续事件
        _backend.Sessions.Add(new MediaSessionInfo(
            SessionId: "session-1",
            SourceAppId: "Player",
            Status: MediaPlaybackStatus.Playing,
            Title: "Song",
            Artist: "Artist"
        ));

        await _plugin.InitializeAsync(_hostContext, CancellationToken.None);
        await _plugin.StopAsync(CancellationToken.None);

        Assert.True(_backend.IsStopped);

        var countBefore = _hostContext.PublishedStates.Count;
        _backend.TriggerSessionsChanged();
        Assert.Equal(countBefore, _hostContext.PublishedStates.Count);
    }
}
