using System.Diagnostics;
using System.Net.NetworkInformation;
using PeekLab.Domain;

namespace PeekLab.Panel;

public enum ServerStatus { Stopped, Starting, Ready, Stopping, Failed }

/// <param name="Problem">One readable sentence when it failed.</param>
/// <param name="NextMap">The map that is loading while the server keeps running, or null.</param>
/// <param name="Connected">Whether the plugin is talking to us right now.</param>
public sealed record ServerView(ServerStatus Status, string? Problem, string? Map, bool Connected, string Address, string LogPath, IReadOnlyList<string> Maps, string? NextMap = null);

/// <summary>Starts and stops the one CS2 server that belongs to this backend, and never touches another one.</summary>
public sealed class GameServer(PanelOptions options, IGameLauncher launcher, PluginLink link, LiveFeed live, ILogger<GameServer> log) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<string> _maps = launcher.Maps;
    private IGameProcess? _process;
    private (ServerStatus Status, string? Problem, string? Map) _now = (ServerStatus.Stopped, null, null);

    private string? _nextMap;

    /// <summary>The address the backend listens on, for the plugin.</summary>
    public string LinkUrl { get; set; } = "";

    public ServerView View => new(_now.Status, _now.Problem, link.State?.Map ?? _now.Map, link.State is not null,
        $"127.0.0.1:{options.GamePort}", launcher.LogPath, _maps, _nextMap);

    /// <summary>After the setup, which can bring new maps.</summary>
    public void Refresh()
    {
        _maps = launcher.Maps;
        live.Changed();
    }

    /// <summary>Returns why it cannot start, or null. Whether it becomes ready shows in <see cref="View"/>.</summary>
    public async Task<string?> Start(string map)
    {
        await _gate.WaitAsync();
        try
        {
            if (_process is not null) return "The server is already running.";
            if (launcher.Problem is { } problem) return Fail(problem);
            if (!_maps.Contains(map)) return $"The map {map} is not on this server.";
            if (IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(e => e.Port == options.GamePort))
                return Fail($"Another program already uses port {options.GamePort}. If another practice server is running, stop it first.");

            string[] args =
            [
                "-dedicated", "-console", "-condebug", "-ip", "127.0.0.1", "-port", $"{options.GamePort}", "-maxplayers", "64",
                "+sv_lan", "1", "+game_type", "0", "+game_mode", "0", "+map", map,
                .. options.ServerArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            ];
            IGameProcess process;
            try
            {
                process = launcher.Start(args, new Dictionary<string, string> { [Link.UrlVariable] = LinkUrl, [Link.KeyVariable] = link.Open() });
            }
            catch (Exception e)
            {
                log.LogError(e, "Starting the server failed");
                return Fail($"The server program did not start: {e.Message}");
            }
            _process = process;
            Set(ServerStatus.Starting, null, map);
            _ = Watch(process);
            return null;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Changes the map of the running server. The player stays connected.</summary>
    public async Task<string?> ChangeMap(string map)
    {
        if (!_maps.Contains(map)) return $"The map {map} is not on this server.";
        IGameProcess? process;
        await _gate.WaitAsync();
        try
        {
            if (_now.Status != ServerStatus.Ready || link.State is null) return "The server is not ready yet.";
            if (_nextMap is not null) return "The server is already loading another map.";
            if (link.State.Map == map) return null;
            (process, _nextMap) = (_process, map);
        }
        finally { _gate.Release(); }
        live.Changed();

        if (await link.Run(PanelAction.Map, name: map) is { } problem)
        {
            _nextMap = null;
            live.Changed();
            return problem;
        }
        _ = Arrive(process!, map);
        return null;
    }

    private async Task Arrive(IGameProcess process, string map)
    {
        var deadline = Task.Delay(options.MapLimit);
        while (true)
        {
            var changed = link.Changed;
            if (link.State?.Map == map) break;
            if (await Task.WhenAny(process.Exited, deadline, changed) != changed) break;
        }
        _nextMap = null;
        // When the server ended, the page already gets the reason.
        if (link.State?.Map != map && !process.Exited.IsCompleted) log.LogWarning("The map {Map} did not load in time", map);
        live.Changed();
    }

    public Task Stop() => Stop(null);

    /// <param name="only">Do nothing when another server runs by now.</param>
    private async Task Stop(IGameProcess? only)
    {
        await _gate.WaitAsync();
        try
        {
            if (only is not null && _process != only) return;
            if (_process is not { } process) { Set(ServerStatus.Stopped, null, null); return; }
            Set(ServerStatus.Stopping, null, _now.Map);
            _process = null;
            process.Kill();
            await process.Exited;
            link.Drop();
            Set(ServerStatus.Stopped, null, null);
        }
        finally { _gate.Release(); }
    }

    private async Task Watch(IGameProcess process)
    {
        var deadline = Task.Delay(options.StartLimit);
        while (true)
        {
            var changed = link.Changed;
            if (link.State is not null || link.Refused is not null) break;
            if (await Task.WhenAny(process.Exited, deadline, changed) != changed) break;
        }
        await Finish(process, () =>
        {
            if (process.Exited.IsCompleted) return "The server closed while it was starting.";
            if (link.Refused is { } refused) return refused;
            if (link.State is null) return "The server started, but PeekLab did not answer. A CS2 update may have broken the plugins.";
            Set(ServerStatus.Ready, null, _now.Map);
            _ = StopWhenLeft(process);
            return null;
        });
        await process.Exited;
        await Finish(process, () => "The server closed unexpectedly.");
    }

    /// <summary>Nobody should play a real match while the practice server still runs, and nobody remembers to stop it.</summary>
    private async Task StopWhenLeft(IGameProcess process)
    {
        string? played = null;
        long? leftAt = null;
        while (_process == process && !process.Exited.IsCompleted)
        {
            var changed = link.Changed;
            if (link.State is { Player: not PlayerState.None } here) (played, leftAt) = (here.Map, null);
            // Before the first visit the server waits. Without a link nobody knows who is there.
            if (played is null || leftAt is null && link.State is not { Player: PlayerState.None }) { await Task.WhenAny(process.Exited, changed); continue; }

            leftAt ??= Stopwatch.GetTimestamp();
            var limit = _nextMap is not null || link.State is { } now && now.Map != played ? options.LeaveLimitNewMap : options.LeaveLimit;
            var rest = limit - Stopwatch.GetElapsedTime(leftAt.Value);
            if (rest > TimeSpan.Zero) { await Task.WhenAny(process.Exited, changed, Task.Delay(rest)); continue; }
            log.LogInformation("The player left, so the server stops");
            await Stop(process);
            return;
        }
    }

    /// <summary>Does nothing when this process was stopped or replaced in the meantime.</summary>
    private async Task Finish(IGameProcess process, Func<string?> check)
    {
        await _gate.WaitAsync();
        try
        {
            if (_process != process || check() is not { } problem) return;
            _process = null;
            if (process.Exited.IsCompleted) log.LogWarning("The server program ended by itself with code 0x{Code:X8}", process.ExitCode);
            process.Kill();
            await process.Exited;
            link.Drop();
            Fail(problem);
        }
        finally { _gate.Release(); }
    }

    private string Fail(string problem)
    {
        log.LogWarning("Server: {Problem}", problem);
        Set(ServerStatus.Failed, problem, null);
        return problem;
    }

    private void Set(ServerStatus status, string? problem, string? map)
    {
        if (_now.Status != status) log.LogInformation("Server: {Status}", status);
        _now = (status, problem, map);
        live.Changed();
    }

    public async ValueTask DisposeAsync() => await Stop();
}
