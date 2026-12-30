using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.UserMessages;
using CounterStrikeSharp.API.Modules.Utils;
using PeekLab.Api;
using PeekLab.Domain;

namespace PeekLab.Core;

/// <summary>Small wrappers around engine calls. Main thread only.</summary>
internal static class Game
{
    public static CCSPlayerPawn? Pawn(int slot) =>
        Utilities.GetPlayerFromSlot(slot) is { IsValid: true, PawnIsAlive: true } c
        && c.PlayerPawn.Value is { IsValid: true, AbsOrigin: not null } pawn ? pawn : null;

    public static IEnumerable<CCSPlayerController> Bots() =>
        Utilities.GetPlayers().Where(p => p is { IsValid: true, IsBot: true, IsHLTV: false });

    public static Vec3 ToVec3(Vector v) => new(v.X, v.Y, v.Z);
    public static Vector ToVector(Vec3 v) => new(v.X, v.Y, v.Z);

    public static Vec3 Position(CCSPlayerPawn pawn) => ToVec3(pawn.AbsOrigin!);

    public static Vec3 Eyes(CCSPlayerPawn pawn) => Above(pawn, pawn.ViewOffset.Z);

    /// <summary>The middle of the head. The eyes are at its back edge, so shots at the eyes can miss from the side.</summary>
    public static Vec3 Head(CCSPlayerPawn pawn)
    {
        const float forward = 5; // Measured, see docs/cs2-notes.md
        var (sin, cos) = MathF.SinCos(pawn.EyeAngles.Y * MathF.PI / 180);
        var eyes = Eyes(pawn);
        return eyes with { X = eyes.X + cos * forward, Y = eyes.Y + sin * forward };
    }

    /// <summary>How far a player's crosshair is away from a point, in degrees.</summary>
    public static float OffAim(CCSPlayerPawn pawn, Vec3 point) =>
        AimMath.Between((pawn.EyeAngles.X, pawn.EyeAngles.Y), AimMath.AnglesTo(Eyes(pawn), point));

    public static ulong MoveKeys(CCSPlayerController player) =>
        (ulong)(player.Buttons & (PlayerButtons.Forward | PlayerButtons.Back | PlayerButtons.Moveleft | PlayerButtons.Moveright));

    public static Vec3 Chest(CCSPlayerPawn pawn) => Above(pawn, pawn.ViewOffset.Z - 16);

    private static Vec3 Above(CCSPlayerPawn pawn, float height)
    {
        var o = Position(pawn);
        return o with { Z = o.Z + height };
    }

    public static void Teleport(CCSPlayerPawn pawn, Vec3 to, float pitch, float yaw) =>
        pawn.Teleport(ToVector(to), new QAngle(pitch, yaw, 0), new Vector(0, 0, 0));

    /// <summary>True when nothing solid is between two points. Players do not block the view.</summary>
    public static bool Sees(CCSPlayerPawn viewer, Vec3 from, Vec3 to) =>
        !Trace.TraceEndShape(ToVector(from), ToVector(to), viewer, new TraceOptions
        {
            InteractsWith = Contents.Solid | Contents.BlockLos | Contents.CsgoOpaque,
            InteractsExclude = Contents.Player,
        }).DidHit();

    /// <summary>True when any part of a body is in view, also a shoulder, a foot or the gun.</summary>
    public static bool SeesBody(CCSPlayerPawn viewer, CCSPlayerPawn other)
    {
        var (from, feet, top) = (Eyes(viewer), Position(other), other.ViewOffset.Z);
        var (_, yaw) = AimMath.AnglesTo(from, feet);
        var (sideX, sideY) = MathF.SinCos(yaw * MathF.PI / 180) is var (s, c) ? (-s * 15, c * 15) : default;
        var (gunY, gunX) = MathF.SinCos(other.EyeAngles.Y * MathF.PI / 180);
        foreach (var height in (float[])[4, top * 0.4f, top * 0.75f, top + 4])
            foreach (var side in (float[])[-1, 0, 1])
                if (Sees(viewer, from, new(feet.X + sideX * side, feet.Y + sideY * side, feet.Z + height))) return true;
        return Sees(viewer, from, new(feet.X + gunX * 30, feet.Y + gunY * 30, feet.Z + top - 8));
    }

    /// <summary>Where a shot at a point would stop, or null when nothing is in its way. For looking into fights that never end.</summary>
    public static string? ShotStops(CCSPlayerPawn shooter, Vec3 at)
    {
        var hit = Trace.TraceEndShape(ToVector(Eyes(shooter)), ToVector(at), shooter, new TraceOptions
        {
            InteractsWith = Contents.Solid | Contents.Window | Contents.Hitbox | Contents.Player | Contents.Debris | Contents.PhysicsProp | Contents.CsgoMoveable,
        });
        return hit.DidHit() ? $"{ToVec3(hit.HitPoint)} by {hit.HitEntity()?.DesignerName}, {hit.Contents}" : null;
    }

    /// <summary>True when a player can stand at a place and get there in a straight line.</summary>
    public static bool CanStandAt(CCSPlayerPawn pawn, Vec3 from, Vec3 to)
    {
        var options = new TraceOptions { InteractsWith = Contents.Solid | Contents.PlayerClip, InteractsExclude = Contents.Player };
        // Raised a little, so that the floor and small steps do not count as walls.
        Vector Up(Vec3 v) => new(v.X, v.Y, v.Z + 18);
        var (mins, maxs) = (new Vector(-16, -16, 0), new Vector(16, 16, 54));
        if (Trace.TraceHullShape(Up(from), Up(to), mins, maxs, pawn, options).DidHit()) return false;
        // No drop below it either. Slopes and the small gap under the feet are fine.
        return Trace.TraceEndShape(Up(to), new Vector(to.X, to.Y, to.Z - 12), pawn, options).DidHit();
    }

    /// <summary>The floor a short step away, up or down a slope or a stair, or null when something is in the way.</summary>
    /// <param name="drop">How far down the floor may be. More than a stair is a ledge to jump down from.</param>
    /// <param name="half">Half the width of the body. A thinner one does not get stuck at a wall that it touches.</param>
    public static Vec3? StepTo(CCSPlayerPawn pawn, Vec3 from, float x, float y, float drop = 18, float half = 16)
    {
        var options = new TraceOptions { InteractsWith = Contents.Solid | Contents.PlayerClip, InteractsExclude = Contents.Player };
        if (Trace.TraceHullShape(new(from.X, from.Y, from.Z + 18), new(x, y, from.Z + 18), new(-half, -half, 0), new(half, half, 54), pawn, options).DidHit()) return null;
        var floor = Trace.TraceEndShape(new(x, y, from.Z + 18), new(x, y, from.Z - drop), pawn, options);
        return floor.DidHit() ? new(x, y, floor.HitPoint.Z) : null;
    }

    /// <summary>
    /// The same place on the real floor, or a small step away from it. Places from the arena editor come from the walkable
    /// surface, which can be some units under the floor or touch a wall, and a player who starts inside something is stuck.
    /// </summary>
    public static Vec3 OnFloor(CCSPlayerPawn pawn, Vec3 place)
    {
        var options = new TraceOptions { InteractsWith = Contents.Solid | Contents.PlayerClip, InteractsExclude = Contents.Player };
        var (mins, maxs) = (new Vector(-16, -16, 0), new Vector(16, 16, 54));
        foreach (var away in (float[])[0, 4, 10, 18])
            for (var turn = 0; turn < (away == 0 ? 1 : 8); turn++)
            {
                var (sin, cos) = MathF.SinCos(turn * MathF.PI / 4);
                var (x, y) = (place.X + cos * away, place.Y + sin * away);
                // From low to high, so that it does not end up on something above it.
                foreach (var up in (float[])[1, 10, 20, 34])
                {
                    var down = Trace.TraceHullShape(new Vector(x, y, place.Z + up), new Vector(x, y, place.Z - 40), mins, maxs, pawn, options);
                    if (!down.IsAllSolid && down.DidHit()) return new(x, y, down.EndPos.Z);
                }
            }
        return place;
    }

    /// <summary>
    /// Full health, armour and ammo. Gives the weapon only when it is not in the hands, which avoids the draw animation.
    /// There is no knife next to it yet, because the game sometimes picks that one. See <see cref="GiveKnife"/>.
    /// </summary>
    public static void Equip(CCSPlayerController player, CCSPlayerPawn pawn, string weapon, Armour armour)
    {
        if (!Holds(pawn, weapon))
        {
            player.RemoveWeapons();
            player.GiveNamedItem($"weapon_{weapon}");
        }
        SetArmour(pawn, armour);
        pawn.Health = pawn.MaxHealth;
        Utilities.SetStateChanged(pawn, "CBaseEntity", "m_iHealth");
        Reload(pawn);
    }

    // Set directly, because giving an item never takes away the helmet of the rep before.
    private static void SetArmour(CCSPlayerPawn pawn, Armour armour)
    {
        pawn.ArmorValue = armour == Armour.None ? 0 : 100;
        Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_ArmorValue");
        if (pawn.ItemServices is not { } items) return;
        items.As<CCSPlayer_ItemServices>().HasHelmet = armour == Armour.Helmet;
        Utilities.SetStateChanged(pawn, "CBasePlayerPawn", "m_pItemServices");
    }

    public static Armour ArmourOf(CCSPlayerPawn pawn) =>
        pawn.ArmorValue == 0 ? Armour.None : pawn.ItemServices?.As<CCSPlayer_ItemServices>().HasHelmet == true ? Armour.Helmet : Armour.Kevlar;

    /// <summary>Fills up the bullets outside the magazine, so that there is always something to reload.</summary>
    public static void FillReserve(CCSPlayerPawn pawn)
    {
        if (Gun(pawn) is var (gun, data)) SetReserve(gun, data.PrimaryReserveAmmoMax);
    }

    public static void Reload(CCSPlayerPawn pawn)
    {
        foreach (var w in Weapons(pawn))
        {
            if (w.As<CCSWeaponBase>().VData is not { MaxClip1: > 0 } data) continue;
            w.Clip1 = data.MaxClip1;
            Utilities.SetStateChanged(w, "CBasePlayerWeapon", "m_iClip1");
            SetReserve(w, data.PrimaryReserveAmmoMax);
        }
    }

    /// <summary>Leaves half a magazine in the gun in the hands.</summary>
    public static void HalveMagazine(CCSPlayerPawn pawn)
    {
        if (Gun(pawn) is not var (gun, data)) return;
        gun.Clip1 = data.MaxClip1 / 2;
        Utilities.SetStateChanged(gun, "CBasePlayerWeapon", "m_iClip1");
    }

    /// <summary>Bullets in the magazine, and whether it is full. The game may take the bullet of a shot after we filled it.</summary>
    public static (int Clip, bool Full)? Ammo(CCSPlayerPawn pawn) =>
        Gun(pawn) is var (gun, data) ? (gun.Clip1, gun.Clip1 >= data.MaxClip1 - 1) : null;

    private static (CBasePlayerWeapon Gun, CCSWeaponBaseVData Data)? Gun(CCSPlayerPawn pawn) =>
        pawn.WeaponServices?.ActiveWeapon.Value is { IsValid: true } gun && gun.As<CCSWeaponBase>().VData is { MaxClip1: > 0 } data ? (gun, data) : null;

    private static void SetReserve(CBasePlayerWeapon weapon, int bullets)
    {
        weapon.ReserveAmmo[0] = bullets;
        Utilities.SetStateChanged(weapon, "CBasePlayerWeapon", "m_pReserveAmmo");
    }

    public static bool Holds(CCSPlayerPawn pawn, string weapon) =>
        pawn.WeaponServices?.ActiveWeapon.Value is { IsValid: true } active && WeaponName(active) == $"weapon_{weapon}";

    /// <summary>Call this a few ticks after <see cref="Equip"/>, when the gun is in the hands.</summary>
    public static void GiveKnife(CCSPlayerController player, CCSPlayerPawn pawn)
    {
        if (!Weapons(pawn).Any(w => w.DesignerName.Contains("knife") || w.DesignerName.Contains("bayonet"))) player.GiveNamedItem("weapon_knife");
    }

    private static List<CBasePlayerWeapon> Weapons(CCSPlayerPawn pawn) =>
        pawn.WeaponServices?.MyWeapons.Select(h => h.Value).Where(w => w is { IsValid: true }).Select(w => w!).ToList() ?? [];

    // Variants such as the USP-S and M4A1-S share an entity name, so the item number decides.
    private static string WeaponName(CBasePlayerWeapon w) => w.AttributeManager.Item.ItemDefinitionIndex switch
    {
        60 => "weapon_m4a1_silencer",
        61 => "weapon_usp_silencer",
        63 => "weapon_cz75a",
        64 => "weapon_revolver",
        23 => "weapon_mp5sd",
        _ => w.DesignerName,
    };

    /// <summary>CS2 shows a notice during warmup and treats deaths differently.</summary>
    public static bool IsWarmup() => Rules()?.WarmupPeriod == true;

    /// <summary>
    /// Lets this many players into a team. The game allows 20, and only one for each spawn point of the map, 16 on Mirage.
    /// So this raises the limit and adds spawn points. They stay until the map changes. Where they are makes no difference, because we put everybody in place.
    /// </summary>
    public static void AllowTeam(CsTeam team, int size)
    {
        var name = team == CsTeam.CounterTerrorist ? "info_player_counterterrorist" : "info_player_terrorist";
        if (Rules() is { } rules)
        {
            (rules.MaxNumCTs, rules.MaxNumTerrorists) = (Math.Max(rules.MaxNumCTs, size), Math.Max(rules.MaxNumTerrorists, size));
            // The game goes on counting kicked bots until somebody joins or a round starts. Then the team looks full, and nobody can join.
            var players = Utilities.GetPlayers().Where(p => p is { IsValid: true, IsHLTV: false }).ToList();
            (rules.NumCT, rules.NumTerrorist) = (players.Count(p => p.Team == CsTeam.CounterTerrorist), players.Count(p => p.Team == CsTeam.Terrorist));
        }
        // Some maps, like Inferno, also have spawn points for 2v2. Those are switched off, and the game does not count them.
        var spawns = Utilities.FindAllEntitiesByDesignerName<SpawnPoint>(name).Where(s => s.Enabled).ToList();
        for (var i = spawns.Count; i < size && spawns.Count > 0; i++)
        {
            if (Utilities.CreateEntityByName<SpawnPoint>(name) is not { } spawn) return;
            var like = spawns[i % spawns.Count];
            spawn.Teleport(like.AbsOrigin, like.AbsRotation, null);
            spawn.DispatchSpawn();
        }
    }

    /// <summary>The state of the match, for the log.</summary>
    public static string Describe() => Rules() is { } r
        ? $"Game time {Server.CurrentTime:F0}, round since {r.RoundStartTime:F0}, match started: {r.HasMatchStarted}, warmup: {r.WarmupPeriod}, phase {r.GamePhase}, result {r.RoundWinStatus}, T {r.NumTerrorist} of {r.MaxNumTerrorists} ({r.NumSpawnableTerrorist} can spawn), CT {r.NumCT} of {r.MaxNumCTs} ({r.NumSpawnableCT} can spawn), bots {Bots().Count()}, quota {ReadCvar("bot_quota")}"
        : "No rules";

    private static CCSGameRules? Rules() =>
        Utilities.FindAllEntitiesByDesignerName<CCSGameRulesProxy>("cs_gamerules").FirstOrDefault()?.GameRules;

    /// <summary>Removes blood, bullet marks and everything that lies on the ground, for one player.</summary>
    public static void CleanUp(CCSPlayerController player)
    {
        foreach (var weapon in Utilities.FindAllEntitiesByDesignerName<CBasePlayerWeapon>("weapon_").ToList())
            if (weapon is { IsValid: true, OwnerEntity.IsValid: false }) weapon.Remove();
        if (player.IsBot) return;
        // The marks are drawn by the player's own game. This is the message that the engine has for it.
        var message = UserMessage.FromId(ClearWorldDecals);
        message.SetUInt("flagstoclear", AllButPermanent);
        message.Send(player);
    }

    private const int ClearWorldDecals = 202;
    // The same value that the engine sends to clean a body.
    private const uint AllButPermanent = 0xFFFFFFFE;

    public static void Freeze(CCSPlayerPawn pawn, bool frozen)
    {
        var type = frozen ? MoveType_t.MOVETYPE_NONE : MoveType_t.MOVETYPE_WALK;
        if (pawn.ActualMoveType == type) return;
        pawn.MoveType = pawn.ActualMoveType = type;
        Utilities.SetStateChanged(pawn, "CBaseEntity", "m_MoveType");
        // The game of the player moves by this one. When it does not know, it walks on and is pulled back.
        if (Schema.IsSchemaFieldNetworked("CBaseEntity", "m_nActualMoveType")) Utilities.SetStateChanged(pawn, "CBaseEntity", "m_nActualMoveType");
    }

    public static string? ReadCvar(string name) => name switch
    {
        "bot_quota" => ConVar<int>.Find(name)?.Value.ToString(),
        "bot_join_after_player" => ConVar<bool>.Find(name)?.Value is { } on ? (on ? "1" : "0") : null,
        _ => ConVar<string>.Find(name)?.Value,
    };
}
