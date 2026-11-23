using System.Text.Json;

namespace EzWin.PluginAbstractions;

public static class PluginHostContextExtensions
{
    public static T? GetConfig<T>(this IPluginHostContext context, JsonSerializerOptions? options = null)
    {
        var json = context.GetConfigJson();
        if (string.IsNullOrWhiteSpace(json)) return default;
        return JsonSerializer.Deserialize<T>(json, options);
    }

    public static Task SaveConfigAsync<T>(
        this IPluginHostContext context,
        T config,
        JsonSerializerOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var element = JsonSerializer.SerializeToElement(config, options);
        return context.SaveConfigAsync(element, cancellationToken);
    }
}
