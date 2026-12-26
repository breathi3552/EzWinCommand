using System.Text.Json;
using EzWin.PluginAbstractions.Ui;

namespace EzWin.Plugin.EsportsMode;

internal sealed class AudioOutputs
{
    private readonly List<(string Id, string Name)> _devices = [];
    private readonly HashSet<string> _ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _uniqueIdsByName = new(StringComparer.Ordinal);

    public AudioOutputs(JsonElement? peerState)
    {
        if (peerState is not { ValueKind: JsonValueKind.Object } state ||
            !state.TryGetProperty("outputDevices", out var array) || array.ValueKind != JsonValueKind.Array)
            return;

        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var id = GetString(item, "id");
            if (string.IsNullOrWhiteSpace(id) || id == "none" || !_ids.Add(id)) continue;

            var name = GetString(item, "name") ?? id;
            _devices.Add((id, name));
            if (!_uniqueIdsByName.TryAdd(name, id)) _uniqueIdsByName[name] = null;
        }

        static string? GetString(JsonElement item, string key) =>
            item.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;
    }

    public string? Resolve(string? configured)
    {
        var selection = Select(configured);
        return selection.Available ? selection.Value : null;
    }

    public bool TryEdit(string? requested, string? previous, out string? value)
    {
        var selection = Select(requested);
        value = selection.Value;
        return selection.Available || value == null || string.Equals(value, previous, StringComparison.OrdinalIgnoreCase);
    }

    public (string? Enter, string? Exit, List<SelectOption> Options) Project(string? enter, string? exit)
    {
        var options = new List<SelectOption>(_devices.Count);
        foreach (var (id, name) in _devices)
        {
            var label = _uniqueIdsByName[name] == null ? $"{name} ({id})" : name;
            options.Add(new SelectOption { Value = id, Label = label });
        }
        return (Include(enter), Include(exit), options);

        string? Include(string? configured)
        {
            var (value, available) = Select(configured);
            if (!available && value != null && !options.Exists(option => option.Value == value))
                options.Add(new SelectOption { Value = value, Label = $"未连接：{value}" });
            return value;
        }
    }

    private (string? Value, bool Available) Select(string? configured)
    {
        var value = configured?.Trim();
        if (string.IsNullOrEmpty(value)) return (null, false);
        if (_ids.TryGetValue(value, out var id)) return (id, true);
        return _uniqueIdsByName.GetValueOrDefault(value) is { } uniqueId ? (uniqueId, true) : (value, false);
    }
}
