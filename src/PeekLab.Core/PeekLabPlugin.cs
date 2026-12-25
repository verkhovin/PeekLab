using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Capabilities;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using PeekLab.Api;
using PeekLab.Domain;

namespace PeekLab.Core;

public sealed partial class PeekLabPlugin : BasePlugin
{
    public override string ModuleName => "PeekLab";
    public override string ModuleVersion => "0.1.0";

    private static readonly PluginCapability<IBotControllerApi> BotApi = new("botcontroller:api");
    private static readonly PluginCapability<ModeRegistry> Modes = new(PeekLabApi.Capability);

    private readonly IHud _hud = new ChatHud();
    private readonly Dictionary<int, Dictionary<string, string>> _changes = [];
    private readonly HashSet<int> _debug = [];
    private ArenaLoadResult _content = new([], []);
    private IBotDriver? _driver;
    // Bots and their settings belong to the whole server, so there is one session at a time for now.
    private Session? _session;
    private int _nextSeed;
    private Action? _restore;

    public override void Load(bool hotReload)
    {
        Capabilities.RegisterPluginCapability(Modes, () => ModeRegistry.Shared);
        ModeRegistry.Shared.Removing += OnModeRemoved;
        RegisterListener<Listeners.OnTick>(OnTick);
        RegisterListener<Listeners.OnMapEnd>(() =>
        {
            _restore = _session?.Abandon();
            _session = null;
        });
        RegisterListener<Listeners.OnMapStart>(_ =>
        {
            var restore = _restore;
            _restore = null;
            if (restore is not null) Server.NextFrame(restore);
        });
        RegisterListener<Listeners.OnClientDisconnect>(slot =>
        {
            _changes.Remove(slot);
            _debug.Remove(slot);
            if (_session?.Slot == slot) Stop("the player left");
        });
        RegisterListener<Listeners.OnPlayerTakeDamagePre>(OnDamage);

        _content = ArenaLoader.LoadFolder(Path.Combine(ModuleDirectory, "content", "arenas"));
        foreach (var issue in _content.Issues)
            Logger.Log(issue.IsError ? LogLevel.Error : LogLevel.Warning, "{Issue}", issue.ToString());
        Logger.LogInformation("Loaded {Count} arena sets", _content.Sets.Count);
    }

    public override void Unload(bool hotReload)
    {
        ModeRegistry.Shared.Removing -= OnModeRemoved;
        Stop("the plugin was unloaded");
    }

    private void OnModeRemoved(IPracticeMode mode)
    {
        if (_session?.Mode == mode) Stop("the mode was unloaded");
    }

    // ---- session ----

    private void Start(int slot, string modeId, string? setId)
    {
        if (ModeRegistry.Shared.Find(modeId) is not { } mode)
        {
            Tell(slot, $"There is no mode '{modeId}'. Modes: {List(ModeRegistry.Shared.Modes.Select(m => m.Id))}");
            return;
        }
        var sets = _content.Sets.Where(s => s.Map == Server.MapName && s.Mode == mode.Id).ToList();
        var set = setId is null ? sets.FirstOrDefault() : sets.FirstOrDefault(s => s.Id == setId);
        if (set is null)
        {
            Tell(slot, $"No such arena set for {mode.DisplayName} on {Server.MapName}. Sets: {List(sets.Select(s => s.Id))}");
            if (_content.Issues.Any(i => i.IsError)) Tell(slot, "Some arena files have errors, see the server log.");
            return;
        }
        foreach (var arena in set.Arenas)
            if (mode.Problem(arena) is { } problem) Logger.LogWarning("Set {Set}, arena {Arena} is skipped: {Problem}", set.Id, arena.Id, problem);
        set = set with { Arenas = set.Arenas.Where(a => mode.Problem(a) is null).ToList() };
        if (set.Arenas.Count == 0)
        {
            Tell(slot, $"{set.Name} has no arena that works with {mode.DisplayName}, see the server log.");
            return;
        }
        if (Utilities.GetPlayerFromSlot(slot)?.Team is not (CsTeam.Terrorist or CsTeam.CounterTerrorist))
        {
            Tell(slot, "Join a team first.");
            return;
        }
        if (_session is { } running && running.Slot != slot)
        {
            Tell(slot, "Another player is practising. Only one session can run at a time.");
            return;
        }
        // Looked up here, because BotController may load after this plugin.
        _driver ??= BotApi.Get() is { } api ? new BotControllerDriver(api) : throw new InvalidOperationException("BotController is not loaded.");

        Stop("a new session starts");
        var seed = _nextSeed > 0 ? _nextSeed : Random.Shared.Next(1, int.MaxValue);
        _nextSeed = 0;
        _session = new(slot, mode, set, seed, ChangesOf(slot), _driver, _hud, Logger) { Debug = _debug.Contains(slot) };
        _session.Start();
        Tell(slot, $"{mode.DisplayName}: {set.Name}. Use !stop to end, !restart to try the same rep again.");
    }

    private void Stop(string reason)
    {
        if (_session is not { } session) return;
        _session = null;
        session.Stop(reason);
        if (session.Results.Count == 0) return;
        Tell(session.Slot, $"{session.Results.Count} reps. {string.Join(", ", session.Mode.Summarize(session.Results).Select(l => $"{l.Label}: {l.Value}"))}");
    }

    private void OnTick()
    {
        if (_session is { } session) Guard(() => { if (session.Tick() is { } problem) Fail(problem); });
        TickSelfTest();
    }

    /// <summary>An error in a mode or in our own code ends the session, but never the plugin.</summary>
    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            Logger.LogError(e, "The session failed");
            Fail($"Error: {e.Message} Details are in the server log.");
        }
    }

    private void Fail(string problem)
    {
        var slot = _session?.Slot ?? -1;
        try { Stop(problem); }
        catch (Exception e) { Logger.LogError(e, "Cleaning up failed"); }
        if (slot >= 0) Tell(slot, $"Session ended. {problem}");
    }

    // ---- game events ----

    [GameEventHandler]
    public HookResult OnFire(EventWeaponFire e, GameEventInfo info) => Forward(s => s.OnFire(e.Userid?.Slot ?? -1));

    [GameEventHandler]
    public HookResult OnHurt(EventPlayerHurt e, GameEventInfo info) => Forward(s => s.OnHurt(e.Userid?.Slot ?? -1, e.Attacker?.Slot ?? -1));

    [GameEventHandler]
    public HookResult OnDeath(EventPlayerDeath e, GameEventInfo info) =>
        Forward(s => s.OnDeath(e.Userid?.Slot ?? -1, e.Attacker?.Slot ?? -1, e.Weapon, e.Headshot));

    private HookResult Forward(Action<Session> action)
    {
        if (_session is { } session) Guard(() => action(session));
        return HookResult.Continue;
    }

    private HookResult OnDamage(CCSPlayerPawn pawn, CTakeDamageInfo info)
    {
        if (_session is not { } session || pawn.OriginalController.Value is not { IsValid: true } victim) return HookResult.Continue;
        if (_checkingArenas && victim.Slot == _standIn) return HookResult.Handled;
        return session.Blocks(victim.Slot, info.GetHitGroup() == HitGroup_t.HITGROUP_HEAD) ? HookResult.Handled : HookResult.Continue;
    }

    // ---- commands ----

    [ConsoleCommand("css_start", "Start a session: !start <mode> [set]")]
    public void StartCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        var (mode, set) = (cmd.GetArg(1), cmd.ArgCount > 2 ? cmd.GetArg(2) : null);
        Later(player, slot =>
        {
            if (mode == "") Tell(slot, $"Use !start <mode> [set]. Modes: {List(ModeRegistry.Shared.Modes.Select(m => m.Id))}");
            else Start(slot, mode, set);
        });
    }

    [ConsoleCommand("css_stop", "End the session")]
    public void StopCommand(CCSPlayerController? player, CommandInfo cmd) => WithSession(player, _ => Stop("the player stopped it"));

    [ConsoleCommand("css_next", "Next arena")]
    public void NextCommand(CCSPlayerController? player, CommandInfo cmd) => Skip(player, 1);

    [ConsoleCommand("css_prev", "Previous arena")]
    public void PrevCommand(CCSPlayerController? player, CommandInfo cmd) => Skip(player, -1);

    private void Skip(CCSPlayerController? player, int step) => WithSession(player, s =>
    {
        if (s.Set.Arenas.Count == 1) Tell(s.Slot, "This set has only one arena.");
        s.Skip(step);
    });

    [ConsoleCommand("css_restart", "Play this rep again")]
    public void RestartCommand(CCSPlayerController? player, CommandInfo cmd) => WithSession(player, s => s.Restart());

    [ConsoleCommand("css_repeat", "Repeat this arena n times, or endlessly: !repeat [n]")]
    public void RepeatCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        var times = cmd.ArgCount > 1 ? cmd.GetArg(1) : "0";
        WithSession(player, s => { if (Change(s.Slot, "repeatCount", times)) s.ResetRepeats(); });
    }

    [ConsoleCommand("css_set", "Change a setting: !set <setting> <value>")]
    public void SetCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        var (name, value) = (cmd.GetArg(1), cmd.GetArg(2));
        Later(player, slot =>
        {
            if (name != "" && value != "") { Change(slot, name, value); return; }
            var now = _session?.Slot == slot ? _session.Resolve(null) : Settings.Resolve(new(), ChangesOf(slot));
            Tell(slot, "Use !set <setting> <value>. Changes start with the next rep.");
            foreach (var line in Settings.All.Select(s => $"{s.Name} {s.Read(now)}").Chunk(5)) Tell(slot, string.Join(", ", line));
        });
    }

    private bool Change(int slot, string name, string value)
    {
        if (Settings.Find(name) is not { } setting) { Tell(slot, $"There is no setting '{name}'. Type !set to see them all."); return false; }
        if (setting.Write(new(), value) is null) { Tell(slot, $"{setting.Name} must be {setting.Allowed}."); return false; }
        var changes = ChangesOf(slot);
        var after = new Dictionary<string, string>(changes) { [setting.Name] = value };
        var defaults = _session?.Slot == slot ? _session.Mode.Defaults : new ModeSettings();
        if (Settings.Conflict(Settings.Resolve(defaults, after)) is { } conflict) { Tell(slot, $"Not changed: {conflict}."); return false; }
        changes[setting.Name] = value;
        Tell(slot, $"{setting.Name} is now {value}, starting with the next rep.");
        return true;
    }

    [ConsoleCommand("css_debug", "Show bot states, sightings, reaction timers and the seed")]
    public void DebugCommand(CCSPlayerController? player, CommandInfo cmd) => Later(player, slot =>
    {
        var on = _debug.Add(slot) || !_debug.Remove(slot);
        if (_session?.Slot == slot) _session.Debug = on;
        Tell(slot, $"Debug text is {(on ? "on" : "off")}.");
    });

    [ConsoleCommand("peeklab_seed", "Use this session seed for the next !start, to replay a logged session")]
    [CommandHelper(minArgs: 1, usage: "<seed>", whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void SeedCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        if (int.TryParse(cmd.GetArg(1), out var seed) && seed > 0) _nextSeed = seed;
        cmd.ReplyToCommand($"Next session seed: {(_nextSeed > 0 ? _nextSeed : "random")}");
    }

    /// <summary>
    /// Commands run while the server handles a network message, and slow work there disconnects the player.
    /// So everything happens in the next frame.
    /// </summary>
    private void Later(CCSPlayerController? player, Action<int> action)
    {
        if (player is not { IsValid: true }) return;
        var slot = player.Slot;
        Server.NextFrame(() => Guard(() => action(slot)));
    }

    private void WithSession(CCSPlayerController? player, Action<Session> action) => Later(player, slot =>
    {
        if (_session is { } session && session.Slot == slot) action(session);
        else Tell(slot, "No session is running. Use !start <mode>.");
    });

    private Dictionary<string, string> ChangesOf(int slot) =>
        _changes.TryGetValue(slot, out var changes) ? changes : _changes[slot] = [];

    private void Tell(int slot, string text)
    {
        Logger.LogInformation("To slot {Slot}: {Text}", slot, text);
        _hud.Tell(slot, text);
    }

    private static string List(IEnumerable<string> items) => string.Join(", ", items) is { Length: > 0 } text ? text : "none";
}
