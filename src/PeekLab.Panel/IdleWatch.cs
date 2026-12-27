using PeekLab.Domain;
using PeekLab.Panel.Setup;

namespace PeekLab.Panel;

/// <summary>
/// Ends PeekLab when nobody uses it any more. A player who closed the tab may forget that it still runs, and so does the CS2 server.
/// Only for the release: a developer has a window to close.
/// </summary>
public sealed class IdleWatch(PanelOptions options, LiveFeed live, PluginLink link, SetupService setup, IHostApplicationLifetime life, ILogger<IdleWatch> log)
    : BackgroundService
{
    private const int Checks = 30;

    /// <summary>An open page counts, because arenas can be made without the game.</summary>
    private bool InUse => live.HasPages || link.State is { Player: not PlayerState.None } || setup.View?.Status == SetupStatus.Running;

    protected override async Task ExecuteAsync(CancellationToken closing)
    {
        if (!options.Tray) return;
        // Counts checks and not the time, so that a PC that wakes up does not end PeekLab at once.
        using var timer = new PeriodicTimer(options.IdleLimit / Checks);
        try
        {
            for (var idle = 0; await timer.WaitForNextTickAsync(closing);)
            {
                idle = InUse ? 0 : idle + 1;
                if (idle < Checks) continue;
                log.LogInformation("PeekLab ends, because its page is closed and nobody is on the server");
                life.StopApplication();
                return;
            }
        }
        catch (OperationCanceledException) { }
    }
}
