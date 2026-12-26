using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Renderer;
using EzWin.PluginAbstractions;
using EzWin.Protocol;

namespace EzWin.Desktop.ViewModels;

public class PluginControlCardViewModel
{
    public string PluginId { get; set; } = string.Empty;
    public string PluginName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public UiElementModel? UiModel { get; set; }
    internal string? UiSignature { get; set; }
    internal string? Description { get; set; }
    internal string? RefreshCommand { get; set; }
}

public class ControlDashboardViewModel : INotifyPropertyChanged
{
    private readonly IEzWinHostClient _client;
    private readonly DeclarativeUiEngine _engine = new();
    private static readonly JsonElement EmptyState = JsonSerializer.SerializeToElement(new { });
    private readonly Dictionary<string, JsonElement> _states = new(StringComparer.OrdinalIgnoreCase);
    private int _catalogLoadVersion;
    private string? _catalogAddress;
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

    public ControlDashboardViewModel(IEzWinHostClient client)
    {
        _client = client;
    }
    public Task RefreshCatalogAsync() => InitializeAsync();
    public Task LoadAsync() => InitializeAsync();


    public async Task InitializeAsync(CancellationToken ct = default, bool resetRevision = false)
    {
        var loadVersion = ++_catalogLoadVersion;
        var revisionAtRequest = LastRevision;
        IsLoading = true;
        try
        {
            var catalogTask = _client.GetCatalogAsync(ct);
            var stateTask = _client.GetStateAsync(ct);
            await Task.WhenAll(catalogTask, stateTask);
            ct.ThrowIfCancellationRequested();
            if (loadVersion != _catalogLoadVersion) return;

            var catalog = await catalogTask;
            var state = await stateTask;
            if (state.Revision >= LastRevision || (resetRevision && LastRevision == revisionAtRequest))
                ApplyStateSnapshot(state, resetRevision);

            var previous = Cards.ToDictionary(card => card.PluginId, StringComparer.OrdinalIgnoreCase);
            var visibleCards = new List<PluginControlCardViewModel>(catalog.Plugins.Count);
            foreach (var plugin in catalog.Plugins)
            {
                var card = new PluginControlCardViewModel
                {
                    PluginId = plugin.Id,
                    PluginName = plugin.Name,
                    Version = plugin.Version,
                    Description = plugin.Description,
                    RefreshCommand = plugin.Commands.Find(c => c.Id is "refresh" or "refresh_devices")?.Id
                };

                try
                {
                    var root = plugin.Ui?.Root;
                    card.UiSignature = root == null ? null : JsonSerializer.Serialize(root);
                    if (_catalogAddress == _client.BaseAddress &&
                        previous.TryGetValue(plugin.Id, out var existing) && existing.UiSignature == card.UiSignature &&
                        existing.PluginName == plugin.Name && existing.Version == plugin.Version &&
                        existing.Description == card.Description && existing.RefreshCommand == card.RefreshCommand)
                    {
                        card = existing;
                    }
                    else if (root != null)
                    {
                        card.UiModel = _engine.BuildElement(
                            root, plugin.Id, _states.GetValueOrDefault(plugin.Id, EmptyState),
                            (pid, cid, args) => ExecutePluginCommandAsync(pid, plugin.Name, cid, args),
                            hostBaseUrl: _client.BaseAddress);
                    }
                }
                catch (Exception ex)
                {
                    ReportRenderError(plugin.Name, ex);
                }

                visibleCards.Add(card);
            }
            _catalogAddress = _client.BaseAddress;
            if (!Cards.SequenceEqual(visibleCards))
            {
                Cards.Clear();
                foreach (var card in visibleCards)
                    Cards.Add(card);
            }
        }
        finally
        {
            if (loadVersion == _catalogLoadVersion) IsLoading = false;
        }
    }

    internal void ReportRenderError(string pluginName, Exception ex) =>
        LastErrorMessage = $"[{pluginName}] 无法呈现控件：{ex.Message}";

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
            string? firstError = null;
            foreach (var card in Cards.ToArray())
            {
                if (card.RefreshCommand == null) continue;
                var result = await ExecutePluginCommandAsync(card.PluginId, card.PluginName, card.RefreshCommand, null);
                if (!result.Success) firstError ??= LastErrorMessage;
            }

            await InitializeAsync();
            if (firstError != null) LastErrorMessage = firstError;
        }
        catch (Exception ex)
        {
            LastErrorMessage = $"刷新控制面板失败：{ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task RefreshStateSnapshotAsync(CancellationToken ct = default)
    {
        var state = await _client.GetStateAsync(ct);
        ct.ThrowIfCancellationRequested();
        ApplyStateSnapshot(state);
    }

    internal void ApplyStateSnapshot(StateSnapshotResponse snapshot, bool resetRevision = false)
    {
        if (!resetRevision && snapshot.Revision < LastRevision) return;
        LastRevision = snapshot.Revision;
        _states.Clear();
        foreach (var (id, value) in snapshot.States)
            _states[id] = value is JsonElement element ? element : JsonSerializer.SerializeToElement(value);
        foreach (var card in Cards)
            UpdateCardState(card, _states.GetValueOrDefault(card.PluginId, EmptyState));
    }

    internal async Task HandleStateChangedEventAsync(string pluginId, long revision, JsonElement pluginState, CancellationToken ct)
    {
        if (revision <= LastRevision) return;
        if (LastRevision >= 0 && revision > LastRevision + 1)
        {
            await RefreshStateSnapshotAsync(ct);
            if (revision <= LastRevision) return;
        }
        LastRevision = revision;
        OnStateUpdated(pluginId, pluginState);
    }

    public void OnStateUpdated(string pluginId, JsonElement pluginState)
    {
        _states[pluginId] = pluginState;
        var card = Cards.FirstOrDefault(c => c.PluginId == pluginId);
        if (card != null) UpdateCardState(card, pluginState);
    }

    private void UpdateCardState(PluginControlCardViewModel card, JsonElement pluginState)
    {
        try
        {
            card.UiModel?.UpdateState(pluginState, _client.BaseAddress);
        }
        catch (Exception ex)
        {
            ReportRenderError(card.PluginName, ex);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
