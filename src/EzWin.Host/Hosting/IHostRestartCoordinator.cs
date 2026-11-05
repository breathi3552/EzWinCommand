namespace EzWin.Host.Hosting;

public interface IHostRestartCoordinator
{
    bool IsRestartScheduled { get; }
    string? LastRestartReason { get; }
    int RestartCount { get; }
    void ScheduleRestart(string reason, TimeSpan? delay = null);
}
