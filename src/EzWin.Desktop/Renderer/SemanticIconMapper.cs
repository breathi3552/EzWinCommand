namespace EzWin.Desktop.Renderer;

public static class SemanticIconMapper
{
    public static string FormatSymbol(string? icon, string fallback = "")
    {
        if (string.IsNullOrWhiteSpace(icon))
        {
            return fallback;
        }

        var trimmed = icon.Trim();
        if (trimmed.StartsWith("$state", StringComparison.OrdinalIgnoreCase))
        {
            return fallback;
        }

        return trimmed.ToLowerInvariant() switch
        {
            "play" => "▶",
            "pause" => "⏸",
            "skip-prev" or "previous" => "⏮",
            "skip-next" or "next" => "⏭",
            "shield-moon" or "display" or "moon" => "🌙",
            "rocket" or "launch" => "🚀",
            "esports" or "gamepad" => "🎮",
            "volume" or "audio" or "speaker" => "🔊",
            "music" or "media" => "🎵",
            "image" or "photo" => "🖼️",
            _ => (trimmed.Length == 1 || !char.IsLetterOrDigit(trimmed[0])) ? trimmed : $"[{trimmed}]"
        };
    }
}
