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
/// shoots back, and wins or loses. Then it checks that every way to end a session cleans up.
/// </summary>
public sealed partial class PeekLabPlugin
{
    private const double RepLimit = 60;

    private int _testReps, _standIn = -1, _liveRep = -1, _testFailures, _restartSeed;
    private bool _restarted, _skipped;
    private BotBrain? _standInBrain;
    private BotOutput _standInLast;
    private double _repStart;
    private readonly List<double> _gaps = [];
    private Listeners.OnMapStart? _afterMapChange;

    [ConsoleCommand("peeklab_selftest", "Play reps with a bot as the player, then quit: peeklab_selftest <reps>")]
    [CommandHelper(minArgs: 1, usage: "<reps>", whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void SelfTestCommand(CCSPlayerController? player, CommandInfo cmd)
    {
        if (!int.TryParse(cmd.GetArg(1), out _testReps) || _testReps < 1) return;
        AddTimer(8, () => AddStandIn(slot =>
        {
            _standIn = slot;
            Start(slot, "repeek", null);
            Check(_session is not null, "the session started");
        }));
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
        if (session.State != SessionState.Live)
        {
            if (_standInBrain is not null) _driver!.Apply(_standIn, _standInLast with { Forward = 0, Left = 0, Fire = false });
            return;
        }
        if (session.Results.Count >= _testReps) { FinishSelfTest(); return; }

        var now = (double)Server.CurrentTime;
        var enemy = Game.Bots().FirstOrDefault(b => b.Slot != _standIn && b.PawnIsAlive);
        if (Game.Pawn(_standIn) is not { } me || enemy is null || Game.Pawn(enemy.Slot) is not { } target) return;

        if (_liveRep != session.Results.Count)
        {
            _liveRep = session.Results.Count;
            _repStart = now;
            if (session.LastGap > 0) _gaps.Add(session.LastGap);
            if (Game.Sees(target, Game.Eyes(target), Game.Head(me))) Check(false, "the player starts hidden");
            if (me.GunGameImmunity || target.GunGameImmunity)
                Check(false, $"no spawn protection when a rep goes live (player {me.GunGameImmunity}, bot {target.GunGameImmunity})");
            PrepareStandIn(session, me, target, now);
        }
        if (_liveRep == 1 && !_restarted && now - _repStart > 0.3)
        {
            (_restarted, _restartSeed, _liveRep) = (true, session.RepSeed, -1);
            session.Restart();
            return;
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
        if (now - _repStart > RepLimit)
        {
            Check(false, $"rep {_liveRep + 1} ended within {RepLimit} seconds: {session.DebugText(now)}");
            _liveRep = -1;
            session.Restart();
            return;
        }

        var (from, head, chest) = (Game.Eyes(me), Game.Head(target), Game.Chest(target));
        _standInLast = _standInBrain!.Tick(new(now, Server.TickInterval, Game.Sees(me, from, head), Game.Sees(me, from, chest),
            from, head, chest, Game.Position(me), Game.ToVec3(me.AbsVelocity), true));
        if (_standInLast.ResetToSpot) Game.Teleport(me, _standInBrain.Home, _standInLast.Pitch, _standInLast.Yaw);
        _driver!.Apply(_standIn, _standInLast);
    }

    private void PrepareStandIn(Session session, CCSPlayerPawn me, CCSPlayerPawn target, double now)
    {
        // The view angle of a bot can be out of date right after a teleport.
        var (home, yaw) = (Game.Position(me), session.PlayerSpawn.Yaw);
        var side = SeesAfter(90) ? Side.Left : Side.Right;
        var spot = new BotSpot("stand-in", home, yaw, Stance.Stand,
            new([side], [SwingStyle.Wide, SwingStyle.Jiggle], 200, 700, 140), 1, 0);
        var settings = new ModeSettings { ReactionMs = 400, RepeekReactionMs = 250, SwingMinMs = 500, JiggleChance = 0.4f };
        _standInBrain = new(new(spot, true), home, settings, new SeededRandom(_liveRep + 1), now);
        _standInBrain.Warning += text => Logger.LogWarning("SELFTEST stand-in {Text}", text);
        _driver!.Attach(_standIn, 0, yaw, Stance.Stand);

        // Can the stand-in walk to that side until the enemy comes into view?
        bool SeesAfter(float turn)
        {
            var rad = (yaw + turn) * MathF.PI / 180;
            var eyes = Game.Eyes(me);
            return Enumerable.Range(1, 14)
                .Select(i => new Vec3(MathF.Cos(rad) * i * 10, MathF.Sin(rad) * i * 10, 0))
                .TakeWhile(d => Game.CanStandAt(me, home, new(home.X + d.X, home.Y + d.Y, home.Z)))
                .Any(d => Game.Sees(me, new(eyes.X + d.X, eyes.Y + d.Y, eyes.Z), Game.Eyes(target)));
        }
    }

    private void FinishSelfTest()
    {
        var (slot, results) = (_standIn, _session!.Results.ToList());
        _standIn = -1;
        Check(_gaps.Max() < 1.5, $"next rep under 1.5 s: longest {_gaps.Max():F2} s, average {_gaps.Average():F2} s");
        Check(results.Any(r => r.Outcome == RepOutcome.Success) && results.Any(r => r.Outcome == RepOutcome.Failure), "both sides win sometimes");
        Check(results.All(r => r.Peeks > 0), "the bot saw the player in every rep");
        Stop("the test is over");
        AddTimer(1, () =>
        {
            Check(Game.Bots().Select(b => b.Slot).SequenceEqual([slot]), "only the stand-in is left after !stop");
            Check(Game.ReadCvar("bot_quota") == "1", "bot_quota is back to its old value");
            Start(slot, "repeek", null);
        });
        AddTimer(4, () =>
        {
            Check(_session is not null, "a second session runs");
            Guard(() => throw new InvalidOperationException("SELFTEST error on purpose."));
        });
        AddTimer(5, () =>
        {
            Check(_session is null && Game.Bots().Select(b => b.Slot).SequenceEqual([slot]), "an error ends the session and cleans up");
            Start(slot, "repeek", null);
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
            Start(slot, "repeek", null);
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

    private void Check(bool ok, string what)
    {
        if (!ok) _testFailures++;
        Logger.LogInformation("SELFTEST {Result}: {What}", ok ? "ok" : "FAILED", what);
    }
}
