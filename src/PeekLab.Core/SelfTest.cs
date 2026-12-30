using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using Microsoft.Extensions.Logging;
using PeekLab.Api;
using PeekLab.Domain;

namespace PeekLab.Core;

/// <summary>
/// Plays a real session without a person. A second bot takes the player's place: it swings out of the player spawn,
/// holds a position or walks a route, shoots back, and wins or loses. Then it checks that every way to end a session cleans up.
/// </summary>
public sealed partial class PeekLabPlugin
{
    private const double RepLimit = 60;

    private int _testReps, _standIn = -1, _liveRep = -1, _testFailures, _restartSeed;
    private int _slowArenas;  // Skipped, so they have no result
    private List<string> _repSpots = [];
    // Bullets in the magazine when the test took all the others away.
    private int? _clip;
    private int _target = -1, _walkTo, _walkStep = 1, _blockedWays;
    private int _looseTicks, _linesBefore, _linesSeen;
    private double _walkedAt;
    private Vec3 _walkedFrom;
    private string _testMode = "repeek";
    private readonly Dictionary<(string Arena, string Spot), bool> _coverage = [];
    private bool _restarted, _skipped, _checkingArenas, _blocked, _armed;
    private BotBrain? _standInBrain;
    private BotOutput _standInLast;
    private double _repStart, _pauseSince;
    private bool _waited, _letGo, _standsStill;
    private readonly Dictionary<int, Vec3> _pausedAt = [];
    private readonly List<double> _gaps = [];
    private Listeners.OnMapStart? _afterMapChange;
    // What each bot should do, since when, and from where.
    private readonly Dictionary<int, (bool Crouches, double Since, bool Slides, Vec3 From, float Top, SwingStyle? Style)> _stances = [];
    private readonly Dictionary<SwingStyle, int> _styles = [];
    // How hard the bots press: seconds between two fights, and fights with two or more in view.
    private readonly List<double> _quiet = [];
    private double _calmSince;
    private int _alone, _together, _lastSeen;
    private int _slides, _crouches, _wrongStances, _standInReaction = 80;

    [ConsoleCommand("peeklab_selftest", "Play reps with a bot as the player, then quit: peeklab_selftest <reps> [mode] [reaction of the player in ms]")]
    [CommandHelper(minArgs: 1, usage: "<reps> [mode] [reaction]", whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void SelfTestCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        if (!int.TryParse(cmd.GetArg(1), out _testReps) || _testReps < 1) return;
        if (cmd.ArgCount > 2) _testMode = cmd.GetArg(2);
        // A slow player lets the bots finish what they do.
        if (cmd.ArgCount > 3 && int.TryParse(cmd.GetArg(3), out var ms)) _standInReaction = ms;
        AddTimer(8, () => AddStandIn(slot =>
        {
            _standIn = slot;
            _linesBefore = Lines();
            TellIfAny(slot, Start(slot, _testMode, []));
            Check(_session is not null, "the session started");
            Check(!Game.IsWarmup(), "there is no warmup");
        }));
    }

    /// <summary>
    /// Checks arenas instead of sessions: every spot is used at once, the stand-in cannot die, and each spot must come into view.
    /// </summary>
    [ConsoleCommand("peeklab_checkarenas", "Check that every bot spot works, then quit: peeklab_checkarenas <mode> [arena,arena]")]
    [CommandHelper(minArgs: 1, usage: "<mode> [arena,arena]", whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void CheckArenasCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        _testMode = cmd.GetArg(1);
        // A set that is not built in, for example one that somebody still has to play. By a variable, because the game splits paths at the colon.
        if (Environment.GetEnvironmentVariable("PEEKLAB_CHECK_FILE") is { Length: > 0 } file)
        {
            var (set, issues) = ArenaLoader.Parse(file, File.ReadAllText(file));
            foreach (var issue in issues) Logger.LogWarning("SELFTEST {Issue}", issue);
            Check(set is not null, $"{file} can be read");
            if (set is null) { Server.ExecuteCommand("quit"); return; }
            _content = new([set], []);
        }
        var only = cmd.GetArg(2).Split(',', StringSplitOptions.RemoveEmptyEntries);
        _content = _content with
        {
            Sets = _content.Sets.Select(s => s with { Arenas = s.Arenas.Where(a => only.Length == 0 || only.Contains(a.Id)).Select(Partners.Everybody).ToList() })
                .Where(s => s.Arenas.Count > 0).ToList(),
        };
        _checkingArenas = _restarted = _skipped = true;
        _slowArenas = 0;
        AddTimer(8, () => AddStandIn(slot =>
        {
            foreach (var (name, value) in new[] { ("botCount", "0"), ("maxActiveSwingers", "3"), ("shuffleArenas", "false") })
                SettingsOf(slot).Put(name, value);
            _standIn = slot;
            TellIfAny(slot, Start(slot, _testMode, []));
            _testReps = _session?.Set.Arenas.Count ?? 0;
            Check(_session is not null, "the session started");
            Check(!Game.IsWarmup(), "there is no warmup");
        }));
    }

    /// <summary>For testing the control panel without a person: a bot joins, and every session from the panel is played by it.</summary>
    [ConsoleCommand("peeklab_standin", "Let a bot play the sessions that the control panel starts")]
    [CommandHelper(whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void StandInCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        (_testReps, _restarted, _skipped) = (int.MaxValue, true, true);
        AddTimer(8, () => AddStandIn(slot => _standIn = slot));
    }

    private void FinishArenaCheck()
    {
        _standIn = -1;
        foreach (var arena in _coverage.GroupBy(c => c.Key.Arena))
        {
            var unseen = arena.Where(c => !c.Value).Select(c => c.Key.Spot).ToList();
            Check(unseen.Count == 0, $"{_testMode}/{arena.Key}: all {arena.Count()} bots came into view{(unseen.Count > 0 ? $", except {List(unseen)}" : "")}");
        }
        Logger.LogInformation("SELFTEST done: {Arenas} arenas, {Failures} failed checks", _testReps, _testFailures);
        Server.ExecuteCommand("quit");
    }

    private void AddStandIn(Action<int> then)
    {
        Server.ExecuteCommand("bot_join_after_player 0");
        Server.ExecuteCommand("bot_join_team t");
        Server.ExecuteCommand("bot_quota 1");
        AddTimer(2, () =>
        {
            if (Game.Bots().FirstOrDefault() is { } bot) then(bot.Slot);
            else { Check(false, "the stand-in joined"); Server.ExecuteCommand("quit"); }
        });
    }

    private void TickSelfTest()
    {
        if (_standIn < 0 || _session is not { } session) return;
        if (_standsStill) { if (session.State == SessionState.Ready) _driver!.Attach(_standIn, 0, session.PlayerSpawn.Yaw, Stance.Stand); return; }
        if (session.State == SessionState.Ready) TickPause(session);
        else _pauseSince = 0;
        if (session.State != SessionState.Live)
        {
            if (_standInBrain is not null) _driver!.Apply(_standIn, _standInLast with { Forward = 0, Left = 0, Fire = false });
            return;
        }
        if (session.Results.Count + _slowArenas >= _testReps) { if (_checkingArenas) FinishArenaCheck(); else FinishSelfTest(); return; }

        var now = (double)Server.CurrentTime;
        var enemies = session.Enemies.ToList();
        if (Game.Pawn(_standIn) is not { } me) return;
        if (enemies.Count == 0)
        {
            if (now - _repStart > RepLimit) { Check(false, "a rep without living bots ends"); FinishArenaCheck(); return; }
            _driver!.Apply(_standIn, _standInLast);
            return;
        }
        // Stay with the same enemy while it is in view.
        var seen = enemies.Where(e => Game.Pawn(e.Slot) is { } p && Game.Sees(me, Game.Eyes(me), Game.Head(p))).Select(e => e.Slot).ToList();
        if (_liveRep == session.Results.Count)
        {
            if (seen.Count > 0 && _lastSeen == 0) { _quiet.Add(now - _calmSince); _alone++; }
            if (seen.Count > 1 && _lastSeen < 2) _together++;
            if (seen.Count > 0) _calmSince = now;
            _lastSeen = seen.Count;
        }
        else (_calmSince, _lastSeen) = (now, 0);
        if (!seen.Contains(_target)) _target = seen.Count > 0 ? seen[0] : enemies.Any(e => e.Slot == _target) ? _target : enemies[0].Slot;
        if (Game.Pawn(_target) is not { } target) return;

        if (_liveRep != session.Results.Count)
        {
            _liveRep = session.Results.Count;
            _repStart = now;
            _stances.Clear();
            (_blocked, _blockedWays, _armed, _clip) = (false, 0, false, null);
            if (session.LastGap > 0) _gaps.Add(session.LastGap);
            _repSpots = enemies.Select(e => e.SpotId).ToList();
            foreach (var (slot, spot, _) in enemies)
            {
                var pawn = Game.Pawn(slot)!;
                _coverage.TryAdd((session.Arena!.Id, spot), false);
                if (Game.Sees(pawn, Game.Eyes(pawn), Game.Head(me))) Check(false, $"the player starts hidden from {session.Arena.Id}/{spot}");
                else if (Game.SeesBody(me, pawn)) Check(false, $"no part of {session.Arena.Id}/{spot} is in view at the start");
                if (pawn.GunGameImmunity || me.GunGameImmunity) Check(false, "no spawn protection when a rep goes live");
            }
            if (_checkingArenas && _testMode == "repeek") { CheckPeeks(session, me, enemies.Select(e => (e.Slot, e.SpotId))); return; }
            PrepareStandIn(session, me, target, now);
        }
        // Dead bots respawn on the map and must be taken away at once.
        var playing = enemies.Select(e => e.Slot).Append(_standIn).ToHashSet();
        var loose = Game.Bots().Any(b => !playing.Contains(b.Slot) && Game.Pawn(b.Slot) is { } p && Game.Position(p).Z - session.PlayerSpawn.Position.Z is > -1000 or < -4000);
        _looseTicks = loose ? _looseTicks + 1 : 0;
        if (_looseTicks == 3) Check(false, "bots that are not playing stay out of sight, and do not fall out of the world");
        if (!_armed && now - _repStart > 0.2)
        {
            _armed = true;
            // On top of a small object the area once was a bright dot at the feet of the player.
            if (_checkingArenas && session.AreaReach is { } reach) Check(reach > 0.4f, $"{session.Arena!.Id}: the edge of the area is drawn at {reach:P0} of its size");
            var settings = session.Resolve(session.Arena);
            if (!Game.Holds(me, settings.PlayerWeapon) || !enemies.All(e => Game.Pawn(e.Slot) is { } p && Game.Holds(p, settings.BotWeapon))) Check(false, $"rep {_liveRep + 1}: everyone holds a gun");
            if (Game.ArmourOf(me) != settings.PlayerArmour) Check(false, $"rep {_liveRep + 1}: the player has the armour of the settings");
            // Some bots may have been hit already, which costs armour but never the helmet.
            if (enemies.Any(e => Game.Pawn(e.Slot) is { } p && p.Health == p.MaxHealth && Game.ArmourOf(p) != settings.BotArmour)) Check(false, $"rep {_liveRep + 1}: the bots have the armour of the settings");
            Game.HalveMagazine(me);
            _clip = Game.Ammo(me)?.Clip;
        }
        if (Game.Ammo(me) is var (clip, full) && clip != _clip && _clip is not null)
        {
            _clip = null;
            var endless = session.Resolve(session.Arena!).Ammo == Ammo.Endless;
            Check(full == endless, $"rep {_liveRep + 1}: endless ammo is {(endless ? "on" : "off")}");
        }
        _linesSeen = Math.Max(_linesSeen, Lines());
        CheckStances(session, now);
        foreach (var (slot, spot, sightings) in enemies) Watch(slot, spot, sightings, me);
        // A bot that is gone was shot, maybe before it saw anyone.
        foreach (var spot in _repSpots.Where(s => enemies.All(e => e.SpotId != s || e.Sightings > 0))) _coverage[(session.Arena!.Id, spot)] = true;
        if (_checkingArenas)
        {
            // Who wins is not the question here, and a fight against many at once can take forever. The self-test has real fights.
            foreach (var (slot, _, sightings) in enemies)
                if (sightings > 0 && Game.Pawn(slot) is { } p && Game.Sees(me, Game.Eyes(me), Game.Head(p))) p.CommitSuicide(false, true);
        }
        if (_liveRep == 1 && !_restarted && now - _repStart > 0.3)
        {
            (_restarted, _restartSeed, _liveRep) = (true, session.RepSeed, -1);
            session.Restart();
            return;
        }
        if (_blocked)
        {
            (_blocked, _blockedWays) = (false, _blockedWays + 1);
            Game.Teleport(me, session.PlayerSpawn.Position, 0, session.PlayerSpawn.Yaw);
            PrepareStandIn(session, me, target, now);
        }
        if (_restartSeed > 0)
        {
            Check(session.RepSeed == _restartSeed, "!restart plays the same rep again");
            _restartSeed = 0;
        }
        if (_liveRep == 2 && !_skipped && now - _repStart > 0.3)
        {
            (_skipped, _liveRep) = (true, -1);
            session.Skip(1);
            return;
        }
        // At the end of a route, whoever is left had a few seconds to come out.
        if (_walkStep < 0 && _checkingArenas && now - _walkedAt > 4 || now - _repStart > (_checkingArenas ? 35 : RepLimit))
        {
            // An arena with every bot at once can take long. What counts there is that all of them came into view.
            foreach (var (slot, spot, sightings) in enemies)
                if (Game.Pawn(slot) is { } p)
                    Logger.LogInformation("SELFTEST {Spot}, slot {Slot}: at {Place}, health {Health}, saw the player {Count} times, player sees head {Head}, chest {Chest}, a shot stops at {Stop}",
                        spot, slot, Game.Position(p), p.Health, sightings, Game.Sees(me, Game.Eyes(me), Game.Head(p)), Game.Sees(me, Game.Eyes(me), Game.Chest(p)), Game.ShotStops(me, Game.Head(p)));
            var all = _checkingArenas && _repSpots.All(s => _coverage[(session.Arena!.Id, s)]);
            Check(all, $"rep {_liveRep + 1} {session.Arena!.Id} ended in time{(all ? ", or every bot was in view" : "")}. The stand-in is at {Game.Position(me)}, walking to zone {_walkTo}, {(_standInBrain!.SeesPlayer ? "sees" : "does not see")} "
                + $"slot {_target} at {Game.Position(target)}. {session.DebugText(now)}");
            if (_checkingArenas) _slowArenas++;
            _liveRep = -1;
            session.Skip(1);
            return;
        }

        var (from, head, chest) = (Game.Eyes(me), Game.Head(target), Game.Chest(target));
        _standInLast = _standInBrain!.Tick(new(now, Server.TickInterval, Game.Sees(me, from, head), Game.Sees(me, from, chest),
            from, head, chest, Game.Position(me), Game.ToVec3(me.AbsVelocity), true));
        if (_standInLast.ResetToSpot) Game.Teleport(me, _standInBrain.Home, _standInLast.Pitch, _standInLast.Yaw);
        if (session.Arena!.Route.Count > 0 && !_standInBrain.SeesPlayer) WalkRoute(session.Arena.Route, Game.Position(me), now);
        _driver!.Apply(_standIn, _standInLast);
    }

    /// <summary>
    /// Waits a moment as a person would, and much longer once. Then the bot's own AI may press keys. Keys that BotController
    /// presses do not show up in the button state, so they cannot test this.
    /// </summary>
    private void TickPause(Session session)
    {
        var now = (double)Server.CurrentTime;
        var enemies = session.Enemies.Select(e => (e.Slot, Pawn: Game.Pawn(e.Slot))).Where(e => e.Pawn is not null).ToList();
        if (_pauseSince == 0)
        {
            (_pauseSince, _letGo) = (now, false);
            _driver!.Attach(_standIn, 0, session.PlayerSpawn.Yaw, Stance.Stand);
            foreach (var (slot, pawn) in enemies) _pausedAt[slot] = Game.Position(pawn!);
        }
        if (_checkingArenas && _waited && now - _pauseSince > 0.3) { session.Begin(now); return; }
        var pause = _waited || _testReps == int.MaxValue ? 0.5 : 4;
        // A bot at the edge of a step first slides down from it.
        if (!_waited && now - _pauseSince < 1) foreach (var (slot, pawn) in enemies) _pausedAt[slot] = Game.Position(pawn!);
        if (now - _pauseSince < pause) return;
        if (!_letGo)
        {
            if (!_waited) Check(_hud.IsShown == GameHud.HasPanel, $"the panel is {(GameHud.HasPanel ? "shown" : "off")}");
            if (!_waited) Check(enemies.All(e => (Game.Position(e.Pawn!) - _pausedAt[e.Slot]).FlatLength < 5), $"the rep waits for the player, and no bot moves. Moved in {session.Arena!.Id}: {List(enemies.Where(e => (Game.Position(e.Pawn!) - _pausedAt[e.Slot]).FlatLength >= 5).Select(e => $"{session.Enemies.First(x => x.Slot == e.Slot).SpotId} from {_pausedAt[e.Slot]} to {Game.Position(e.Pawn!)}"))}");
            (_waited, _letGo) = (true, true);
            _driver!.Release(_standIn);
        }
        if (now - _pauseSince < pause + 15) return;
        Check(false, "a move key starts the rep");
        FinishArenaCheck();
    }

    /// <summary>Walks from zone to zone. Turns around at the end, in case a bot was missed.</summary>
    private void WalkRoute(IReadOnlyList<RouteZone> route, Vec3 at, double now)
    {
        if ((route[_walkTo].Position - at).FlatLength < 24)
        {
            if (_walkTo + _walkStep < 0 || _walkTo + _walkStep >= route.Count) _walkStep = -_walkStep;
            _walkTo = Math.Clamp(_walkTo + _walkStep, 0, route.Count - 1);
        }
        // There may be no way back up. The arena check waits at the end.
        if (_checkingArenas && _walkStep < 0) { _standInLast = _standInLast with { Forward = 0, Left = 0, Fire = false }; return; }
        if ((at - _walkedFrom).FlatLength > 20) (_walkedFrom, _walkedAt) = (at, now);
        else if (now - _walkedAt > 8)
        {
            Check(false, $"{_session!.Arena!.Id}: the route can be walked. Stuck near {at} on the way to zone {_walkTo}");
            _walkedAt = now + RepLimit;
        }
        var (_, yaw) = AimMath.AnglesTo(at, route[_walkTo].Position);
        _standInLast = _standInLast with { Pitch = 0, Yaw = yaw, Forward = 1, Left = 0, Fire = false };
    }

    private void PrepareStandIn(Session session, CCSPlayerPawn me, CCSPlayerPawn target, double now)
    {
        // The view angle of a bot can be out of date right after a teleport.
        var (home, yaw) = (Game.Position(me), session.PlayerSpawn.Yaw);
        (_walkTo, _walkStep, _walkedFrom, _walkedAt) = (0, 1, home, now);
        if (_session!.Mode.Id != "repeek")
        {
            var place = new BotSpot("stand-in", home, yaw, Stance.Stand, null, 1, 0);
            // Better than the bots, because it is alone.
            var strong = new ModeSettings { ReactionMs = _standInReaction, RepeekReactionMs = _standInReaction, AimErrorDeg = 0.3f, TrackingDelayMs = 0, ShotIntervalMs = 300, BurstChance = 0, DodgeChance = 0 };
            _standInBrain = new(new(place, false), home, strong, new SeededRandom(_liveRep + 1), now);
            _driver!.Attach(_standIn, 0, yaw, Stance.Stand);
            return;
        }
        // The shortest way into view. Something invisible can still block it, and then it tries the next one.
        var ways = PeekWays(me, target, yaw);
        var (way, steps) = ways[_blockedWays % ways.Count];
        // It stops where it sees the target. With a longer way it can run through a narrow gap again and again.
        var far = steps < 99 ? steps * 10 + 10 : 190;
        // It strafes to its left, so it looks to the right of its way.
        var spot = new BotSpot("stand-in", home, yaw + way - 90, Stance.Stand,
            new([Side.Left], [SwingStyle.Wide, SwingStyle.Quick], 200, 700, far), 1, 0);
        var settings = new ModeSettings { ReactionMs = 400, RepeekReactionMs = 250, TrackingDelayMs = 0, QuickChance = 0.4f, FarSwingChance = 0, BurstChance = 0, DodgeChance = 0 };
        _standInBrain = new(new(spot, true), home, settings, new SeededRandom(_liveRep + 1), now);
        _standInBrain.Warning += text => Logger.LogWarning("SELFTEST {Arena}: stand-in going {Way} degrees from its view {Text}", _session?.Arena?.Id, way, text);
        _standInBrain.Warning += _ => _blocked = true;
        _driver!.Attach(_standIn, 0, spot.Yaw, Stance.Stand);
    }

    /// <summary>The eyes must be low (46) when a bot crouches, and high again after it.</summary>
    private void CheckStances(Session session, double now)
    {
        var all = session.Stances.ToList();
        foreach (var gone in _stances.Keys.Except(all.Select(s => s.Slot)).ToList()) _stances.Remove(gone);
        foreach (var (slot, crouches, slides, style) in all)
        {
            if (Game.Pawn(slot) is not { } pawn) continue;
            var at = Game.Position(pawn);
            var known = _stances.TryGetValue(slot, out var was);
            if (!known || was.Crouches != crouches) was = was with { Crouches = crouches, Since = now };
            if (known && crouches && was.Since == now) _crouches++;
            if (slides && !was.Slides) was = was with { From = at, Top = 0 };
            if (slides) was.Top = Math.Max(was.Top, Game.ToVec3(pawn.AbsVelocity).FlatLength);
            if (known && was.Slides && !slides)
            {
                _slides++;
                Logger.LogInformation("SELFTEST slide: {Units:F0} units, top speed {Speed:F0}", (at - was.From).FlatLength, was.Top);
            }
            if (style is { } shown && was.Style is null) _styles[shown] = _styles.GetValueOrDefault(shown) + 1;
            _stances[slot] = was with { Slides = slides, Style = style };
            if (now - was.Since > 0.6 && pawn.ViewOffset.Z < 47.5f != crouches && _wrongStances++ % 64 == 0)
                Check(false, $"{session.Arena!.Id}/{session.Enemies.First(e => e.Slot == slot).SpotId}: a bot that should {(crouches ? "crouch" : "stand")} for {now - was.Since:F1} s has its eyes at {pawn.ViewOffset.Z:F1}, it is at {at}, {now - _repStart:F1} s into the rep");
        }
    }

    /// <summary>In Re-peek, every bot must come into view after a short step in some direction. This needs no fight.</summary>
    private void CheckPeeks(Session session, CCSPlayerPawn me, IEnumerable<(int Slot, string Spot)> enemies)
    {
        foreach (var (slot, spot) in enemies)
            if (PeekWays(me, Game.Pawn(slot)!, session.PlayerSpawn.Yaw)[0].Steps < 99) _coverage[(session.Arena!.Id, spot)] = true;
        _slowArenas++;
        _liveRep = -1;
        session.Skip(1);
    }

    /// <summary>24 directions, the one with the fewest steps of 10 units until the enemy comes into view first. 99 when it never does.</summary>
    private static List<(float Turn, int Steps)> PeekWays(CCSPlayerPawn me, CCSPlayerPawn target, float yaw)
    {
        var home = Game.Position(me);
        return Enumerable.Range(0, 24).Select(i => i * 15f).Select(turn => (turn, StepsUntilSeen(turn))).OrderBy(w => w.Item2).ToList();

        int StepsUntilSeen(float turn)
        {
            var rad = (yaw + turn) * MathF.PI / 180;
            var at = home;
            for (var i = 1; i <= 18; i++)
            {
                if (Game.StepTo(me, at, home.X + MathF.Cos(rad) * i * 10, home.Y + MathF.Sin(rad) * i * 10) is not { } next) return 99;
                at = next;
                if (Game.Sees(me, at with { Z = at.Z + me.ViewOffset.Z }, Game.Eyes(target))) return i;
            }
            return 99;
        }
    }

    private void FinishSelfTest()
    {
        var (slot, results) = (_standIn, _session!.Results.ToList());
        _standIn = -1;
        if (_gaps.Count > 0) Check(_gaps.Max() < 1.5, $"next rep under 1.5 s: longest {_gaps.Max():F2} s, average {_gaps.Average():F2} s");
        Check(results.Any(r => r.Outcome == RepOutcome.Success) && results.Any(r => r.Outcome == RepOutcome.Failure), "both sides win sometimes");
        Check(results.All(r => r.Peeks > 0), "a bot saw the player in every rep");
        Logger.LogInformation("SELFTEST stances: {Crouches} crouches, {Slides} slides, wrong in {Wrong} ticks", _crouches, _slides, _wrongStances);
        Logger.LogInformation("SELFTEST styles in view: {Styles}", string.Join(", ", _styles.OrderByDescending(s => s.Value).Select(s => $"{s.Key} {s.Value}")));
        var speeds = _session.ShotSpeeds;
        Check(speeds.All(s => s < 85), $"bots do not shoot on the run: {speeds.Count(s => s >= 85)} of {speeds.Count} shots, the fastest at {speeds.DefaultIfEmpty().Max():F0} units per second");
        Logger.LogInformation("SELFTEST hidden: {Found} of {All} swinging bots were seen before they swung", _session.Hidden.Found, _session.Hidden.All);
        var unseen = _coverage.Where(c => !c.Value).Select(c => $"{c.Key.Arena}/{c.Key.Spot}").Order().ToList();
        Logger.LogInformation("SELFTEST coverage: {Count} spots used in {Arenas} arenas, never in view: {Unseen}",
            _coverage.Count, _coverage.Keys.Select(k => k.Arena).Distinct().Count(), List(unseen));
        Logger.LogInformation("SELFTEST walks: bend in units: {Bends}. Crosshair off the head when a walking bot sees the player, in degrees: {Aim}", Spread(_bends), Spread(_aimOff));
        if (_quiet.Count > 0)
        {
            _quiet.Sort();
            Logger.LogInformation("SELFTEST pressure: {Fights:F1} fights per rep, {Together:F1} times per rep two or more in view, seconds without anyone in view: middle {Middle:F1}, one in ten over {Long:F1}, longest {Longest:F1}",
                (double)_alone / results.Count, (double)_together / results.Count, _quiet[_quiet.Count / 2], _quiet[_quiet.Count * 9 / 10], _quiet[^1]);
        }
        foreach (var line in _session.Mode.Summarize(results)) Logger.LogInformation("SELFTEST stat {Label}: {Value}", line.Label, line.Value);
        Stop("the test is over");
        AddTimer(1, () =>
        {
            Check(Game.Bots().Select(b => b.Slot).SequenceEqual([slot]), "only the stand-in is left after !stop");
            Check(!_hud.IsShown, "the panel is gone after !stop");
            Check(Lines() == _linesBefore && (_linesSeen > _linesBefore) == (_testMode is "clear" or "hold"), $"the marks were shown if the mode has any, and are gone ({_linesBefore}, {_linesSeen}, {Lines()})");
            Check(Game.ReadCvar("bot_quota") == "1", "bot_quota is back to its old value");
            TellIfAny(slot, Start(slot, _testMode, []));
        });
        AddTimer(4, () =>
        {
            Check(_session is not null, "a second session runs");
            Guard(() => throw new InvalidOperationException("SELFTEST error on purpose."));
        });
        AddTimer(5, () =>
        {
            Check(_session is null && Game.Bots().Select(b => b.Slot).SequenceEqual([slot]), "an error ends the session and cleans up");
            TellIfAny(slot, Start(slot, _testMode, []));
        });
        AddTimer(8, () =>
        {
            Check(_session is not null, "a third session runs");
            _afterMapChange = _ => { RemoveListener(_afterMapChange!); AddTimer(8, () => AfterMapChange(results.Count)); };
            RegisterListener(_afterMapChange);
            Server.ExecuteCommand($"changelevel {Server.MapName}");
        });
    }

    private void AfterMapChange(int reps)
    {
        Check(_session is null, "a map change ends the session");
        AddStandIn(slot =>
        {
            TellIfAny(slot, Start(slot, _testMode, []));
            AddTimer(3, () =>
            {
                Check(_session is not null, "a session runs after the map change");
                Server.ExecuteCommand("bot_quota 0");
                Server.ExecuteCommand($"kickid {Utilities.GetPlayerFromSlot(slot)?.UserId}");
            });
            AddTimer(5, () =>
            {
                Check(_session is null, "the session ends when the player leaves");
                // The old quota of 1 comes back with it, so the server may add one ordinary bot.
                Check(Game.Bots().Count() <= 1, "no leftover bots");
                Logger.LogInformation("SELFTEST done: {Reps} reps, {Failures} failed checks", reps, _testFailures);
                Server.ExecuteCommand("quit");
            });
        });
    }

    /// <summary>On an empty server, CS2 forgets that the match had started. It wants to start a new one when both teams have players again.</summary>
    [ConsoleCommand("peeklab_checkrejoin", "Check that a player can leave, come back and practise again, then quit: peeklab_checkrejoin <mode>")]
    [CommandHelper(minArgs: 1, usage: "<mode>", whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void CheckRejoinCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        (_testMode, _standsStill) = (cmd.GetArg(1), true);
        AddTimer(8, () => AddStandIn(slot =>
        {
            _standIn = slot;
            TellIfAny(slot, Start(slot, _testMode, []));
            AddTimer(6, () =>
            {
                CheckPlaces("the first time");
                Server.ExecuteCommand("bot_quota 0");
                Server.ExecuteCommand($"kickid {Utilities.GetPlayerFromSlot(slot)?.UserId}");
            });
            AddTimer(8, () =>
            {
                Server.ExecuteCommand("bot_quota 0");
                foreach (var bot in Game.Bots().ToList()) Server.ExecuteCommand($"kickid {bot.UserId}");
            });
            AddTimer(11, ComeBack);
        }));
    }

    /// <summary>Clear fills the whole team, so the practice after it shows whether the game knows that those bots are gone.</summary>
    [ConsoleCommand("peeklab_checkswitch", "Check that another mode can start during practice, and that practice starts when the game refuses bots, then quit")]
    [CommandHelper(whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void CheckSwitchCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        _standsStill = true;
        AddTimer(8, () => AddStandIn(slot =>
        {
            _standIn = slot;
            void Go(string mode) => TellIfAny(slot, Start(slot, mode, []));
            Go("clear");
            AddTimer(5, () => { CheckPlaces("in Clear"); Go("hold"); });
            AddTimer(6.5f, () => { CheckPlaces("after the switch to Hold"); Go("repeek"); });
            AddTimer(8, () => { CheckPlaces("after the switch to Re-peek"); Stop("the test goes on"); });
            AddTimer(10, () => Go("hold"));
            AddTimer(11.8f, () => { CheckPlaces("in Hold after a full team left"); Stop("the test goes on"); });
            AddTimer(13, () => { BotPool.Refuse = true; Go("clear"); });
            AddTimer(21, () => { CheckPlaces("when bots need a new round"); Stop("the test goes on"); });
            AddTimer(23, () =>
            {
                Check(Game.Bots().Select(b => b.Slot).SequenceEqual([slot]), "all other bots are gone");
                Logger.LogInformation("SELFTEST done: switch, {Failures} failed checks", _testFailures);
                Server.ExecuteCommand("quit");
            });
        }));
    }

    private void ComeBack() => AddStandIn(slot =>
    {
        _standIn = slot;
        TellIfAny(slot, Start(slot, _testMode, []));
        AddTimer(6, () =>
        {
            CheckPlaces("after coming back");
            Server.ExecuteCommand("mp_restartgame 1");
        });
        AddTimer(11, () =>
        {
            CheckPlaces("after a new round");
            // The game does this only for real players, so here it needs help.
            Server.ExecuteCommand("mp_warmup_start");
        });
        AddTimer(23, () =>
        {
            Check(!Game.IsWarmup(), "a warmup ends at once");
            CheckPlaces("after a warmup");
            Logger.LogInformation("SELFTEST done: rejoin, {Failures} failed checks", _testFailures);
            Server.ExecuteCommand("quit");
        });
    });

    /// <summary>Nobody has moved yet, because the stand-in does not start the rep.</summary>
    private void CheckPlaces(string when)
    {
        var off = _session is { State: SessionState.Ready } session && Game.Pawn(session.Slot) is { } pawn
            ? (Game.Position(pawn) - session.PlayerSpawn.Position).FlatLength : -1;
        Check(off is >= 0 and < 40, $"the player is in the arena {when}: {off:F0} units away, {_session?.State}");
    }

    /// <summary>Measures how bots really walk and aim: the bend of each walk, and how far the crosshair is off when they come to see the player.</summary>
    private void Watch(int slot, string spot, int sightings, CCSPlayerPawn me)
    {
        if (Game.Pawn(slot) is not { } pawn) return;
        if (!_watched.TryGetValue(slot, out var w) || w.Spot != spot || w.Rep != _liveRep) _watched[slot] = w = new(spot, _liveRep);
        var at = Game.Position(pawn);
        if (Game.ToVec3(pawn.AbsVelocity).FlatLength > 30)
        {
            if (sightings > w.Sightings) _aimOff.Add(Game.OffAim(pawn, Game.Head(me)));
            w.Walk.Add(at);
        }
        else
        {
            if (w.Walk.Count > 10)
            {
                var (from, way) = (w.Walk[0], w.Walk[^1] - w.Walk[0]);
                if (way.FlatLength > 30) _bends.Add(w.Walk.Max(p => MathF.Abs((p.X - from.X) * way.Y - (p.Y - from.Y) * way.X) / way.FlatLength));
            }
            w.Walk.Clear();
        }
        w.Sightings = sightings;
    }

    private sealed class Watched(string spot, int rep)
    {
        public string Spot => spot;
        public int Rep => rep;
        public int Sightings;
        public List<Vec3> Walk = [];
    }

    private readonly Dictionary<int, Watched> _watched = [];
    private readonly List<float> _aimOff = [], _bends = [];

    private static string Spread(List<float> values)
    {
        if (values.Count == 0) return "none";
        values.Sort();
        return $"median {values[values.Count / 2]:F1}, nine of ten below {values[(int)(values.Count * 0.9)]:F1}, most {values[^1]:F1}, from {values.Count}";
    }

    private static int Lines() => Utilities.FindAllEntitiesByDesignerName<CBeam>("env_beam").Count();

    private void Check(bool ok, string what)
    {
        if (!ok) _testFailures++;
        Logger.LogInformation("SELFTEST {Result}: {What}", ok ? "ok" : "FAILED", what);
    }
}
