using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using EzWin.Desktop.Clients;
using EzWin.Desktop.Renderer;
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

    public ObservableCollection<PluginControlCardViewModel> Cards { get; } = new();

    public bool IsLoading
    {
        get => _isLoading;
        set { _isLoading = value; OnPropertyChanged(); }
    }

    public ControlDashboardViewModel(IEzWinHostClient client, DeclarativeUiEngine? engine = null)
    {
        _client = client;
        _engine = engine ?? new DeclarativeUiEngine();
    }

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
                    if (state.States.TryGetValue(plugin.Id, out var s))
                    {
                        pluginState = s is JsonElement el ? el : JsonSerializer.SerializeToElement(s);
                    }
                    else
                    {
                        pluginState = JsonDocument.Parse("{}").RootElement;
                    }

                    var uiModel = _engine.BuildElement(plugin.Ui.Root, plugin.Id, pluginState, (pid, cid, args) => _client.ExecuteCommandAsync(pid, cid, args));
                    card.UiModel = uiModel;
                    try
                    {
                        card.VisualElement = DeclarativeUiEngine.CreateWinUiElement(uiModel);
                    }
                    catch
                    {
                        card.VisualElement = null;
                    }
                }

                Cards.Add(card);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void OnStateUpdated(string pluginId, JsonElement pluginState)
    {
        var card = Cards.FirstOrDefault(c => c.PluginId == pluginId);
        card?.UiModel?.UpdateState(pluginState);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
