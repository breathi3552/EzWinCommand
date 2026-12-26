using System.Text.Json.Serialization;

namespace EzWin.Plugin.MediaPlayback;

public record MediaPlaybackPluginState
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

    [JsonIgnore]
    public string? AlbumTitle
    {
        get => Album;
        set => Album = value;
    }

    [JsonPropertyName("isPlaying")]
    public bool IsPlaying { get; set; }

    [JsonPropertyName("canPlay")]
    public bool CanPlay { get; set; } = true;

    [JsonPropertyName("canPause")]
    public bool CanPause { get; set; } = true;

    [JsonPropertyName("canGoNext")]
    public bool CanGoNext { get; set; } = true;

    [JsonPropertyName("canGoPrevious")]
    public bool CanGoPrevious { get; set; } = true;

    [JsonPropertyName("playbackStatus")]
    public string PlaybackStatus { get; set; } = "Stopped";

    [JsonPropertyName("statusText")]
    public string StatusText { get; set; } = "";

    [JsonPropertyName("canTogglePlayPause")]
    public bool CanTogglePlayPause => IsPlaying ? CanPause : CanPlay;

    [JsonPropertyName("playPauseIcon")]
    public string PlayPauseIcon { get; set; } = "play";

    [JsonPropertyName("coverHash")]
    public string? CoverHash { get; set; }
}
