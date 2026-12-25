using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Utils;

namespace PeekLab.Spikes;

/// <summary>Runs the spike on a server without players. A second bot stands in for the human.</summary>
public sealed partial class BotSpikePlugin
{
    [ConsoleCommand("sp_selftest_on_start", "Run the self-test once the map is up, then quit")]
    [CommandHelper(whoCanExecute: CommandUsage.SERVER_ONLY)]
    public void OnSelfTestAtStart(CCSPlayerController? player, CommandInfo cmd) => AddTimer(8f, () => SelfTest(true));

    private long _standInLock = -1;

    private void CountBots() => Say("bots: " + string.Join(", ",
        Utilities.GetPlayers().Where(p => p.IsBot).Select(p => $"{p.PlayerName} {p.Team}")));

    private void SelfTest(bool quit)
    {
        _selfTest = true;
        Say($"SELFTEST players at start: {Utilities.GetPlayers().Count}, warmup: {Utilities.GetGameRules()?.WarmupPeriod}, sv_cheats: {ConVar<bool>.Find("sv_cheats")?.Value}");
        var t = 0f;
        void Then(float wait, string name, Action action)
        {
            AddTimer(t, () => { Say($"SELFTEST {name}"); action(); });
            t += wait;
        }
        Then(2.5f, "add one bot", () => AddOneBot("ct"));
        Then(0.1f, "count (expected 1 CT)", CountBots);
        Then(3f, "add two bots", () =>
        {
            Server.ExecuteCommand("bot_kick");
            Server.ExecuteCommand("bot_join_team any");
            Server.ExecuteCommand("bot_add_t");
            Server.ExecuteCommand("bot_add_ct");
        });
        Then(1.5f, "place", () =>
        {
            _api = BotApi.Get();
            var bots = Utilities.GetPlayers().Where(p => p.IsBot && Pawn(p) is not null).ToList();
            var spawns = Utilities.FindAllEntitiesByDesignerName<CBaseEntity>("info_player_terrorist")
                .Where(s => s.AbsOrigin is not null).Select(s => s.AbsOrigin!).ToList();
            Say($"api {_api is not null}, bots {bots.Count}, spawns {spawns.Count}");
            if (_api is null || bots.Count < 2 || spawns.Count < 2) return;

            var a = spawns[0];
            var b = spawns.OrderByDescending(s => Flat(s.X - a.X, s.Y - a.Y)).First();
            _human = bots[1].Slot;
            // First stand on the bot's spot, then move away: the bot must wait for that.
            var (bx, by, bz) = (b.X, b.Y, b.Z + 4);
            Pawn(bots[1])!.Teleport(new Vector(a.X, a.Y, a.Z + 4), new QAngle(0, 0, 0), new Vector(0, 0, 0));
            AddTimer(0.8f, () =>
            {
                Say($"spot blocked, bot placed: {_bot >= 0} (expected False). Moving away.");
                Pawn(Utilities.GetPlayerFromSlot(_human))?.Teleport(new Vector(bx, by, bz), new QAngle(0, 0, 0), new Vector(0, 0, 0));
            });
            Say($"teams: bot {bots[0].Team}, stand-in {bots[1].Team}");
            _standInLock = _api.AcquireLock(_human, LockKind.All);
            Say($"stand-in lock {_standInLock}, distance {Flat(b.X - a.X, b.Y - a.Y):F0}u");
            _spot = (a.X, a.Y, a.Z + 4);
            // Face away from the target, so that aiming has something to turn.
            _spotYaw = SpikeMath.NormalizeYaw(SpikeMath.AnglesTo(b.X - a.X, b.Y - a.Y, 0).Yaw + 60f);
            _keepBot = true;
            TryPlace();
        });
        Then(1.5f, "weapon", () => Say($"active weapon {_api?.BotActiveWeaponDef(_bot)} (AK-47 is 7)"));
        Then(2f, "swing left", () => StartSwing("left", 96f));
        Then(2f, "swing right", () => StartSwing("right", 96f));
        Then(0.3f, "line of sight", () => _los = true);
        Then(0.2f, "line of sight off", () => _los = false);
        Then(2.5f, "shoot", () => { _aim = _shoot = true; _aimStart = Server.CurrentTime; });
        Then(1f, "stand-in", () => Say($"stand-in health {Pawn(Utilities.GetPlayerFromSlot(_human))?.Health}"));
        // The bot still looks at the stand-in, so these check movement with a turned view.
        Then(2f, "swing left, view turned", () => StartSwing("left", 60f));
        Then(2f, "swing right, view turned", () => StartSwing("right", 60f));
        Then(4f, "fight", () => { _reaction = 0.45f; StartSwing("left", 96f); _fight = true; });
        Then(2.5f, "extra bot", () => Server.ExecuteCommand("bot_add_t"));
        Then(0.1f, "count (expected 2: the bot and the stand-in)", CountBots);
        Then(1f, "done", () => { _keepBot = false; Release(); _api?.ReleaseLock(_human, _standInLock); Server.ExecuteCommand("bot_kick"); });
        if (quit) AddTimer(t, () => Server.ExecuteCommand("quit"));
    }
}
