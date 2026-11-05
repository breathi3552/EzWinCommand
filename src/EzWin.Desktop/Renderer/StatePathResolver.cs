using System.Text.Json;
using System.Text.RegularExpressions;

namespace EzWin.Desktop.Renderer;

public static class StatePathResolver
{
    private static readonly Regex StateTemplateRegex = new(@"\$state(\.[a-zA-Z0-9_]+)+", RegexOptions.Compiled);

    public static object? ResolveValue(string path, JsonElement state)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("$state"))
        {
            return path;
        }

        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        // segments[0] is "$state"
        var current = state;

        for (int i = 1; i < segments.Length; i++)
        {
            var propName = segments[i];
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(propName, out var next))
            {
                current = next;
            }
            else
            {
                return null;
            }
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number => current.TryGetInt64(out var l) ? l : current.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => current
        };
    }

    public static string ResolveTemplate(string template, JsonElement state)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains("$state"))
        {
            return template;
        }

        return StateTemplateRegex.Replace(template, match =>
        {
            var val = ResolveValue(match.Value, state);
            return val?.ToString() ?? string.Empty;
        });
    }

    public static string ResolveString(string? templateOrPath, JsonElement state)
    {
        if (string.IsNullOrEmpty(templateOrPath))
        {
            return string.Empty;
        }

        if (templateOrPath.StartsWith("$state.") && !templateOrPath.Contains(' '))
        {
            var val = ResolveValue(templateOrPath, state);
            return val?.ToString() ?? string.Empty;
        }

        return ResolveTemplate(templateOrPath, state);
    }

    public static string? ResolveResourceUrl(string? source, string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        var trimmed = source.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        var cleanBase = (baseUrl ?? string.Empty).TrimEnd('/');
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        if (trimmed.StartsWith("/api/v3/resources/", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrEmpty(cleanBase) ? trimmed : $"{cleanBase}{trimmed}";
        }

        if (trimmed.StartsWith("api/v3/resources/", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrEmpty(cleanBase) ? $"/{trimmed}" : $"{cleanBase}/{trimmed}";
        }

        // Direct hash or relative resource
        return string.IsNullOrEmpty(cleanBase)
            ? $"/api/v3/resources/{trimmed}"
            : $"{cleanBase}/api/v3/resources/{trimmed}";
    }
}
