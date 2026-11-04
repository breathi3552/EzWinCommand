namespace EzWin.Host.State;

public class StateHubOptions
{
    public const string SectionName = "StateHub";

    public int HeartbeatIntervalMs { get; set; } = 15000;

    public TimeSpan HeartbeatInterval => TimeSpan.FromMilliseconds(HeartbeatIntervalMs);
}
