using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Capabilities;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;

namespace PeekLab.Spikes;

/// <summary>
/// Milestone 0 throwaway: strafe a bot out of cover, stop it, turn it, fire one shot, and test line of sight.
/// One human, one bot. Every action prints numbers, so docs/findings.md can hold measurements.
/// </summary>
public sealed class BotSpikePlugin : BasePlugin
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

    public override void Load(bool hotReload)
    {
        RegisterListener<Listeners.OnTick>(OnTick);
        RegisterListener<Listeners.OnMapEnd>(Release);
        RegisterListener<Listeners.OnClientDisconnect>(slot => { if (slot == _bot || slot == _human) Release(); });
    }

    public override void Unload(bool hotReload) => Release();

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

        if (FindBot() is not null) { AddTimer(0.1f, Place); return; }
        Server.ExecuteCommand("bot_quota_mode normal");
        Server.ExecuteCommand(player.Team == CsTeam.Terrorist ? "bot_add_ct" : "bot_add_t");
        AddTimer(1.5f, Place);
        cmd.ReplyToCommand("Adding a bot. Step away from this place.");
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
    public void OnStop(CCSPlayerController? player, CommandInfo cmd) { Release(); cmd.ReplyToCommand("Released."); }

    // ---- setup and cleanup ----

    private void Place()
    {
        var bot = FindBot();
        if (_api is null || Pawn(bot) is not { } pawn) { Say("No living bot found. Try css_sp_bot again."); return; }

        _bot = bot!.Slot;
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
        if (pawn is null || pawn.Handle != _pawnHandle) { Say("Bot died or respawned; released."); Release(); return; }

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
        var speed = pawn.AbsVelocity.X * dx + pawn.AbsVelocity.Y * dy;
        var now = Server.CurrentTime;

        if (_phase == Move.Brake)
        {
            if (speed > StoppedSpeed && now - _phaseStart < 0.4f) { Drive(_moveYaw + 180f); return; }
            Say($"stopped: travelled {travelled:F1}u of {_distance:F0}, peak {_peakSpeed:F0}u/s, " +
                $"brake {(now - _phaseStart) * 1000:F0}ms over {travelled - _brakeDistance:F1}u, end speed {speed:F0}u/s");
            _phase = Move.None;
            Input(0f, 0f);
            return;
        }

        _peakSpeed = MathF.Max(_peakSpeed, speed);
        if (travelled > _progress + 1f) (_progress, _progressAt) = (travelled, now);
        if (now - _progressAt > 0.4f)
        {
            Say($"STUCK after {travelled:F1}u of {_distance:F0}");
            ClearIntent();
            Input(0f, 0f);
            return;
        }

        // Start braking early: the bot still slides about 0.05 s worth of travel.
        if (travelled + speed * 0.05f >= _distance)
        {
            _phase = Move.Brake;
            _phaseStart = now;
            _brakeDistance = travelled;
            Drive(_moveYaw + 180f);
            return;
        }
        Drive(_moveYaw);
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
        Say($"impact is {Flat(p - _pitch, SpikeMath.NormalizeYaw(w - _yaw)):F2}deg away from the aim angle");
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
        player?.PrintToCenter($"bot sees you: {Row(bot, human)}\nyou see bot: {Row(human, bot)}\n" +
            $"engine: bot sees you {Spotted(human, _bot)}, you see bot {Spotted(bot, _human)}");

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
        var (forward, left) = SpikeMath.MoveInput(worldYaw, _yaw);
        Input(forward, left);
    }

    private void Input(float forward, float left) => _api!.UpdateUsercmdMovement(_bot, _move, forward, left);

    private bool Ready(CommandInfo cmd)
    {
        if (_bot >= 0) return true;
        cmd.ReplyToCommand("Use css_sp_bot first.");
        return false;
    }

    private CCSPlayerController? Bot() => _bot < 0 ? null : Utilities.GetPlayerFromSlot(_bot);

    private static CCSPlayerController? FindBot() =>
        Utilities.GetPlayers().FirstOrDefault(p => p is { IsValid: true, IsBot: true, IsHLTV: false, PawnIsAlive: true });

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
        Server.PrintToConsole($"[spike] {text}");
        var player = _human < 0 ? null : Utilities.GetPlayerFromSlot(_human);
        if (player is { IsValid: true }) player.PrintToChat($" [spike] {text}");
    }
}
