using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Renderer;
using EzWin.PluginAbstractions;
using EzWin.Protocol;

namespace EzWin.Desktop.ViewModels;

public class PluginControlCardViewModel : INotifyPropertyChanged
{
    public string PluginId { get; set; } = string.Empty;
    public string PluginName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public UiElementModel? UiModel { get; set; }
    public UIElement? VisualElement { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class ControlDashboardViewModel : INotifyPropertyChanged
{
    private readonly IEzWinHostClient _client;
    private readonly DeclarativeUiEngine _engine;
    private bool _isLoading;
    private string? _lastErrorMessage;

    public ObservableCollection<PluginControlCardViewModel> Cards { get; } = new();

    public long LastRevision { get; private set; } = -1;

    public bool IsLoading
    {
        get => _isLoading;
        set { _isLoading = value; OnPropertyChanged(); }
    }

    public string? LastErrorMessage
    {
        get => _lastErrorMessage;
        private set
        {
            _lastErrorMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(LastErrorMessage);

    public void DismissError()
    {
        LastErrorMessage = null;
    }

    public ControlDashboardViewModel(IEzWinHostClient client, DeclarativeUiEngine? engine = null)
    {
        _client = client;
        _engine = engine ?? new DeclarativeUiEngine();
    }
    public Task RefreshCatalogAsync() => InitializeAsync();
    public Task LoadAsync() => InitializeAsync();


    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var catalogTask = _client.GetCatalogAsync();
            var stateTask = _client.GetStateAsync();

            await Task.WhenAll(catalogTask, stateTask);

            var catalog = catalogTask.Result;
            var state = stateTask.Result;
            LastRevision = state?.Revision ?? 0;

            Cards.Clear();
            foreach (var plugin in catalog.Plugins)
            {
                var card = new PluginControlCardViewModel
                {
                    PluginId = plugin.Id,
                    PluginName = plugin.Name,
                    Version = plugin.Version
                };

                if (plugin.Ui?.Root != null)
                {
                    JsonElement pluginState;
                    if (state?.States != null && state.States.TryGetValue(plugin.Id, out var s))
                    {
                        pluginState = s is JsonElement el ? el : JsonSerializer.SerializeToElement(s);
                    }
                    else
                    {
                        pluginState = JsonDocument.Parse("{}").RootElement;
                    }

                    var hostBase = string.IsNullOrWhiteSpace(_client.BaseAddress) ? "http://127.0.0.1:8080" : _client.BaseAddress;
                    var uiModel = _engine.BuildElement(
                        plugin.Ui.Root,
                        plugin.Id,
                        pluginState,
                        (pid, cid, args) => ExecutePluginCommandAsync(pid, plugin.Name, cid, args),
                        hostBaseUrl: hostBase);
                    card.UiModel = uiModel;
                }

                Cards.Add(card);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    internal async Task<CommandResult> ExecutePluginCommandAsync(string pluginId, string pluginName, string commandId, object? args)
    {
        try
        {
            var result = await _client.ExecuteCommandAsync(pluginId, commandId, args);
            if (result == null || !result.Success)
            {
                var detail = result?.ErrorMessage ?? result?.Message ?? result?.ErrorCode ?? "未知错误";
                LastErrorMessage = $"[{pluginName}] 命令 '{commandId}' 执行失败：{detail}";
                return result ?? CommandResult.Fail(detail, "UNKNOWN_ERROR");
            }

            LastErrorMessage = null;
            return result;
        }
        catch (Exception ex)
        {
            LastErrorMessage = $"[{pluginName}] 命令 '{commandId}' 请求异常：{ex.Message}";
            return CommandResult.Fail(ex.Message, "CLIENT_ERROR");
        }
    }

    public async Task RefreshAllAsync()
    {
        IsLoading = true;
        try
        {
            var refreshCommands = new[]
            {
                ("ezwin.media-playback", "refresh"),
                ("ezwin.audio-device", "refresh_devices"),
                ("ezwin.esports-mode", "refresh")
            };

            foreach (var (pluginId, cmd) in refreshCommands)
            {
                if (Cards.Any(c => c.PluginId == pluginId))
                {
                    try
                    {
                        await _client.ExecuteCommandAsync(pluginId, cmd, new { });
                    }
                    catch { }
                }
            }

            await InitializeAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task RefreshStateSnapshotAsync()
    {
        var state = await _client.GetStateAsync();
        if (state != null)
        {
            LastRevision = state.Revision;
            if (state.States != null)
            {
                foreach (var (pluginId, s) in state.States)
                {
                    JsonElement pluginState = s switch
                    {
                        JsonElement el => el,
                        null => JsonDocument.Parse("{}").RootElement,
                        _ => JsonSerializer.SerializeToElement(s)
                    };

                    OnStateUpdated(pluginId, pluginState);
                }
            }
        }
    }

    public async Task HandleStateChangedEventAsync(string pluginId, long revision, JsonElement pluginState)
    {
        if (LastRevision >= 0 && revision <= LastRevision)
        {
            return;
        }

        if (LastRevision >= 0 && revision > LastRevision + 1)
        {
            await RefreshStateSnapshotAsync();
            return;
        }

        LastRevision = revision;
        OnStateUpdated(pluginId, pluginState);
    }

    public void OnStateUpdated(string pluginId, JsonElement pluginState)
    {
        var hostBase = string.IsNullOrWhiteSpace(_client.BaseAddress) ? "http://127.0.0.1:8080" : _client.BaseAddress;
        var card = Cards.FirstOrDefault(c => c.PluginId == pluginId);
        card?.UiModel?.UpdateState(pluginState, hostBase);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
