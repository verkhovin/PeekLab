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

    private sealed class Bot(int slot, nint pawn, BotBrain brain, BotSpot spot, Rep rep) : IPracticeBot, ISwinger
    {
        public int Slot => slot;
        public nint Pawn => pawn;
        public BotBrain Brain => brain;
        public BotSpot Spot => spot;
        public BotOutput Last { get; set; } = new(0, spot.Yaw, 0, 0, false, false, spot.Stance == Stance.Crouch);
        /// <summary>When it last came to see the player, and how far away the crosshair was then.</summary>
        public (double At, float Off)? Saw { get; set; }
        public string SpotId => spot.Id;
        public bool IsAlive => brain.State != BotState.Dead;
        public bool IsReady => brain.IsReady;
        public void Activate(TimeSpan? after = null) => brain.Activate(rep.Now, after?.TotalSeconds);
    }

    private sealed class Rep(ArenaDefinition arena, ModeSettings settings, int seed, SeededRandom random, RepPlan plan, IHud hud, int slot, bool counts, bool again) : IRepContext
    {
        public ArenaDefinition Arena => arena;
        public ModeSettings Settings => settings;
        public int Seed => seed;
        public SeededRandom Random => random;
        IRandom IRepContext.Random => random;
        public RepPlan Plan => plan;
        /// <summary>Whether the rating changes at the end.</summary>
        public bool Counts => counts;
        /// <summary>The player restarted this rep, and knows where the bots are.</summary>
        public bool Again => again;
        public List<Bot> Active { get; } = [];
        public IReadOnlyList<IPracticeBot> Bots => Active;
        public RepRecorder Recorder { get; set; } = new(0);
        public double LiveSince { get; set; }
        public int BotShots { get; set; }
        public int BotHits { get; set; }
        public int SlideShots { get; set; }
        public int SlideHits { get; set; }
        public double Now { get; set; }
        public string? KilledBy { get; set; }
        public Death? Death { get; set; }
        public RouteTracker Route { get; } = new(arena.Route);
        public int ZonesEntered => Route.Entered;
        public PlayerSpawn Spawn => plan.PlayerSpawn;
        public Vec3 PlayerPosition { get; set; } = plan.PlayerSpawn.Position;
        public object? State { get; set; }
        public SwingDirector? Director { get; set; }
        public bool WantsRestart { get; private set; }
        public TimeSpan Elapsed => TimeSpan.FromSeconds(Now - LiveSince);
        public RepOutcome? Outcome { get; private set; }
        public void EndRep(RepOutcome outcome) => Outcome ??= outcome;
        public void RestartRep() => WantsRestart = true;
        public void Show(string text) => hud.Flash(slot, text);
    }

    private readonly IPracticeMode _mode;
    private readonly IBotDriver _driver;
    private readonly IHud _hud;
    private readonly ILogger _log;
    private readonly PlayerSettings _settings;
    private readonly ArenaChoice _choice;
    private readonly BotPool _pool;
    private readonly Markings _marks = new();
    /// <inheritdoc cref="Markings.AreaReach"/>
    public float? AreaReach => _marks.AreaReach;
    private readonly int _mostBots;
    private readonly SeededRandom _random;
    private readonly ArenaRotation _rotation;
    private readonly SessionMachine _machine = new();
    private readonly StartKey _key = new();
    private readonly List<RepResult> _results = [];
    private readonly Dictionary<int, double> _respawnedAt = [];

    private Rep? _rep;
    private string? _lastArena;
    private string[] _lastSpots = [];
    private int _settle, _tick;
    private int _putBack;
    private double _endedAt = -1;
    private string _resultText = "";
    private HudResult? _result;
    private RatingChange? _ratingChange;
    private bool _replaySeed, _planAgain;
    private int _seed;

    /// <param name="settings">What the player chose. Read again for each rep.</param>
    /// <param name="pool">The bots of the session before this one.</param>
    public Session(int slot, IPracticeMode mode, ArenaChoice choice, int seed, PlayerSettings settings,
        IBotDriver driver, IHud hud, ILogger log, BotPool? pool = null)
    {
        (Slot, _mode, _choice, _settings, _driver, _hud, _log) = (slot, mode, choice, settings, driver, hud, log);
        var set = choice.Set;
        _pool = pool ?? new(slot, log);
        _random = new(seed);
        _rotation = new(set.Arenas, _random);
        // Adding bots is slow, so all that any arena may need join at the start.
        // The number can differ per rep, because some bots bring partners. Here everybody is lucky.
        var trial = new SeededRandom(seed);
        _mostBots = set.Arenas.Max(a => Enumerable.Range(0, 20).Max(_ => _mode.PlanRep(new(Partners.Everybody(a), Resolve(a), trial, [])).Bots.Count));
        _machine.Changed += (from, to) => _log.LogDebug("Session {Slot}: {From} -> {To}", slot, from, to);
        _log.LogInformation("Session started: slot {Slot}, mode {Mode}, set {Set}, seed {Seed}", slot, mode.Id, set.Id, seed);
    }

    /// <summary>After each rep. The rating change is null when the rep did not count. The last value is true for a restarted rep.</summary>
    public event Action<RepResult, RatingChange?, bool>? RepEnded;

    public int Slot { get; }
    public ArenaSet Set => _choice.Set;
    public IPracticeMode Mode => _mode;
    public bool Debug { get; set; }
    public SessionState State => _machine.State;
    public PlayerSpawn PlayerSpawn => _rep!.Plan.PlayerSpawn;
    public ArenaDefinition? Arena => _rep?.Arena;
    /// <summary>The living bots of this rep.</summary>
    public IEnumerable<(int Slot, string SpotId, int Sightings)> Enemies =>
        _rep?.Active.Where(b => b.IsAlive).Select(b => (b.Slot, b.SpotId, b.Brain.Sightings)) ?? [];
    /// <summary>For tests: what the living bots should be doing.</summary>
    public IEnumerable<(int Slot, bool Crouches, bool Slides, SwingStyle? Style)> Stances =>
        _rep?.Active.Where(b => b.IsAlive).Select(b => (b.Slot, b.Last.Crouch, b.Brain.IsSliding, b.Brain.ShownStyle)) ?? [];
    public int RepSeed => _rep?.Seed ?? 0;
    public IReadOnlyList<RepResult> Results => _results;
    /// <summary>How many swinging bots there were in all reps, and how many of them were seen before they swung.</summary>
    public (int Found, int All) Hidden { get; private set; }
    /// <summary>How fast the bots moved when they fired, for the self-test.</summary>
    public List<float> ShotSpeeds { get; } = [];
    /// <summary>Time from the end of the last rep until the current one was ready for the player.</summary>
    public double LastGap { get; private set; }

    public void Start() => _machine.Load(Server.CurrentTime);

    /// <summary>Plays the current rep again, with the same seed.</summary>
    public void Restart()
    {
        // A rep that is still loading has not been played yet, so it just loads again.
        _replaySeed = _rep is { LiveSince: > 0 };
        Reload();
    }

    /// <summary>Something else moved everybody. What was played of this rep does not count.</summary>
    public void PlaceAgain()
    {
        if (_machine.State != SessionState.Idle) Reload();
    }

    public void Skip(int step)
    {
        _rotation.Skip(step, Resolve(null).ShuffleArenas);
        _rep = null;
        Reload();
    }

    /// <summary>The set and the ID that an arena of this session has in its file.</summary>
    public SessionArena Origin(string arenaId) => _choice.Origins[IndexOf(arenaId)];

    private int IndexOf(string arenaId) => Set.Arenas.TakeWhile(a => a.Id != arenaId).Count();

    /// <summary>What the control panel shows.</summary>
    public SessionInfo Info
    {
        get
        {
            var values = Resolve(Arena);
            return new(_mode.Id, _choice.Origins, Arena is { } arena ? IndexOf(arena.Id) : null, _settings.Difficulty,
                _settings.Changes, Settings.All.ToDictionary(s => s.Name, s => s.Read(values)),
                _results.Count, _results.Count(r => r.Outcome == RepOutcome.Success));
        }
    }

    public void ResetRepeats() => _rotation.ResetCount();

    private void Reload()
    {
        _endedAt = -1;
        _settle = 0;
        _machine.Load(Server.CurrentTime);
    }

    public ModeSettings Resolve(ArenaDefinition? arena) =>
        _settings.Resolve(_mode, arena);

    /// <summary>Ends the session and undoes everything it did to the server.</summary>
    /// <param name="keepBots">The bots stay for the next session, which gets the returned pool.</param>
    public BotPool? Stop(string reason, bool keepBots = false)
    {
        if (_machine.State == SessionState.Idle) return null;
        _machine.Stop(Server.CurrentTime);
        _driver.ReleaseAll();
        _marks.Clear();
        _hud.Hide();
        if (Game.Pawn(Slot) is { } pawn) Game.Freeze(pawn, false);
        if (!keepBots) _pool.Clear();
        if (Utilities.GetPlayerFromSlot(Slot) is { IsValid: true, PlayerPawn.IsValid: true } player) Game.CleanUp(player);
        _log.LogInformation("Session stopped: slot {Slot}, {Reason}, {Count} reps", Slot, reason, _results.Count);
        return keepBots ? _pool : null;
    }

    /// <summary>
    /// Ends the session when the map ends. Engine calls crash the server at that point, even reading the time.
    /// Call the returned action once the next map has started.
    /// </summary>
    public Action Abandon()
    {
        _machine.Stop(0);
        _driver.Forget();
        _marks.Forget();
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
        if (!_machine.Tick(now))
        {
            _log.LogWarning("Placing failed. {Rules}", Game.Describe());
            return "The bots or the player could not be placed within 10 seconds.";
        }
        if (_rep is not null) _rep.Now = now;

        switch (_machine.State)
        {
            case SessionState.Loading:
                if (before == SessionState.Result) _settle = 0;
                TickLoading(player, now);
                break;
            case SessionState.Ready:
                TickReady(player, now);
                break;
            case SessionState.Live:
                TickLive(now);
                if (_machine.State == SessionState.Live) ParkOthers();
                break;
            case SessionState.Result:
                HoldBots();
                ParkOthers();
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
            ParkOthers();
            if (++_settle <= SettleTicks) return;
            if (PutBackAtStart()) { _settle = 1; return; }
            if (Game.Pawn(Slot) is { } armed) Game.GiveKnife(player, armed);
            if (Game.Pawn(Slot) is { } pawn) Game.Freeze(pawn, true);
            _lastArena = _rep!.Arena.Id;
            LastGap = _endedAt < 0 ? 0 : now - _endedAt;
            _key.Wait(now, Game.MoveKeys(player));
            _machine.Loaded(now);
            return;
        }

        PlanRep();
        var enemy = player.Team == CsTeam.Terrorist ? CsTeam.CounterTerrorist : CsTeam.Terrorist;
        var count = _rep!.Plan.Bots.Count;
        if (_pool.Take(Math.Max(count, _mostBots), enemy, now) is not { } pool) return;
        var bots = pool.Take(count).ToList();

        var ready = true;
        foreach (var c in bots.Append(player))
        {
            // BotController refuses a bot that has just respawned, for a moment. Then this tries again in the next tick.
            if (Game.Pawn(c.Slot) is not null && (c.Slot == Slot || _driver.Attach(c.Slot, 0, 0, Stance.Stand))) continue;
            ready = false;
            if (Game.Pawn(c.Slot) is not null) continue;
            if (now - _respawnedAt.GetValueOrDefault(c.Slot, double.NegativeInfinity) < RespawnRetry) continue;
            _respawnedAt[c.Slot] = now;
            c.Respawn();
        }
        if (!ready) return;

        Place(player, bots, now);
        ParkOthers();
        _putBack = 0;
        _settle = 1;
    }

    /// <summary>
    /// The game sometimes pushes a waiting player away from the start and up, for example in Re-peek on Long in Dust 2. By what is not known.
    /// Only a few times per rep, so that a start on a slope cannot keep the rep from starting.
    /// </summary>
    private bool PutBackAtStart()
    {
        if (_putBack >= 3 || Game.Pawn(Slot) is not { } pawn) return false;
        var spawn = _rep!.Plan.PlayerSpawn;
        var (at, start) = (Game.Position(pawn), Game.OnFloor(pawn, spawn.Position));
        if ((at - start) is var off && off.FlatLength < 6 && MathF.Abs(off.Z) < 20) return false;
        _log.LogInformation("Arena {Arena}: the player was moved from the start {Start} to {At}, and goes back. State {State}", _rep.Arena.Id, start, at, _machine.State);
        Game.Teleport(pawn, start, spawn.Pitch, spawn.Yaw);
        _putBack++;
        return true;
    }

    /// <summary>The player can look around and read the last result. The first step starts the rep.</summary>
    private void TickReady(CCSPlayerController player, double now)
    {
        HoldBots();
        ParkOthers();
        // Somebody can still die here, for example with the kill command.
        if (Game.Pawn(Slot) is null) { Reload(); return; }
        if (PutBackAtStart()) return;
        // The pause is a good moment to change something, so it counts for this rep already.
        if (Resolve(_rep!.Arena) != _rep.Settings || Counts(_rep.Again) != _rep.Counts)
        {
            _planAgain = true;
            Reload();
        }
        else if (_key.Pressed(now, Game.MoveKeys(player))) Begin(now);
        else if (_tick % 16 == 0)
        {
            var text = ShowPanel() ? "" : _resultText;
            if (!Debug) _hud.Flash(Slot, $"{text}Move to start");
        }
    }

    /// <summary>False when the player has no panel.</summary>
    private bool ShowPanel()
    {
        // After a rep, its own number stays until the next one starts.
        List<HudStat> stats = [new($"Rep {_results.Count + (_result is null ? 1 : 0)}"), new($"{_results.Count(r => r.Outcome == RepOutcome.Success)} won")];
        if (_settings.RatingOf(_mode.Id) is { } rating) stats.Add(new(FormattableString.Invariant($"Rating {rating:F0}")));
        if (_ratingChange is { } change) stats.Add(new(FormattableString.Invariant($"{change.By:+0;-0;0}"), change.By == 0 ? null : change.By > 0));
        return _hud.Show(Slot, new(_rep!.Arena.Name, stats, _result));
    }

    /// <summary>Starts a rep that is ready. The arena check uses it, because nobody presses a key there.</summary>
    public void Begin(double now)
    {
        _machine.Begin(now);
        GoLive(now);
    }

    // In a replay the player knows where the bots are.
    private bool Counts(bool again) => _settings.Counts && !again;

    /// <summary>Makes the plan once per rep. Loading can take several ticks.</summary>
    private void PlanRep()
    {
        if (!_planAgain && _rep is { Outcome: null, LiveSince: 0 }) return;
        var again = _replaySeed || (_planAgain && _rep!.Again);
        var arena = _replaySeed || _planAgain ? _rep!.Arena : _rotation.Advance(Resolve(_rep?.Arena).RepeatCount, Resolve(null).ShuffleArenas);
        var avoid = _replaySeed || _planAgain || _lastArena != arena.Id ? [] : _lastSpots;
        var plan = _replaySeed ? _rep!.Plan : null;
        if (!_replaySeed && !_planAgain) _seed = _random.NextSeed();
        _replaySeed = _planAgain = false;

        var random = new SeededRandom(_seed);
        var settings = Resolve(arena);
        // The plan is made even for a replay, so that the random sequence stays the same.
        var fresh = _mode.PlanRep(new(arena, settings, random, avoid));
        plan ??= fresh;
        if (plan.Bots.Count == 0) throw new InvalidOperationException($"Mode '{_mode.Id}' planned a rep without bots.");
        _rep = new Rep(arena, settings, _seed, random, plan, _hud, Slot, Counts(again), again);
        _lastSpots = plan.Bots.Select(b => b.Spot.Id).ToArray();
    }

    private void Place(CCSPlayerController player, IReadOnlyList<CCSPlayerController> bots, double now)
    {
        var rep = _rep!;
        rep.Active.Clear();
        Game.CleanUp(player);
        for (var i = 0; i < rep.Plan.Bots.Count; i++)
        {
            var (plan, slot) = (rep.Plan.Bots[i], bots[i].Slot);
            var pawn = Game.Pawn(slot)!;
            var brain = new BotBrain(plan, Shift(pawn, plan.Spot, rep.Random), rep.Settings, rep.Random, now,
                waits: plan.Spot.IsPartner(), onCall: !plan.Spot.IsPartner(), canStep: (from, to) => Game.CanStandAt(pawn, from, to),
                sees: (from, to) => Game.Sees(pawn, from, to));
            Game.Equip(bots[i], pawn, rep.Settings.BotWeapon, rep.Settings.BotArmour);
            Game.Freeze(pawn, false);
            Game.Teleport(pawn, brain.Home, 0, plan.Spot.Yaw);
            if (!_driver.Attach(slot, 0, plan.Spot.Yaw, plan.Spot.Stance))
                throw new InvalidOperationException("BotController did not accept the bot.");
            var bot = new Bot(slot, pawn.Handle, brain, plan.Spot, rep);
            brain.Warning += text => _log.LogWarning("Arena {Arena}, spot {Spot}: bot {Text}", rep.Arena.Id, plan.Spot.Id, text);
            brain.Spotted += n =>
            {
                rep.Recorder.Sighting();
                _mode.OnBotSpotted(rep, bot, n);
            };
            rep.Active.Add(bot);
        }

        var human = Game.Pawn(Slot)!;
        Game.Equip(player, human, rep.Settings.PlayerWeapon, rep.Settings.PlayerArmour);
        Game.Freeze(human, false);
        var spawn = rep.Plan.PlayerSpawn;
        Game.Teleport(human, Game.OnFloor(human, spawn.Position), spawn.Pitch, spawn.Yaw);
        if (rep.Settings.ShowRoute) _marks.Show(human, (rep.Arena, spawn, rep.Settings), () => _mode.Marks(rep.Arena, spawn, rep.Settings));
        else _marks.Clear();
    }

    /// <summary>
    /// Keeps bots that are not playing under the map, where the player cannot meet them. CS2 respawns
    /// dead bots during the rep, so this runs every tick.
    /// </summary>
    private void ParkOthers()
    {
        var level = _rep!.Plan.PlayerSpawn.Position.Z - 1500;
        foreach (var controller in Game.Bots())
        {
            var slot = controller.Slot;
            if (slot == Slot || Find(slot) is { IsAlive: true } || Game.Pawn(slot) is not { } pawn) continue;
            // The spawn code can undo the freeze. A bot that keeps falling leaves the world and floods the server with errors.
            Game.Freeze(pawn, true);
            // In columns of 16, because very far down the world ends.
            var place = _rep.Plan.PlayerSpawn.Position;
            place = place with { X = place.X + 100 * (slot / 16), Z = level - 75 * (slot % 16) };
            if ((Game.Position(pawn) - place) is var off && off.FlatLength < 50 && MathF.Abs(off.Z) < 50) continue;
            _driver.Attach(slot, 0, 0, Stance.Stand);
            Game.Teleport(pawn, place, 0, 0);
        }
    }

    /// <summary>A random place near the spot, or the spot itself when that place is blocked.</summary>
    private static Vec3 Shift(CCSPlayerPawn pawn, BotSpot spot, IRandom random)
    {
        var (sin, cos) = Math.SinCos(random.Range(0, 2 * Math.PI));
        var distance = random.Range(0, spot.JitterRadius);
        var place = Game.OnFloor(pawn, spot.Position);
        var moved = place with { X = place.X + (float)(cos * distance), Y = place.Y + (float)(sin * distance) };
        return Game.CanStandAt(pawn, place, moved) ? moved : place;
    }

    private void GoLive(double now)
    {
        var rep = _rep!;
        if (Game.Pawn(Slot) is { } pawn)
        {
            Game.Freeze(pawn, false);
            // Some shots may be gone from the pause.
            Game.Reload(pawn);
        }
        foreach (var bot in rep.Active) bot.Brain.Start(now);
        (_resultText, _result) = ("", null);
        ShowPanel();
        if (!Debug) _hud.Flash(Slot, " ");
        rep.LiveSince = rep.Now = now;
        rep.Recorder = new(now, rep.Active.Count);
        _log.LogInformation("Rep {Number}: arena {Arena}, spots {Spots}, seed {Seed}, gap {Gap:F2} s",
            _results.Count + 1, rep.Arena.Id, string.Join(' ', _lastSpots), rep.Seed, LastGap);
        rep.Director = new(rep.Arena, rep.Spawn, rep.Settings, rep.Random, rep.Active.Where(b => b.Brain.Swings));
        rep.Director.Start();
        _mode.OnRepStarted(rep);
    }

    private void TickLive(double now)
    {
        var rep = _rep!;
        var human = Game.Pawn(Slot);
        var visible = false;
        if (human is not null)
        {
            rep.PlayerPosition = Game.Position(human);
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
                // A partner does not wait for others. It comes because one of them died.
                var mayswing = bot.Spot.IsPartner() || rep.Active.Count(b => b.IsAlive && b.Brain.IsOut) < rep.Settings.MaxActiveSwingers;
                var output = bot.Brain.Tick(new(now, Server.TickInterval, Game.Sees(pawn, eyes, head), Game.Sees(pawn, eyes, chest),
                    eyes, head, chest, Game.Position(pawn), Game.ToVec3(pawn.AbsVelocity), mayswing,
                    !rep.Active.Any(b => b != bot && b.IsAlive && b.Brain.IsJiggling)));
                bot.Last = output;
                if (bot.Brain.SeesPlayer && bot.Saw?.At != bot.Brain.SeesSince) bot.Saw = (bot.Brain.SeesSince, Game.OffAim(human, Game.Head(pawn)));
                if (output.ResetToSpot) Game.Teleport(pawn, bot.Brain.Home, output.Pitch, output.Yaw);
                if (!_driver.Apply(bot.Slot, output)) throw new InvalidOperationException("Lost control of a bot.");
                visible |= bot.Brain.SeesPlayer;
            }
        }
        rep.Recorder.Tick(Server.TickInterval, visible);
        if (human is not null)
            foreach (var zone in rep.Route.Update(rep.PlayerPosition))
            {
                rep.Director!.Enter(zone);
                _mode.OnZoneEntered(rep, zone);
            }
        rep.Director!.Tick(rep.Elapsed.TotalMilliseconds);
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
        if (_rep is { Outcome: null, WantsRestart: true })
        {
            _log.LogInformation("The mode restarts the rep");
            Restart();
            return;
        }
        if (_rep is not { Outcome: { } outcome } rep || !_machine.EndRep(now)) return;
        _endedAt = now;
        var result = rep.Recorder.Finish(now, rep.Arena.Id, outcome, rep.KilledBy);
        _results.Add(result);
        var hidden = rep.Active.Where(b => b.Brain.Swings).ToList();
        var found = hidden.Where(b => b.Brain.WasFound).Select(b => b.SpotId).ToList();
        Hidden = (Hidden.Found + found.Count, Hidden.All + hidden.Count);
        if (found.Count > 0) _log.LogInformation("Arena {Arena}: seen before the swing: {Spots}", rep.Arena.Id, string.Join(' ', found));
        var rating = rep.Counts ? _settings.Record(_mode.Id, outcome == RepOutcome.Success) : null;
        var ratingText = rating is null ? "" : FormattableString.Invariant($"{_mode.DisplayName} {rating.Now.Value:F0} ({rating.By:+0;-0;0})");
        _log.LogInformation("Rep {Number} ended: {Outcome} after {Seconds:F1} s, {Kills}/{Bots} killed, {Peeks} peeks, {Exposed:F1} s exposed, first bullets {Hits}/{Shots}, bot hits {BotHits}/{BotShots}, in slides {SlideHits}/{SlideShots}. {Rating}",
            _results.Count, outcome, result.Duration.TotalSeconds, result.Kills, result.Bots, result.Peeks, result.Exposed.TotalSeconds, result.FirstBulletHits, result.FirstBullets, rep.BotHits, rep.BotShots, rep.SlideHits, rep.SlideShots, ratingText);
        _resultText = $"{(outcome == RepOutcome.Success ? "Success" : rep.Death?.ToString() ?? "You died")}\n" +
                FormattableString.Invariant($"{result.Kills} of {result.Bots} killed, {result.Peeks} peeks, {result.Exposed.TotalSeconds:F1} s exposed\nRep {_results.Count}, {_results.Count(r => r.Outcome == RepOutcome.Success)} won") + (rating is null ? "\n" : $"\n{ratingText}\n");
        if (rep.Death is not null) _log.LogInformation("{Death}", rep.Death.ToString().Replace('\n', ' '));
        _ratingChange = rating;
        var won = outcome == RepOutcome.Success;
        _result = new(won, $"{(won ? "You won" : "You died")}, {result.Kills} of {result.Bots} killed",
            rep.Death?.Short ?? FormattableString.Invariant($"{result.Peeks} peeks, {result.Exposed.TotalSeconds:F1} s exposed"));
        if (!ShowPanel() && !Debug) _hud.Flash(Slot, _resultText);
        RepEnded?.Invoke(result, rating, rep.Again);
        _mode.OnRepEnded(rep, result);
    }

    // ---- game events ----

    public void OnFire(int slot)
    {
        if (State != SessionState.Live) return;
        if (slot == Slot)
        {
            _rep!.Recorder.PlayerFired(Server.CurrentTime);
            if (Game.Pawn(slot) is not { } pawn) return;
            if (_rep.Settings.Ammo == Ammo.Endless) Game.Reload(pawn);
            else if (_rep.Settings.Ammo == Ammo.Reload) Game.FillReserve(pawn);
        }
        else if (Find(slot) is { } bot)
        {
            _rep!.BotShots++;
            if (Game.Pawn(slot) is { } shooter) ShotSpeeds.Add(Game.ToVec3(shooter.AbsVelocity).FlatLength);
            if (bot.Brain.IsSliding) _rep.SlideShots++;
        }
    }

    public void OnHurt(int victim, int attacker)
    {
        if (State != SessionState.Live) return;
        if (attacker == Slot && Find(victim) is not null) _rep!.Recorder.PlayerHit(Server.CurrentTime);
        else if (victim == Slot && Find(attacker) is { } bot)
        {
            _rep!.BotHits++;
            if (bot.Brain.IsSliding) _rep.SlideHits++;
        }
    }

    public void OnDeath(int victim, int attacker, string weapon, bool headshot)
    {
        if (State != SessionState.Live) return;
        var rep = _rep!;
        rep.Now = Server.CurrentTime;
        if (victim == Slot)
        {
            var killer = Find(attacker);
            rep.KilledBy = killer?.SpotId;
            if (killer?.Saw is { } saw)
                rep.Death = new(killer.SpotId, killer.Spot.IsPartner() ? KillerMove.Traded : killer.Brain.Swings ? KillerMove.Swung : KillerMove.Held,
                    rep.Now - saw.At, saw.Off, rep.Recorder.FirstShotSince(saw.At) - saw.At);
            _mode.OnPlayerDied(rep, killer);
        }
        else if (Find(victim) is { IsAlive: true } bot)
        {
            if (attacker == Slot) rep.Recorder.Kill(headshot, bot.Brain.InViewFor(rep.Now));
            else _log.LogWarning("Arena {Arena}, spot {Spot}: the bot died without the player. Attacker: slot {Attacker}, {Weapon}", rep.Arena.Id, bot.SpotId, attacker, weapon);
            bot.Brain.Die();
            _driver.Release(bot.Slot);
            rep.Director!.Killed(bot.SpotId);
            _mode.OnBotKilled(rep, bot, new(weapon, headshot));
        }
        FinishIfEnded(rep.Now);
    }

    /// <summary>True when this damage must not happen.</summary>
    public bool Blocks(int victim, bool head) =>
        State != SessionState.Live
        || (victim != Slot && (Find(victim) is not { IsAlive: true } || (_rep!.Settings.HeadshotOnly && !head)));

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
