using System.Text.Json.Serialization;

namespace EzWin.Plugin.OledScreenSaver;

public static class OledPhase
{
    public const string Idle = "Idle";
    public const string InitialCountdown = "InitialCountdown";
    public const string ScreenOff = "ScreenOff";
    public const string WakeCountdown = "WakeCountdown";
}

public class OledScreenSaverPluginState
{
    [JsonPropertyName("phase")]
    public string Phase { get; set; } = OledPhase.Idle;

    [JsonPropertyName("isActive")]
    public bool IsActive { get; set; }

    [JsonPropertyName("remainingSeconds")]
    public int RemainingSeconds { get; set; }

    [JsonPropertyName("totalSeconds")]
    public int TotalSeconds { get; set; }

    [JsonPropertyName("progressPercent")]
    public double ProgressPercent { get; set; }

    [JsonPropertyName("statusText")]
    public string StatusText { get; set; } = "未在护屏";
}
