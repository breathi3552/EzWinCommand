using System.Text.Json;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Renderer;
using EzWin.Desktop.Tests.Fakes;
using EzWin.Desktop.ViewModels;
using EzWin.PluginAbstractions.Ui;
using EzWin.Protocol;
using Xunit;

namespace EzWin.Desktop.Tests;

/// <summary>
/// 契约测试集 2：控制面板实时状态流与目录热更新契约 (DESK-01, D-003, S-002 T20)
/// </summary>
public class ControlDashboardRealtimeStreamAndCatalogTests
{
    private readonly DeclarativeUiEngine _engine = new();

    [Fact]
    public async Task Desktop_AsyncNonBlockingStartup_TransitionsConnectionState()
    {
        // DESK-01: 桌面端异步非阻塞启动、连接状态流转与后台拉起
        var fakeHandler = new FakeHostHttpHandler();
        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");

        var mainVm = new MainWindowViewModel(client);

        Assert.False(mainVm.IsConnected);
        Assert.False(mainVm.IsConnecting);
        Assert.Equal("未连接", mainVm.ConnectionStatusText);

        // Act
        await mainVm.InitializeAsync();

        // Assert
        Assert.True(mainVm.IsConnected);
        Assert.False(mainVm.IsConnecting);
        Assert.Contains("已连接", mainVm.ConnectionStatusText);
        Assert.Contains("127.0.0.1:8080", mainVm.ConnectionStatusText);

        mainVm.Dispose();
    }

    [Fact]
    [Trait("Conformance", "Gap")]
    public async Task InitializeAsync_ConcurrentFetchOfCatalogAndState_BuildsCardsWithStateBinding()
    {
        // 首次加载并发拉取 /api/v3/catalog 与 /api/v3/state 构建插件卡片列表
        var fakeHandler = new FakeHostHttpHandler();
        fakeHandler.CatalogResponse = new CatalogResponse
        {
            Plugins = new List<PluginCatalogItemDto>
            {
                new()
                {
                    Id = "ezwin.media-playback",
                    Name = "媒体播控",
                    Version = "3.0.0",
                    Ui = new UiDescriptor
                    {
                        Root = new TextNode { Id = "txt-song", Value = "$state.title" }
                    }
                },
                new()
                {
                    Id = "ezwin.audio-device",
                    Name = "音频设备",
                    Version = "3.0.0",
                    Ui = new UiDescriptor
                    {
                        Root = new SliderNode { Id = "sld-vol", Value = "$state.volume", Min = 0, Max = 100, Step = 1 }
                    }
                }
            }
        };

        fakeHandler.StateResponse = new StateSnapshotResponse
        {
            Revision = 12,
            States = new Dictionary<string, object>
            {
                ["ezwin.media-playback"] = JsonDocument.Parse("""{ "title": "稻香" }""").RootElement,
                ["ezwin.audio-device"] = JsonDocument.Parse("""{ "volume": 68 }""").RootElement
            }
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");
        var dashboard = new ControlDashboardViewModel(client, _engine);

        // Act
        await dashboard.InitializeAsync();

        // Assert
        Assert.Equal(2, dashboard.Cards.Count);
        Assert.Equal(12, dashboard.LastRevision);

        var mediaCard = dashboard.Cards.First(c => c.PluginId == "ezwin.media-playback");
        var songText = mediaCard.UiModel?.FindDescendant<TextElementModel>(t => t.Id == "txt-song");
        Assert.NotNull(songText);
        Assert.Equal("稻香", songText!.ResolvedText);

        var audioCard = dashboard.Cards.First(c => c.PluginId == "ezwin.audio-device");
        var volSlider = audioCard.UiModel?.FindDescendant<SliderElementModel>(s => s.Id == "sld-vol");
        Assert.NotNull(volSlider);
        Assert.Equal(68, volSlider!.CurrentValue);
    }

    [Fact]
    public async Task SseStateChanged_RealTimeCardUpdate_EnforcesMonotonicRevision()
    {
        // 接收 SSE state_changed 实时更新对应卡片状态，忽略过期低 revision
        var fakeHandler = new FakeHostHttpHandler();
        fakeHandler.CatalogResponse = new CatalogResponse
        {
            Plugins = new List<PluginCatalogItemDto>
            {
                new()
                {
                    Id = "ezwin.media-playback",
                    Name = "媒体播控",
                    Version = "3.0.0",
                    Ui = new UiDescriptor
                    {
                        Root = new TextNode { Id = "txt-title", Value = "$state.title" }
                    }
                }
            }
        };

        fakeHandler.StateResponse = new StateSnapshotResponse
        {
            Revision = 10,
            States = new Dictionary<string, object>
            {
                ["ezwin.media-playback"] = JsonDocument.Parse("""{ "title": "晴天" }""").RootElement
            }
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");
        var dashboard = new ControlDashboardViewModel(client, _engine);

        await dashboard.InitializeAsync();
        Assert.Equal(10, dashboard.LastRevision);

        var card = dashboard.Cards.First(c => c.PluginId == "ezwin.media-playback");
        var titleModel = card.UiModel?.FindDescendant<TextElementModel>(t => t.Id == "txt-title");
        Assert.NotNull(titleModel);
        Assert.Equal("晴天", titleModel!.ResolvedText);

        // 接收递增 revision=11 事件：状态实时推进
        var newState = JsonDocument.Parse("""{ "title": "花海" }""").RootElement;
        await dashboard.HandleStateChangedEventAsync("ezwin.media-playback", 11, newState);
        Assert.Equal(11, dashboard.LastRevision);
        Assert.Equal("花海", titleModel.ResolvedText);

        // 接收乱序过期 revision=9 事件：单调性防御拦截，状态绝不倒退
        var oldState = JsonDocument.Parse("""{ "title": "早班火车" }""").RootElement;
        await dashboard.HandleStateChangedEventAsync("ezwin.media-playback", 9, oldState);
        Assert.Equal(11, dashboard.LastRevision);
        Assert.Equal("花海", titleModel.ResolvedText); // 保持花海，绝不回退为早班火车
    }

    [Fact]
    public async Task SseStateChanged_RevisionGap_TriggersSnapshotCompensation()
    {
        // 发现 revision 断序跳变 (rev > lastRev + 1) 时，触发快照补偿自动对齐全量状态
        var fakeHandler = new FakeHostHttpHandler();
        fakeHandler.CatalogResponse = new CatalogResponse
        {
            Plugins = new List<PluginCatalogItemDto>
            {
                new()
                {
                    Id = "ezwin.media-playback",
                    Name = "媒体播控",
                    Version = "3.0.0",
                    Ui = new UiDescriptor
                    {
                        Root = new TextNode { Id = "txt-title", Value = "$state.title" }
                    }
                }
            }
        };

        fakeHandler.StateResponse = new StateSnapshotResponse
        {
            Revision = 10,
            States = new Dictionary<string, object>
            {
                ["ezwin.media-playback"] = JsonDocument.Parse("""{ "title": "七里香" }""").RootElement
            }
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");
        var dashboard = new ControlDashboardViewModel(client, _engine);

        await dashboard.InitializeAsync();
        Assert.Equal(10, dashboard.LastRevision);

        // 后台更新了多批状态至 revision=20
        fakeHandler.StateResponse = new StateSnapshotResponse
        {
            Revision = 20,
            States = new Dictionary<string, object>
            {
                ["ezwin.media-playback"] = JsonDocument.Parse("""{ "title": "枫 (最新快照)" }""").RootElement
            }
        };

        // 客户端收到跳变事件 revision=20 (从 10 直接跳到 20)
        var gapEventState = JsonDocument.Parse("""{ "title": "过渡状态" }""").RootElement;
        await dashboard.HandleStateChangedEventAsync("ezwin.media-playback", 20, gapEventState);

        // 断言：触发了快照拉取，校准到 revision=20，且状态采用最新权威快照
        Assert.Equal(20, dashboard.LastRevision);
        var card = dashboard.Cards.First(c => c.PluginId == "ezwin.media-playback");
        var titleModel = card.UiModel?.FindDescendant<TextElementModel>(t => t.Id == "txt-title");
        Assert.Equal("枫 (最新快照)", titleModel!.ResolvedText);
    }

    [Fact]
    public async Task SseCatalogChanged_TriggersDashboardAndCardsRebuild()
    {
        // 收到 catalog.changed（如应用启动器增删白名单、声卡端点变动）时，实时重新构建受影响卡片的 UI 树
        var fakeHandler = new FakeHostHttpHandler();
        fakeHandler.CatalogResponse = new CatalogResponse
        {
            Plugins = new List<PluginCatalogItemDto>
            {
                new()
                {
                    Id = "ezwin.app-launcher",
                    Name = "应用启动器",
                    Version = "3.0.0",
                    Ui = new UiDescriptor
                    {
                        Root = new SelectNode
                        {
                            Id = "sel-apps",
                            Options = new List<SelectOption>
                            {
                                new() { Value = "notepad", Label = "记事本" }
                            }
                        }
                    }
                }
            }
        };

        var httpClient = new HttpClient(fakeHandler) { BaseAddress = new Uri("http://127.0.0.1:8080/") };
        var client = new EzWinHostClient(httpClient, "http://127.0.0.1:8080");
        var mainVm = new MainWindowViewModel(client);

        await mainVm.InitializeAsync();
        Assert.Single(mainVm.Dashboard.Cards);

        var select1 = mainVm.Dashboard.Cards[0].UiModel?.FindDescendant<SelectElementModel>(s => s.Id == "sel-apps");
        Assert.NotNull(select1);
        Assert.Single(select1!.Options);
        Assert.Equal("notepad", select1.Options[0].Value);

        // 服务端白名单增加 steam，并广播 catalog.changed
        fakeHandler.CatalogResponse = new CatalogResponse
        {
            Plugins = new List<PluginCatalogItemDto>
            {
                new()
                {
                    Id = "ezwin.app-launcher",
                    Name = "应用启动器",
                    Version = "3.0.0",
                    Ui = new UiDescriptor
                    {
                        Root = new SelectNode
                        {
                            Id = "sel-apps",
                            Options = new List<SelectOption>
                            {
                                new() { Value = "notepad", Label = "记事本" },
                                new() { Value = "steam", Label = "Steam" }
                            }
                        }
                    }
                }
            }
        };

        // Act: 通过 SSE 事件分发器处理 catalog.changed
        await mainVm.ProcessSseEventAsync("catalog.changed", "{}");

        // Assert: Dashboard 自动重建卡片，选项包含新增的 Steam
        Assert.Single(mainVm.Dashboard.Cards);
        var select2 = mainVm.Dashboard.Cards[0].UiModel?.FindDescendant<SelectElementModel>(s => s.Id == "sel-apps");
        Assert.NotNull(select2);
        Assert.Equal(2, select2!.Options.Count);
        Assert.Equal("notepad", select2.Options[0].Value);
        Assert.Equal("steam", select2.Options[1].Value);

        mainVm.Dispose();
    }
}
