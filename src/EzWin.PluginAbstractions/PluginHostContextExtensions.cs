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
}
