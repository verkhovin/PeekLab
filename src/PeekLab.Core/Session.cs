using System.Text;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using PeekLab.Api;
using PeekLab.Domain;

namespace PeekLab.Core;

/// <summary>Runs one player's session in the game. All decisions come from the Domain classes and the mode.</summary>
internal sealed class Session
{
    // The engine needs a few ticks after a teleport before positions and line of sight are right.
    private const int SettleTicks = 4;
    private const double RespawnRetry = 0.25;

    private sealed class Bot(int slot, nint pawn, BotBrain brain, BotSpot spot) : IPracticeBot
    {
        public int Slot => slot;
        public nint Pawn => pawn;
        public BotBrain Brain => brain;
        public BotSpot Spot => spot;
        public BotOutput Last { get; set; } = new(0, spot.Yaw, 0, 0, false, false);
        public string SpotId => spot.Id;
        public bool IsAlive => brain.State != BotState.Dead;
    }

    private sealed class Rep(ArenaDefinition arena, ModeSettings settings, int seed, SeededRandom random, RepPlan plan) : IRepContext
    {
        public ArenaDefinition Arena => arena;
        public ModeSettings Settings => settings;
        public int Seed => seed;
        public SeededRandom Random => random;
        public RepPlan Plan => plan;
        public List<Bot> Active { get; } = [];
        public IReadOnlyList<IPracticeBot> Bots => Active;
        public RepRecorder Recorder { get; set; } = new(0);
        public double LiveSince { get; set; }
        public int BotShots { get; set; }
        public int BotHits { get; set; }
        public double Now { get; set; }
        public TimeSpan Elapsed => TimeSpan.FromSeconds(Now - LiveSince);
        public RepOutcome? Outcome { get; private set; }
        public void EndRep(RepOutcome outcome) => Outcome ??= outcome;
    }

    private readonly IPracticeMode _mode;
    private readonly IBotDriver _driver;
    private readonly IHud _hud;
    private readonly ILogger _log;
    private readonly IReadOnlyDictionary<string, string> _changes;
    private readonly BotPool _pool;
    private readonly SeededRandom _random;
    private readonly ArenaRotation _rotation;
    private readonly SessionMachine _machine = new();
    private readonly List<RepResult> _results = [];
    private readonly Dictionary<int, double> _respawnedAt = [];

    private Rep? _rep;
    private string? _lastArena;
    private string[] _lastSpots = [];
    private int _settle, _tick;
    private double _endedAt = -1;
    private bool _replaySeed;
    private int _seed;

    /// <param name="changes">Settings the player changed. Read again for each rep.</param>
    public Session(int slot, IPracticeMode mode, ArenaSet set, int seed, IReadOnlyDictionary<string, string> changes,
        IBotDriver driver, IHud hud, ILogger log)
    {
        (Slot, _mode, Set, _changes, _driver, _hud, _log) = (slot, mode, set, changes, driver, hud, log);
        _pool = new(slot);
        _random = new(seed);
        _rotation = new(set.Arenas, _random);
        _machine.Changed += (from, to) => _log.LogDebug("Session {Slot}: {From} -> {To}", slot, from, to);
        _log.LogInformation("Session started: slot {Slot}, mode {Mode}, set {Set}, seed {Seed}", slot, mode.Id, set.Id, seed);
    }

    public int Slot { get; }
    public ArenaSet Set { get; }
    public IPracticeMode Mode => _mode;
    public bool Debug { get; set; }
    public SessionState State => _machine.State;
    public PlayerSpawn PlayerSpawn => _rep!.Plan.PlayerSpawn;
    public int RepSeed => _rep?.Seed ?? 0;
    public IReadOnlyList<RepResult> Results => _results;
    /// <summary>Time from the end of the last rep to the start of the current one.</summary>
    public double LastGap { get; private set; }

    public void Start() => _machine.Load(Server.CurrentTime);

    /// <summary>Plays the current rep again, with the same seed.</summary>
    public void Restart()
    {
        // A rep that is still loading has not been played yet, so it just loads again.
        _replaySeed = _rep is { LiveSince: > 0 };
        Reload();
    }

    public void Skip(int step)
    {
        _rotation.Skip(step, Resolve(null).ShuffleArenas);
        _rep = null;
        Reload();
    }

    public void ResetRepeats() => _rotation.ResetCount();

    private void Reload()
    {
        _endedAt = -1;
        _settle = 0;
        _machine.Load(Server.CurrentTime);
    }

    public ModeSettings Resolve(ArenaDefinition? arena) =>
        Settings.Resolve(_mode.Defaults, arena?.Overrides ?? new Dictionary<string, string>(), _changes);

    /// <summary>Ends the session and undoes everything it did to the server.</summary>
    public void Stop(string reason)
    {
        if (_machine.State == SessionState.Idle) return;
        _machine.Stop(Server.CurrentTime);
        _driver.ReleaseAll();
        if (Game.Pawn(Slot) is { } pawn) Game.Freeze(pawn, false);
        _pool.Clear();
        _log.LogInformation("Session stopped: slot {Slot}, {Reason}, {Count} reps", Slot, reason, _results.Count);
    }

    /// <summary>
    /// Ends the session when the map ends. Engine calls crash the server at that point, even reading the time.
    /// Call the returned action once the next map has started.
    /// </summary>
    public Action Abandon()
    {
        _machine.Stop(0);
        _driver.Forget();
        _log.LogInformation("Session dropped: slot {Slot}, the map ended, {Count} reps", Slot, _results.Count);
        return _pool.Restore;
    }

    // ---- per tick ----

    /// <summary>Returns an explanation when the session cannot go on.</summary>
    public string? Tick()
    {
        var now = (double)Server.CurrentTime;
        _tick++;
        if (Utilities.GetPlayerFromSlot(Slot) is not { IsValid: true } player) return "The player left.";
        if (player.Team is not (CsTeam.Terrorist or CsTeam.CounterTerrorist)) return "You left your team.";
        var before = _machine.State;
        if (!_machine.Tick(now)) return "The bots or the player could not be placed within 10 seconds.";
        if (_rep is not null) _rep.Now = now;

        switch (_machine.State)
        {
            case SessionState.Loading:
                if (before == SessionState.Result) _settle = 0;
                TickLoading(player, now);
                break;
            case SessionState.Countdown:
                HoldBots();
                break;
            case SessionState.Live:
                if (before == SessionState.Countdown) GoLive(now);
                TickLive(now);
                break;
            case SessionState.Result:
                HoldBots();
                break;
        }
        if (Debug && _tick % 8 == 0) _hud.Flash(Slot, DebugText(now));
        return null;
    }

    private void TickLoading(CCSPlayerController player, double now)
    {
        if (_settle > 0)
        {
            HoldBots();
            if (++_settle <= SettleTicks) return;
            var same = _lastArena == _rep!.Arena.Id;
            _lastArena = _rep.Arena.Id;
            _machine.Loaded(now, same);
            if (_machine.State == SessionState.Live) GoLive(now);
            else if (Game.Pawn(Slot) is { } pawn) Game.Freeze(pawn, true);
            return;
        }

        PlanRep();
        var enemy = player.Team == CsTeam.Terrorist ? CsTeam.CounterTerrorist : CsTeam.Terrorist;
        if (_pool.Take(_rep!.Plan.Bots.Count, enemy, now) is not { } bots) return;

        var ready = true;
        foreach (var c in bots.Append(player))
        {
            if (Game.Pawn(c.Slot) is not null) continue;
            ready = false;
            if (now - _respawnedAt.GetValueOrDefault(c.Slot, double.NegativeInfinity) < RespawnRetry) continue;
            _respawnedAt[c.Slot] = now;
            c.Respawn();
        }
        if (!ready) return;

        Place(player, bots, now);
        _settle = 1;
    }

    /// <summary>Makes the plan once per rep. Loading can take several ticks.</summary>
    private void PlanRep()
    {
        if (_rep is { Outcome: null, LiveSince: 0 }) return;
        var arena = _replaySeed ? _rep!.Arena : _rotation.Advance(Resolve(_rep?.Arena).RepeatCount, Resolve(null).ShuffleArenas);
        var avoid = _replaySeed || _lastArena != arena.Id ? [] : _lastSpots;
        var plan = _replaySeed ? _rep!.Plan : null;
        if (!_replaySeed) _seed = _random.NextSeed();
        _replaySeed = false;

        var random = new SeededRandom(_seed);
        var settings = Resolve(arena);
        // The plan is made even for a replay, so that the random sequence stays the same.
        var fresh = _mode.PlanRep(new(arena, settings, random, avoid));
        plan ??= fresh;
        if (plan.Bots.Count == 0) throw new InvalidOperationException($"Mode '{_mode.Id}' planned a rep without bots.");
        _rep = new Rep(arena, settings, _seed, random, plan);
        _lastSpots = plan.Bots.Select(b => b.Spot.Id).ToArray();
    }

    private void Place(CCSPlayerController player, IReadOnlyList<CCSPlayerController> bots, double now)
    {
        var rep = _rep!;
        rep.Active.Clear();
        for (var i = 0; i < rep.Plan.Bots.Count; i++)
        {
            var (plan, slot) = (rep.Plan.Bots[i], bots[i].Slot);
            var pawn = Game.Pawn(slot)!;
            var brain = new BotBrain(plan, Shift(pawn, plan.Spot, rep.Random), rep.Settings, rep.Random, now);
            Game.Equip(bots[i], pawn, rep.Settings.BotWeapon);
            Game.Teleport(pawn, brain.Home, 0, plan.Spot.Yaw);
            if (!_driver.Attach(slot, 0, plan.Spot.Yaw, plan.Spot.Stance))
                throw new InvalidOperationException("BotController did not accept the bot.");
            var bot = new Bot(slot, pawn.Handle, brain, plan.Spot);
            brain.Warning += text => _log.LogWarning("Arena {Arena}, spot {Spot}: bot {Text}", rep.Arena.Id, plan.Spot.Id, text);
            brain.Spotted += n =>
            {
                rep.Recorder.Sighting();
                _mode.OnBotSpotted(rep, bot, n);
            };
            rep.Active.Add(bot);
        }

        var human = Game.Pawn(Slot)!;
        Game.Equip(player, human, rep.Settings.PlayerWeapon);
        Game.Freeze(human, false);
        var spawn = rep.Plan.PlayerSpawn;
        Game.Teleport(human, spawn.Position, spawn.Pitch, spawn.Yaw);
    }

    /// <summary>A random place near the spot, or the spot itself when that place is blocked.</summary>
    private static Vec3 Shift(CCSPlayerPawn pawn, BotSpot spot, IRandom random)
    {
        var (sin, cos) = Math.SinCos(random.Range(0, 2 * Math.PI));
        var distance = random.Range(0, spot.JitterRadius);
        var moved = spot.Position with { X = spot.Position.X + (float)(cos * distance), Y = spot.Position.Y + (float)(sin * distance) };
        return Game.CanStandAt(pawn, spot.Position, moved) ? moved : spot.Position;
    }

    private void GoLive(double now)
    {
        var rep = _rep!;
        if (Game.Pawn(Slot) is { } pawn) Game.Freeze(pawn, false);
        LastGap = _endedAt < 0 ? 0 : now - _endedAt;
        rep.LiveSince = rep.Now = now;
        rep.Recorder = new(now);
        _log.LogInformation("Rep {Number}: arena {Arena}, spots {Spots}, seed {Seed}, gap {Gap:F2} s",
            _results.Count + 1, rep.Arena.Id, string.Join(' ', _lastSpots), rep.Seed, LastGap);
        _mode.OnRepStarted(rep);
    }

    private void TickLive(double now)
    {
        var rep = _rep!;
        var human = Game.Pawn(Slot);
        var visible = false;
        if (human is not null)
        {
            var (head, chest) = (Game.Head(human), Game.Chest(human));
            foreach (var bot in rep.Active.Where(b => b.IsAlive))
            {
                var pawn = Game.Pawn(bot.Slot);
                if (pawn is null || pawn.Handle != bot.Pawn)
                {
                    // The death event normally comes first. Without it the bot was removed or replaced.
                    _log.LogWarning("Arena {Arena}, spot {Spot}: the bot disappeared, restarting the rep", rep.Arena.Id, bot.SpotId);
                    Restart();
                    return;
                }
                var eyes = Game.Eyes(pawn);
                var mayswing = rep.Active.Count(b => b.IsAlive && b.Brain.IsOut) < rep.Settings.MaxActiveSwingers;
                var output = bot.Brain.Tick(new(now, Server.TickInterval, Game.Sees(pawn, eyes, head), Game.Sees(pawn, eyes, chest),
                    eyes, head, chest, Game.Position(pawn), Game.ToVec3(pawn.AbsVelocity), mayswing));
                bot.Last = output;
                if (output.ResetToSpot) Game.Teleport(pawn, bot.Brain.Home, output.Pitch, output.Yaw);
                if (!_driver.Apply(bot.Slot, output)) throw new InvalidOperationException("Lost control of a bot.");
                visible |= bot.Brain.SeesPlayer;
            }
        }
        rep.Recorder.Tick(Server.TickInterval, visible);
        _mode.OnTick(rep, rep.Elapsed);
        FinishIfEnded(now);
    }

    /// <summary>Keeps the bots still outside the live part.</summary>
    private void HoldBots()
    {
        if (_rep is null) return;
        foreach (var bot in _rep.Active.Where(b => b.IsAlive))
            if (Game.Pawn(bot.Slot) is { } pawn && pawn.Handle == bot.Pawn)
                _driver.Apply(bot.Slot, bot.Last with { Forward = 0, Left = 0, Fire = false });
    }

    private void FinishIfEnded(double now)
    {
        if (_rep is not { Outcome: { } outcome } rep || !_machine.EndRep(now)) return;
        _endedAt = now;
        var result = rep.Recorder.Finish(now, rep.Arena.Id, outcome);
        _results.Add(result);
        _log.LogInformation("Rep {Number} ended: {Outcome} after {Seconds:F1} s, {Peeks} peeks, {Exposed:F1} s exposed, first bullets {Hits}/{Shots}, bot hits {BotHits}/{BotShots}",
            _results.Count, outcome, result.Duration.TotalSeconds, result.Peeks, result.Exposed.TotalSeconds, result.FirstBulletHits, result.FirstBullets, rep.BotHits, rep.BotShots);
        if (!Debug)
            _hud.Flash(Slot, $"{(outcome == RepOutcome.Success ? "Success" : "You died")}\n" +
                FormattableString.Invariant($"{result.Peeks} peeks, {result.Exposed.TotalSeconds:F1} s exposed\nRep {_results.Count}, {_results.Count(r => r.Outcome == RepOutcome.Success)} won"));
        _mode.OnRepEnded(rep, result);
    }

    // ---- game events ----

    public void OnFire(int slot)
    {
        if (State != SessionState.Live) return;
        if (slot == Slot) _rep!.Recorder.PlayerFired(Server.CurrentTime);
        else if (Find(slot) is not null) _rep!.BotShots++;
    }

    public void OnHurt(int victim, int attacker)
    {
        if (State != SessionState.Live) return;
        if (attacker == Slot && Find(victim) is not null) _rep!.Recorder.PlayerHit(Server.CurrentTime);
        else if (victim == Slot && Find(attacker) is not null) _rep!.BotHits++;
    }

    public void OnDeath(int victim, int attacker, string weapon, bool headshot)
    {
        if (State != SessionState.Live) return;
        var rep = _rep!;
        rep.Now = Server.CurrentTime;
        if (victim == Slot) _mode.OnPlayerDied(rep, Find(attacker));
        else if (Find(victim) is { IsAlive: true } bot)
        {
            bot.Brain.Die();
            _driver.Release(bot.Slot);
            if (attacker == Slot) rep.Recorder.Kill(headshot);
            _mode.OnBotKilled(rep, bot, new(weapon, headshot));
        }
        FinishIfEnded(rep.Now);
    }

    /// <summary>A bot that respawns by itself must not start playing with its own AI.</summary>
    public void OnSpawn(int slot)
    {
        if (slot == Slot || Game.Pawn(slot) is not { } pawn) return;
        if (_rep?.Active.Any(b => b.Slot == slot && b.IsAlive) == true) return;
        _driver.Attach(slot, 0, pawn.EyeAngles.Y, Stance.Stand);
    }

    /// <summary>True when this damage must not happen.</summary>
    public bool Blocks(int victim, bool head) =>
        State != SessionState.Live ? victim == Slot || Find(victim) is not null
        : _rep!.Settings.HeadshotOnly && !head && Find(victim) is not null;

    private Bot? Find(int slot) => _rep?.Active.FirstOrDefault(b => b.Slot == slot);

    public string DebugText(double now)
    {
        var text = new StringBuilder($"{State}, seed {_rep?.Seed}, arena {_rep?.Arena.Id}");
        foreach (var bot in _rep?.Active ?? [])
        {
            var b = bot.Brain;
            text.Append($"\n{bot.SpotId}: {b.State}, sightings {b.Sightings}, {(b.SeesPlayer ? "sees you" : "blind")}");
            if (b.ReactsAt is { } at && at > now) text.Append($", shoots in {(at - now) * 1000:F0} ms");
        }
        return text.ToString();
    }
}
