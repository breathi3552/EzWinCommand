using System.Text.Json.Serialization;

namespace EzWin.Plugin.MediaPlayback;

public class MediaPlaybackPluginState
{
    [JsonPropertyName("hasActiveSession")]
    public bool HasActiveSession { get; set; }

    [JsonPropertyName("sourceAppId")]
    public string? SourceAppId { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("artist")]
    public string? Artist { get; set; }

    [JsonPropertyName("album")]
    public string? Album { get; set; }

    [JsonPropertyName("playbackStatus")]
    public string PlaybackStatus { get; set; } = "Stopped";

    [JsonPropertyName("playPauseIcon")]
    public string PlayPauseIcon { get; set; } = "play";

    [JsonPropertyName("coverHash")]
    public string? CoverHash { get; set; }
}
