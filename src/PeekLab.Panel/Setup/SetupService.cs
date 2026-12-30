using PeekLab.Panel.Maps;
using PeekLab.Panel.Windows;

namespace PeekLab.Panel.Setup;

/// <summary>Updating is the download of a new PeekLab, which the user can skip. Restarting is the end of it.</summary>
public enum SetupStatus { Running, Failed, NeedsGame, Updating, Restarting }

/// <param name="Percent">Of the whole setup.</param>
public sealed record SetupView(SetupStatus Status, string Title, string? Step = null, int Percent = 0, string? Problem = null);

/// <summary>Runs the setup when it is needed, and shows it on the page.</summary>
public sealed class SetupService(ServerSetup setup, GameServer game, MapLibrary maps, LiveFeed live, Updater updater,
    IHostApplicationLifetime life, ILogger<SetupService> log)
{
    private readonly Lock _lock = new();
    private int _asking;
    private CancellationTokenSource? _update;

    /// <summary>Null when there is nothing to show.</summary>
    public SetupView? View { get; private set; }

    /// <summary>Something runs that must not be interrupted.</summary>
    public bool IsBusy => View?.Status is SetupStatus.Running or SetupStatus.Updating or SetupStatus.Restarting;

    /// <summary>Gets a new version of PeekLab and changes to it. Without it, everything goes on with this one.</summary>
    /// <param name="args">Of this program.</param>
    /// <param name="openBrowser">Whether the new version may open the page. It does so only when no page is open.</param>
    public void BeginUpdate(Release release, IReadOnlyList<string> args, bool openBrowser)
    {
        var title = $"Updating PeekLab to version {release.Version}";
        _update = new();
        Show(new(SetupStatus.Updating, title));
        _ = Task.Run(async () =>
        {
            log.LogInformation("{Title}", title);
            try
            {
                var program = await updater.Get(release, (step, part) => Progress(new(SetupStatus.Updating, title, step, (int)(part * 100))), _update.Token);
                _update.Token.ThrowIfCancellationRequested();
                Show(new(SetupStatus.Restarting, title, "Restarting", 100));
                Updater.Start(program, args, openBrowser && !live.HasPages);
                life.StopApplication();
            }
            catch (Exception e)
            {
                if (_update.IsCancellationRequested) log.LogInformation("The user skipped the update");
                else log.LogError(e, "The update failed, so this version stays");
                Show(null);
                BeginIfNeeded();
                Updater.CleanUp();
            }
        });
    }

    /// <summary>Goes on with this version until the next start.</summary>
    public void SkipUpdate() => _update?.Cancel();

    /// <summary>Starts the setup when it is needed. Returns true when the server cannot be used yet.</summary>
    public bool BeginIfNeeded()
    {
        if (View is not null) return true;
        if (!setup.HasFiles || setup.Reason is not { } reason) return false;
        Begin(reason);
        return true;
    }

    /// <summary>Sets up the server again, also when it looks fine. Returns a problem or null.</summary>
    public string? Repair()
    {
        if (!setup.HasFiles) return "This copy of PeekLab has no files for the server. Run: just setup";
        Begin(setup.Reason ?? "Repairing the practice server");
        return null;
    }

    private void Begin(string title)
    {
        lock (_lock)
        {
            if (IsBusy) return;
            if (setup.Game is null) { Show(new(SetupStatus.NeedsGame, title)); return; }
            Show(new(SetupStatus.Running, title));
        }
        _ = Task.Run(() => Run(title));
    }

    private async Task Run(string title)
    {
        log.LogInformation("Setup: {Title}", title);
        try
        {
            await game.Stop();
            await setup.Run((step, part) => Progress(new(SetupStatus.Running, title, step, (int)(part * 100))));
            maps.Forget();
            game.Refresh();
            log.LogInformation("Setup: ready");
            Show(null);
        }
        catch (Exception e)
        {
            log.LogError(e, "The setup failed");
            Show(new(SetupStatus.Failed, title, Problem: e is SetupProblem ? e.Message : $"The setup could not finish: {e.Message}"));
        }
    }

    /// <summary>Several files are copied at once, so a report can come late. Only a real step forward goes to the page.</summary>
    private void Progress(SetupView next)
    {
        lock (_lock)
        {
            if (View is { } now && (next.Percent < now.Percent || (next.Percent == now.Percent && next.Step == now.Step))) return;
            if (View?.Step != next.Step) log.LogInformation("Setup: {Step}", next.Step);
            View = next;
        }
        live.Changed();
    }

    private void Show(SetupView? view)
    {
        View = view;
        live.Changed();
    }

    /// <summary>Opens a window of Windows, so that the page never sends a path. Returns a problem or null.</summary>
    public async Task<string?> AskForGame()
    {
        if (!OperatingSystem.IsWindows()) return "This works only on Windows.";
        if (Interlocked.Exchange(ref _asking, 1) == 1) return "The window to choose the folder is already open. It may be behind the browser.";
        try
        {
            if (await FolderDialog.Ask("Choose the folder of CS2. In Steam: right-click CS2, Manage, Browse local files.") is not { } chosen) return null;
            if (GameFolder.Around(chosen) is not { } found) return $"CS2 is not in this folder: {chosen}";
            setup.UseGame(found);
            Begin(setup.Reason ?? "Setting up PeekLab");
            return null;
        }
        finally { _asking = 0; }
    }
}
