using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Capabilities;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;

namespace PeekLab.Spikes;

/// <summary>
/// Milestone 0 throwaway: strafe a bot out of cover, stop it, turn it, fire one shot, and test line of sight.
/// One human, one bot. Every action prints numbers, so docs/findings.md can hold measurements.
/// </summary>
public sealed partial class BotSpikePlugin : BasePlugin
{
    public override string ModuleName => "PeekLab bot spike";
    public override string ModuleVersion => "0.0.1";

    private static readonly PluginCapability<IBotControllerApi> BotApi = new("botcontroller:api");

    private enum Move { None, Out, Brake, Back }

    private const float StoppedSpeed = 15f;
    private const float AccurateSpeed = 60f;

    private IBotControllerApi? _api;
    private int _human = -1;
    private int _bot = -1;
    private nint _pawnHandle;
    private long _lock = -1, _view = -1, _move = -1;

    private (float X, float Y, float Z) _spot;
    private float _spotYaw, _pitch, _yaw;

    private Move _phase;
    private float _moveYaw, _distance, _phaseStart, _progressAt, _progress, _peakSpeed, _brakeDistance;

    private bool _aim, _shoot, _fight, _los;
    private float _reaction, _seenAt = -1f, _aimStart;
    private int _shots, _tick;

    // Where the human stood at the last command, to return there after dying.
    private (float X, float Y, float Z, float Pitch, float Yaw)? _humanSpot;
    private bool _kickPending, _keepBot, _selfTest;
    private int _kicks, _placeTries, _waitSlot;
    private long _waitLock = -1;

    public override void Load(bool hotReload)
    {
        RegisterListener<Listeners.OnTick>(OnTick);
        RegisterListener<Listeners.OnMapEnd>(Release);
        RegisterListener<Listeners.OnClientDisconnect>(slot => { if (slot == _bot || slot == _human) Release(); });
    }

    public override void Unload(bool hotReload) => Release();

    [GameEventHandler]
    public HookResult OnSpawn(EventPlayerSpawn e, GameEventInfo info)
    {
        if (!_keepBot || e.Userid is not { IsValid: true } who) return HookResult.Continue;
        if (who.Slot == _human && !_selfTest && _humanSpot is { } s)
            AddTimer(0.2f, () => Pawn(who)?.Teleport(new Vector(s.X, s.Y, s.Z), new QAngle(s.Pitch, s.Yaw, 0), new Vector(0, 0, 0)));
        else if (who.IsBot && who.Slot != _human && _bot < 0)
            AddTimer(0.3f, TryPlace);
        else if (who.IsBot && _bot >= 0 && !_kickPending)
        {
            _kickPending = true;
            AddTimer(0.3f, KickExtraBots);
        }
        return HookResult.Continue;
    }

    // ---- commands ----

    [ConsoleCommand("css_sp_bot", "Put the bot where you stand, looking where you look")]
    public void OnBot(CCSPlayerController? player, CommandInfo cmd)
    {
        if (Pawn(player) is not { AbsOrigin: { } o } pawn) return;
        _api = BotApi.Get();
        if (_api is null) { cmd.ReplyToCommand("BotController API not found. Is BotControllerImpl loaded?"); return; }

        Release();
        _human = player!.Slot;
        _spot = (o.X, o.Y, o.Z);
        _spotYaw = pawn.EyeAngles.Y;

        _keepBot = true;
        _humanSpot = null;
        _placeTries = _kicks = 0;
        if (FindBot() is not null) { AddTimer(0.1f, TryPlace); return; }
        AddOneBot(player.Team == CsTeam.Terrorist ? "ct" : "t");
        AddTimer(0.5f, TryPlace);
        cmd.ReplyToCommand("Adding a bot.");
    }

    [ConsoleCommand("css_sp_swing", "css_sp_swing <left|right> [distance]")]
    public void OnSwing(CCSPlayerController? player, CommandInfo cmd)
    {
        if (Ready(cmd)) StartSwing(cmd.GetArg(1), Number(cmd, 2, 96f));
    }

    [ConsoleCommand("css_sp_fight", "css_sp_fight <left|right> [distance] [reactionMs]: swing, stop, react, shoot")]
    public void OnFight(CCSPlayerController? player, CommandInfo cmd)
    {
        if (!Ready(cmd)) return;
        _reaction = Number(cmd, 3, 450f) / 1000f;
        _seenAt = -1f;
        StartSwing(cmd.GetArg(1), Number(cmd, 2, 96f));
        _fight = true;
    }

    [ConsoleCommand("css_sp_back", "Strafe back to the spot")]
    public void OnBack(CCSPlayerController? player, CommandInfo cmd)
    {
        if (!Ready(cmd) || Pawn(Bot()) is not { AbsOrigin: { } o }) return;
        ClearIntent();
        var (_, yaw) = SpikeMath.AnglesTo(_spot.X - o.X, _spot.Y - o.Y, 0);
        StartMove(Move.Back, yaw, Flat(_spot.X - o.X, _spot.Y - o.Y));
    }

    [ConsoleCommand("css_sp_aim", "Turn the bot smoothly to your head and keep tracking")]
    public void OnAim(CCSPlayerController? player, CommandInfo cmd)
    {
        if (!Ready(cmd)) return;
        _aim = !_aim;
        _aimStart = Server.CurrentTime;
        Say($"aim {(_aim ? "on" : "off")}");
    }

    [ConsoleCommand("css_sp_shoot", "Turn to your head, then fire one bullet")]
    public void OnShoot(CCSPlayerController? player, CommandInfo cmd)
    {
        if (!Ready(cmd)) return;
        _aim = _shoot = true;
        _aimStart = Server.CurrentTime;
    }

    [ConsoleCommand("css_sp_los", "Show line of sight in both directions")]
    public void OnLos(CCSPlayerController? player, CommandInfo cmd) { if (Ready(cmd)) _los = !_los; }

    [ConsoleCommand("css_sp_stop", "Release the bot back to its normal AI")]
    public void OnStop(CCSPlayerController? player, CommandInfo cmd) { _keepBot = false; Release(); cmd.ReplyToCommand("Released."); }

    // ---- setup and cleanup ----

    /// <summary>Replaces all bots with one. bot_add_ct and bot_add_t can also bring in a bot for the other team.</summary>
    private static void AddOneBot(string team)
    {
        Server.ExecuteCommand("bot_kick");
        Server.ExecuteCommand("bot_quota_mode normal");
        Server.ExecuteCommand($"bot_join_team {team}");
        Server.ExecuteCommand("bot_quota 1");
    }

    /// <summary>With a player on the server, CS2 sometimes adds a second bot for the player's own team.</summary>
    private void KickExtraBots()
    {
        _kickPending = false;
        if (_bot < 0) return;
        var bots = Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: true, IsHLTV: false }).ToList();
        var extras = bots.Where(p => p.Slot != _bot && p.Slot != _human).ToList();
        if (extras.Count == 0) return;
        // Lower the quota as well, or the server replaces every kicked bot.
        Server.ExecuteCommand($"bot_quota {bots.Count - extras.Count}");
        foreach (var extra in extras)
        {
            // The limit stops an endless loop if the server keeps refilling.
            if (++_kicks > 5) return;
            Say($"Kicking extra bot '{extra.PlayerName}' ({extra.Team})");
            Server.ExecuteCommand($"kickid {extra.UserId}");
        }
    }

    private void TryPlace()
    {
        if (!_keepBot || _bot >= 0) return;
        if (FindBot() is { } bot)
        {
            _placeTries = 0;
            if (HumanInTheWay())
            {
                // Keep the bot still until there is room for it.
                if (_waitLock < 0)
                {
                    _waitSlot = bot.Slot;
                    _waitLock = _api!.AcquireLock(_waitSlot, LockKind.All);
                    Say("Spot saved. Move away (noclip works) and the bot appears.");
                }
                AddTimer(0.1f, TryPlace);
                return;
            }
            Place(bot);
            EndWait();
            KickExtraBots();
            return;
        }
        if (++_placeTries < 20) AddTimer(0.5f, TryPlace);
        else Say("No living bot after 10 seconds. Try !sp_bot again.");
    }

    private bool HumanInTheWay() =>
        Pawn(Utilities.GetPlayerFromSlot(_human)) is { AbsOrigin: { } o } &&
        Flat(o.X - _spot.X, o.Y - _spot.Y) < 64f && MathF.Abs(o.Z - _spot.Z) < 80f;

    private void EndWait()
    {
        if (_waitLock > 0) _api?.ReleaseLock(_waitSlot, _waitLock);
        _waitLock = -1;
    }

    private void Place(CCSPlayerController bot)
    {
        if (_api is null || Pawn(bot) is not { } pawn) return;
        bot.RemoveWeapons();
        bot.GiveNamedItem("weapon_ak47");

        _bot = bot.Slot;
        _pawnHandle = pawn.Handle;
        (_pitch, _yaw) = (0f, _spotYaw);
        pawn.Teleport(new Vector(_spot.X, _spot.Y, _spot.Z), new QAngle(0, _spotYaw, 0), new Vector(0, 0, 0));

        _lock = _api.AcquireLock(_bot, LockKind.All);
        _view = _api.StartViewControl(_bot, _pitch, _yaw);
        _move = _api.StartUsercmdMovement(_bot, 0f, 0f);
        Say($"Bot '{bot.PlayerName}' placed. API v{_api.ApiVersion}, lock={_lock}, view={_view}, move={_move} (-1 means failed)");
        if (_lock < 0 || _view < 0 || _move < 0) Release();
    }

    private void Release()
    {
        EndWait();
        if (_api is not null && _bot >= 0)
        {
            if (_move > 0) _api.CancelUsercmdMovement(_bot, _move);
            if (_view > 0) _api.StopViewControl(_bot, _view);
            if (_lock > 0) _api.ReleaseLock(_bot, _lock);
        }
        _lock = _view = _move = -1;
        _bot = -1;
        _los = false;
        ClearIntent();
    }

    private void ClearIntent()
    {
        _phase = Move.None;
        _aim = _shoot = _fight = false;
        _seenAt = -1f;
    }

    // ---- per tick ----

    private void OnTick()
    {
        if (_bot < 0 || _api is null) return;
        var pawn = Pawn(Bot());
        if (pawn is null || pawn.Handle != _pawnHandle) { Say("Bot died. It comes back to its spot after respawning."); Release(); return; }

        var human = Pawn(Utilities.GetPlayerFromSlot(_human));
        _tick++;

        TickMove(pawn);
        if (human is not null)
        {
            if (_fight) TickFight(pawn, human);
            if (_aim) TickAim(pawn, human);
            if (_los && _tick % 8 == 0) ShowLos(pawn, human);
        }
        _api.UpdateViewControl(_bot, _view, _pitch, _yaw);
    }

    private void StartSwing(string side, float distance)
    {
        ClearIntent();
        StartMove(Move.Out, _spotYaw + (side.StartsWith('r') ? -90f : 90f), distance);
    }

    private void StartMove(Move phase, float worldYaw, float distance)
    {
        _phase = phase;
        _moveYaw = worldYaw;
        _distance = distance;
        _phaseStart = _progressAt = Server.CurrentTime;
        _progress = _peakSpeed = 0f;
        if (Pawn(Bot()) is { AbsOrigin: { } o }) _moveFrom = (o.X, o.Y);
    }

    private (float X, float Y) _moveFrom;

    private void TickMove(CCSPlayerPawn pawn)
    {
        if (_phase == Move.None || pawn.AbsOrigin is not { } o) { Input(0f, 0f); return; }

        var rad = _moveYaw * MathF.PI / 180f;
        var (dx, dy) = (MathF.Cos(rad), MathF.Sin(rad));
        var travelled = (o.X - _moveFrom.X) * dx + (o.Y - _moveFrom.Y) * dy;
        var drift = (o.Y - _moveFrom.Y) * dx - (o.X - _moveFrom.X) * dy;
        var speed = pawn.AbsVelocity.X * dx + pawn.AbsVelocity.Y * dy;
        var now = Server.CurrentTime;
        var v = pawn.AbsVelocity;
        var against = MathF.Atan2(-v.Y, -v.X) * 180f / MathF.PI;

        if (_phase == Move.Brake)
        {
            if (Flat(v.X, v.Y) > StoppedSpeed && now - _phaseStart < 0.4f) { Drive(against); return; }
            Say($"stopped: travelled {travelled:F1}u of {_distance:F0}, sideways drift {drift:F1}u, peak {_peakSpeed:F0}u/s, " +
                $"brake {(now - _phaseStart) * 1000:F0}ms over {travelled - _brakeDistance:F1}u, end speed {Flat(v.X, v.Y):F0}u/s");
            _phase = Move.None;
            Input(0f, 0f);
            return;
        }

        _peakSpeed = MathF.Max(_peakSpeed, speed);
        if (travelled > _progress + 1f) (_progress, _progressAt) = (travelled, now);
        if (now - _progressAt > 0.4f)
        {
            Say($"STUCK after {travelled:F1}u of {_distance:F0}, sideways drift {drift:F1}u");
            ClearIntent();
            Input(0f, 0f);
            return;
        }

        // Start braking early: the bot still slides about 0.07 s worth of travel.
        if (travelled + speed * 0.07f >= _distance)
        {
            _phase = Move.Brake;
            _phaseStart = now;
            _brakeDistance = travelled;
            Drive(against);
            return;
        }
        // Steer back onto the line when the 8 key directions do not match it.
        Drive(_moveYaw - Math.Clamp(drift * 5f, -45f, 45f));
    }

    private void TickFight(CCSPlayerPawn bot, CCSPlayerPawn human)
    {
        var now = Server.CurrentTime;
        var visible = Sees(bot, human, 0f) || Sees(bot, human, -16f);
        if (!visible) { if (_seenAt >= 0f) Say("lost sight, shot cancelled"); _seenAt = -1f; _aim = _shoot = false; return; }
        if (_seenAt < 0f) { _seenAt = now; Say("bot sees you"); }
        if (now - _seenAt < _reaction || _phase != Move.None) return;

        _fight = false;
        _aim = _shoot = true;
        _aimStart = now;
        Say($"reacting {(now - _seenAt) * 1000:F0}ms after first sight");
    }

    private void TickAim(CCSPlayerPawn bot, CCSPlayerPawn human)
    {
        var (bx, by, bz) = Eyes(bot);
        var (hx, hy, hz) = Eyes(human);
        var (tp, ty) = SpikeMath.AnglesTo(hx - bx, hy - by, hz - bz);
        float error;
        (_pitch, _yaw, error) = SpikeMath.TurnStep(_pitch, _yaw, tp, ty, Server.TickInterval);

        var speed = Flat(bot.AbsVelocity.X, bot.AbsVelocity.Y);
        if (!_shoot || error > 0.25f || speed > AccurateSpeed) return;

        _shoot = false;
        _shots = 0;
        // 50 ms is shorter than one AK cycle, so exactly one bullet is expected.
        var token = _api!.InjectUsercmd(_bot, (ulong)PlayerButtons.Attack, 50);
        Say($"fire: token={token}, turned in {(Server.CurrentTime - _aimStart) * 1000:F0}ms, error {error:F2}deg, speed {speed:F0}u/s");
        AddTimer(0.5f, () => Say($"bullets fired: {_shots} (expected 1)"));
    }

    [GameEventHandler]
    public HookResult OnWeaponFire(EventWeaponFire e, GameEventInfo info)
    {
        if (_bot >= 0 && e.Userid?.Slot == _bot) _shots++;
        return HookResult.Continue;
    }

    [GameEventHandler]
    public HookResult OnImpact(EventBulletImpact e, GameEventInfo info)
    {
        if (_bot < 0 || e.Userid?.Slot != _bot || Pawn(Bot()) is not { } pawn) return HookResult.Continue;
        var (x, y, z) = Eyes(pawn);
        var (p, w) = SpikeMath.AnglesTo(e.X - x, e.Y - y, e.Z - z);
        Say($"impact is {Flat(p - _pitch, SpikeMath.NormalizeYaw(w - _yaw)):F2}deg away from the aim angle, {MathF.Sqrt((e.X - x) * (e.X - x) + (e.Y - y) * (e.Y - y)):F0}u from the bot");
        return HookResult.Continue;
    }

    [GameEventHandler]
    public HookResult OnHurt(EventPlayerHurt e, GameEventInfo info)
    {
        if (_bot >= 0 && e.Attacker?.Slot == _bot) Say($"hit you: {e.DmgHealth} damage, hitgroup {e.Hitgroup}");
        return HookResult.Continue;
    }

    // ---- line of sight ----

    private void ShowLos(CCSPlayerPawn bot, CCSPlayerPawn human)
    {
        var player = Utilities.GetPlayerFromSlot(_human);
        var text = $"bot sees you: {Row(bot, human)}\nyou see bot: {Row(human, bot)}\n" +
            $"engine: bot sees you {Spotted(human, _bot)}, you see bot {Spotted(bot, _human)}";
        if (_selfTest) Say(text.Replace('\n', '|')); else player?.PrintToCenter(text);

        static string Row(CCSPlayerPawn from, CCSPlayerPawn to) =>
            $"head {Yes(Sees(from, to, 0f))} chest {Yes(Sees(from, to, -16f))} " +
            $"left {Yes(Sees(from, to, -16f, 12f))} right {Yes(Sees(from, to, -16f, -12f))}";
        static string Yes(bool b) => b ? "YES" : "-";
        static string Spotted(CCSPlayerPawn who, int by) =>
            Yes((who.EntitySpottedState.SpottedByMask[by / 32] & (1u << (by % 32))) != 0);
    }

    /// <summary>Trace from the eyes to a point on the other player. "side" shifts it sideways as seen by the viewer.</summary>
    private static bool Sees(CCSPlayerPawn from, CCSPlayerPawn to, float up, float side = 0f)
    {
        var (fx, fy, fz) = Eyes(from);
        var (tx, ty, tz) = Eyes(to);
        var len = MathF.Max(Flat(tx - fx, ty - fy), 0.01f);
        var end = new Vector(tx - (ty - fy) / len * side, ty + (tx - fx) / len * side, tz + up);
        var hit = Trace.TraceEndShape(new Vector(fx, fy, fz), end, from, new TraceOptions
        {
            InteractsWith = Contents.Solid | Contents.BlockLos | Contents.CsgoOpaque,
            InteractsExclude = Contents.Player,
        });
        return !hit.DidHit();
    }

    // ---- helpers ----

    private void Drive(float worldYaw)
    {
        var (forward, left) = SpikeMath.KeysToward(worldYaw, _yaw);
        Input(forward, left);
    }

    private void Input(float forward, float left) => _api!.UpdateUsercmdMovement(_bot, _move, forward, left);

    private bool Ready(CommandInfo cmd)
    {
        if (_bot >= 0)
        {
            if (Pawn(Utilities.GetPlayerFromSlot(_human)) is { AbsOrigin: { } o } p)
                _humanSpot = (o.X, o.Y, o.Z, p.EyeAngles.X, p.EyeAngles.Y);
            return true;
        }
        cmd.ReplyToCommand("Use css_sp_bot first.");
        return false;
    }

    private CCSPlayerController? Bot() => _bot < 0 ? null : Utilities.GetPlayerFromSlot(_bot);

    /// <summary>A living bot on the other team than the human.</summary>
    private CCSPlayerController? FindBot() =>
        Utilities.GetPlayers().FirstOrDefault(p => p.Slot != _human && p.Team != Utilities.GetPlayerFromSlot(_human)?.Team && p is { IsValid: true, IsBot: true, IsHLTV: false, PawnIsAlive: true });

    private static CCSPlayerPawn? Pawn(CCSPlayerController? c) =>
        c is { IsValid: true, PawnIsAlive: true } && c.PlayerPawn.Value is { IsValid: true } pawn ? pawn : null;

    private static (float X, float Y, float Z) Eyes(CCSPlayerPawn pawn)
    {
        var o = pawn.AbsOrigin!;
        return (o.X, o.Y, o.Z + pawn.ViewOffset.Z);
    }

    private static float Flat(float x, float y) => MathF.Sqrt(x * x + y * y);

    private static float Number(CommandInfo cmd, int index, float fallback) =>
        cmd.ArgCount > index && float.TryParse(cmd.GetArg(index), System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private void Say(string text)
    {
        Logger.LogInformation("[spike] {Text}", text);
        var player = _human < 0 ? null : Utilities.GetPlayerFromSlot(_human);
        if (player is { IsValid: true }) player.PrintToChat($" [spike] {text}");
    }
}
