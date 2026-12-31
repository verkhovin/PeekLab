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

    private readonly GameHud _hud = new();
    private readonly Dictionary<int, PlayerSettings> _settings = [];
    private readonly HashSet<int> _debug = [];
    // Only the control panel fills it, and it belongs to the one local user.
    private readonly RatingBook _ratings = new();
    private ArenaLoadResult _content = new([], []);
    private IReadOnlyList<Preset> _presets = [];
    private IBotDriver? _driver;
    // Bots and their settings belong to the whole server, so there is one session at a time for now.
    private Session? _session;
    private int _nextSeed;
    private Action? _restore;

    public override void Load(bool hotReload)
    {
        if (!SteadyTicks.Ask()) Logger.LogWarning("Windows did not allow exact timing. The server may miss ticks");
        Capabilities.RegisterPluginCapability(Modes, () => ModeRegistry.Shared);
        ModeRegistry.Shared.Removing += OnModeRemoved;
        RegisterListener<Listeners.OnTick>(OnTick);
        RegisterListener<Listeners.OnMapEnd>(() =>
        {
            _hud.Forget();
            _restore = _session?.Abandon();
            _session = null;
        });
        RegisterListener<Listeners.OnMapStart>(_ =>
        {
            var restore = _restore;
            _restore = null;
            if (restore is not null) Server.NextFrame(restore);
        });
        RegisterListener<Listeners.OnEntitySpawned>(RemoveDoor);
        RegisterListener<Listeners.OnClientDisconnect>(slot =>
        {
            _settings.Remove(slot);
            _debug.Remove(slot);
            _hud.TextOnly = false;
            if (_session?.Slot == slot) Stop("the player left");
        });
        RegisterListener<Listeners.OnPlayerTakeDamagePre>(OnDamage);

        _content = ArenaLoader.LoadFolder(Path.Combine(ModuleDirectory, "content", "arenas"));
        var (presets, issues) = Preset.LoadFolder(Path.Combine(ModuleDirectory, "content", "presets"));
        _presets = presets;
        foreach (var issue in _content.Issues.Concat(issues))
            Logger.Log(issue.IsError ? LogLevel.Error : LogLevel.Warning, "{Issue}", issue.ToString());
        Logger.LogInformation("Loaded {Count} arena sets and {Presets} presets", _content.Sets.Count, _presets.Count);
        _link = PanelLink.FromEnvironment();
    }

    public override void Unload(bool hotReload)
    {
        ModeRegistry.Shared.Removing -= OnModeRemoved;
        Stop("the plugin was unloaded");
        _link?.Dispose();
    }

    /// <summary>
    /// The doors of Nuke start closed, and bots cannot open them. Without them, bots can come through squeaky and the B doors.
    /// The game makes them again in every new round. Other maps keep their doors, because their arenas were made with them.
    /// </summary>
    private void RemoveDoor(CEntityInstance entity)
    {
        if (entity.DesignerName != "prop_door_rotating" || Server.MapName != "de_nuke") return;
        // Not at once, because the game is still working on it.
        Server.NextFrame(() =>
        {
            if (!entity.IsValid) return;
            entity.Remove();
            Logger.LogInformation("Removed a door");
        });
    }

    private void OnModeRemoved(IPracticeMode mode)
    {
        if (_session?.Mode == mode) Stop("the mode was unloaded");
    }

    // ---- session ----

    /// <summary>Starts a session. Returns what to tell the player when that is not possible.</summary>
    /// <param name="arenas">Empty means the first set that fits.</param>
    /// <param name="choices">Replaces the preset and the changed settings of the player.</param>
    private string? Start(int slot, string modeId, IReadOnlyList<ArenaRef> arenas, (string? Preset, IReadOnlyDictionary<string, string> Changes)? choices = null)
    {
        if (ModeRegistry.Shared.Find(modeId) is not { } mode)
            return $"There is no mode '{modeId}'. Modes: {List(ModeRegistry.Shared.Modes.Select(m => m.Id))}";
        var (choice, problem) = ArenaChoice.Make(_content.Sets, Server.MapName, mode, arenas, text => Logger.LogWarning("{Skipped}", text));
        if (choice is null) return problem + (_content.Issues.Any(i => i.IsError) ? " Some arena files have errors, see the server log." : "");
        if (Utilities.GetPlayerFromSlot(slot)?.Team is not (CsTeam.Terrorist or CsTeam.CounterTerrorist)) return "Join a team first.";
        if (_session is { } running && running.Slot != slot) return "Another player is practising. Only one session can run at a time.";

        var settings = SettingsOf(slot);
        if (choices is { } wanted)
        {
            settings = new(_ratings);
            if (settings.Use(wanted.Preset, _presets, mode) is { } refused) return refused;
            foreach (var (name, value) in wanted.Changes) settings.Put(name, value);
            if (settings.Check(mode) is { } conflict) return conflict;
            _settings[slot] = settings;
        }
        // Looked up here, because BotController may load after this plugin.
        _driver ??= BotApi.Get() is { } api ? new BotControllerDriver(api) : throw new InvalidOperationException("BotController is not loaded.");

        var bots = Stop("a new session starts", keepBots: true);
        var seed = _nextSeed > 0 ? _nextSeed : Random.Shared.Next(1, int.MaxValue);
        _nextSeed = 0;
        Session session;
        try { session = new(slot, mode, choice, seed, settings, _driver, _hud, Logger, bots) { Debug = _debug.Contains(slot) }; }
        catch { bots?.Clear(); throw; }
        session.RepEnded += (rep, rating, again) => Report(session, rep, rating, again);
        _session = session;
        _session.Start();
        Tell(slot, $"{mode.DisplayName}: {choice.Set.Name}. Use !stop to end, !restart to try the same rep again.");
        return null;
    }

    private BotPool? Stop(string reason, bool keepBots = false)
    {
        if (_session is not { } session) return null;
        _session = null;
        var bots = session.Stop(reason, keepBots);
        if (session.Results.Count == 0) return bots;
        Tell(session.Slot, $"{session.Results.Count} reps. {string.Join(", ", session.Mode.Summarize(session.Results).Select(l => $"{l.Label}: {l.Value}"))}");
        return bots;
    }

    private void OnTick()
    {
        // The settings switch it off, but the game may want one when a player comes back to an empty server.
        if (Server.TickCount % 32 == 0 && Game.IsWarmup()) Server.ExecuteCommand("mp_warmup_end");
        if (_session is { } session) Guard(() => { if (session.Tick() is { } problem) Fail(problem); });
        TickSelfTest();
        TickLink();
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

    /// <summary>The game has put everybody back at the normal spawns, for example because it thinks that a new match starts.</summary>
    [GameEventHandler]
    public HookResult OnRound(EventRoundStart e, GameEventInfo info)
    {
        if (_session is not null) Logger.LogInformation("The game started a new round, so the rep starts again");
        return Forward(s => s.PlaceAgain());
    }

    /// <summary>The server puts everybody in a team, see gamemode_casual_server.cfg. This is for when it does not.</summary>
    [GameEventHandler]
    public HookResult OnJoined(EventPlayerConnectFull e, GameEventInfo info)
    {
        if (e.Userid is not { IsValid: true, IsBot: false, IsHLTV: false } player) return HookResult.Continue;
        var slot = player.Slot;
        AddTimer(1, () =>
        {
            if (Utilities.GetPlayerFromSlot(slot) is { IsValid: true, IsBot: false, Team: CsTeam.None } waiting) waiting.ChangeTeam(CsTeam.Terrorist);
        });
        return HookResult.Continue;
    }

    /// <summary>The round never starts again, so somebody who joins it late would have to wait forever.</summary>
    [GameEventHandler]
    public HookResult OnTeam(EventPlayerTeam e, GameEventInfo info)
    {
        if (e.Disconnect || e.Isbot || e.Userid is not { IsValid: true } player) return HookResult.Continue;
        var slot = player.Slot;
        AddTimer(1, () =>
        {
            if (_session is null && Utilities.GetPlayerFromSlot(slot) is { IsValid: true, PawnIsAlive: false, Team: CsTeam.Terrorist or CsTeam.CounterTerrorist } waiting)
                waiting.Respawn();
        });
        return HookResult.Continue;
    }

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

    [ConsoleCommand("css_start", "Start a session: !start <mode> [set] [arena,arena]")]
    public void StartCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        var (mode, set, only) = (cmd.GetArg(1), cmd.GetArg(2), cmd.GetArg(3).Split(',', StringSplitOptions.RemoveEmptyEntries));
        Later(player, slot =>
        {
            if (mode == "") Tell(slot, $"Use !start <mode> [set] [arena,arena]. Modes: {List(ModeRegistry.Shared.Modes.Select(m => m.Id))}");
            else TellIfAny(slot, Start(slot, mode, set == "" ? [] : only.Length == 0 ? [new(set)] : only.Select(a => new ArenaRef(set, a)).ToList()));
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
        WithSession(player, s => TellIfAny(s.Slot, Repeat(s, times)));
    }

    [ConsoleCommand("css_set", "Change a setting: !set <setting> <value>")]
    public void SetCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        var (name, value) = (cmd.GetArg(1), cmd.GetArg(2));
        Later(player, slot =>
        {
            if (name != "" && value != "") { TellIfAny(slot, Change(slot, name, value)); return; }
            var now = _session?.Slot == slot ? _session.Resolve(_session.Arena) : SettingsOf(slot).Resolve(null, null);
            Tell(slot, "Use !set <setting> <value>. Changes start with the next rep.");
            foreach (var line in Settings.All.Select(s => $"{s.Name} {s.Read(now)}").Chunk(5)) Tell(slot, string.Join(", ", line));
        });
    }

    [ConsoleCommand("css_reset", "Undo !set for one setting, or for all: !reset [setting]")]
    public void ResetCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        var name = cmd.GetArg(1);
        Later(player, slot => TellIfAny(slot, Reset(slot, name == "" ? null : name)));
    }

    [ConsoleCommand("css_preset", "Use a preset: !preset <name>, or !preset none")]
    public void PresetCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        var name = cmd.GetArg(1);
        Later(player, slot =>
        {
            if (name == "") Tell(slot, $"Use !preset <name>. Presets: none, {(_ratings.Rules is null ? "" : "rating, ")}{List(_presets.Select(p => p.Id))}");
            else TellIfAny(slot, UsePreset(slot, name == "none" ? null : name));
        });
    }

    // Each of these returns what to tell the player when it did not work.

    private string? Repeat(Session session, string times)
    {
        if (Change(session.Slot, "repeatCount", times) is { } problem) return problem;
        session.ResetRepeats();
        return null;
    }

    private string? Change(int slot, string name, string value)
    {
        if (SettingsOf(slot).Change(name, value, ModeOf(slot)) is { } problem) return problem;
        Tell(slot, $"{Settings.Find(name)!.Name} is now {value}, starting with the next rep.{(SettingsOf(slot) is { Rated: true, Counts: false } ? " Your rating stays as it is until you undo this with !reset." : "")}");
        return null;
    }

    private string? Reset(int slot, string? name)
    {
        if (SettingsOf(slot).Reset(name, ModeOf(slot)) is { } problem) return problem;
        Tell(slot, $"{(name is null ? "All settings are" : $"{Settings.Find(name)!.Name} is")} back to normal, starting with the next rep.");
        return null;
    }

    private string? UsePreset(int slot, string? id)
    {
        if (SettingsOf(slot).Use(id, _presets, ModeOf(slot)) is { } problem) return problem;
        Tell(slot, $"Preset: {(SettingsOf(slot).Rated ? "my rating" : SettingsOf(slot).Preset?.Name ?? "none")}, starting with the next rep.");
        return null;
    }

    private IPracticeMode? ModeOf(int slot) => _session?.Slot == slot ? _session.Mode : null;

    [ConsoleCommand("css_map", "Change the map: !map <name>")]
    public void MapCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        var map = cmd.GetArg(1);
        Later(player, slot => TellIfAny(slot, map == "" ? "Use !map <name>, for example !map de_mirage." : ChangeMap(map)));
    }

    [ConsoleCommand("css_debug", "Show bot states, sightings, reaction timers and the seed")]
    public void DebugCommand(CCSPlayerController? player, CommandInfo cmd) => Later(player, slot =>
    {
        var on = _debug.Add(slot) || !_debug.Remove(slot);
        if (_session?.Slot == slot) _session.Debug = on;
        Tell(slot, $"Debug text is {(on ? "on" : "off")}.");
    });

    [ConsoleCommand("css_hud", "Show the panel at the side, or text in the centre instead")]
    public void HudCommand(CCSPlayerController? player, CommandInfo cmd) => Later(player, slot =>
    {
        if (!GameHud.HasPanel) { Tell(slot, "This server has no panel to show."); return; }
        _hud.TextOnly = !_hud.TextOnly;
        if (_hud.TextOnly) _hud.Hide();
        Tell(slot, _hud.TextOnly ? "Results are now text in the centre. Use !hud for the panel." : "Results are now in the panel at the side. If you do not see it, use !hud again.");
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

    private PlayerSettings SettingsOf(int slot) =>
        _settings.TryGetValue(slot, out var settings) ? settings : _settings[slot] = new(_ratings);

    private void TellIfAny(int slot, string? text)
    {
        if (text is not null) Tell(slot, text);
    }

    private void Tell(int slot, string text)
    {
        Logger.LogInformation("To slot {Slot}: {Text}", slot, text);
        _hud.Tell(slot, text);
    }

    private static string List(IEnumerable<string> items) => string.Join(", ", items) is { Length: > 0 } text ? text : "none";
}
