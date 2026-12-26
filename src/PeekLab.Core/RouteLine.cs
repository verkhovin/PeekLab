using System.Drawing;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using PeekLab.Api;

namespace PeekLab.Core;

/// <summary>Shows a line on the ground: a route from the player spawn to the last zone, or the edge of the area to hold.</summary>
internal sealed class RouteLine
{
    private readonly List<CBeam> _beams = [];
    private object? _drawn;

    /// <summary>Does no work when it is already there.</summary>
    public void ShowRoute(ArenaDefinition arena)
    {
        if (!Starts(arena)) return;
        var from = arena.PlayerSpawns[0].Position;
        foreach (var zone in arena.Route)
        {
            Draw(from, zone.Position);
            from = zone.Position;
        }
    }

    /// <summary>A ring around the place to hold. It follows the floor, and stops at walls and edges.</summary>
    public void ShowArea(CCSPlayerPawn player, Vec3 centre, int radius)
    {
        const int sides = 24, step = 15;
        if (!Starts((centre, radius))) return;
        var edge = Enumerable.Range(0, sides).Select(i =>
        {
            var (sin, cos) = MathF.SinCos(i * 2 * MathF.PI / sides);
            var at = centre;
            for (var far = step; far <= radius && Game.StepTo(player, at, centre.X + cos * far, centre.Y + sin * far) is { } next; far += step) at = next;
            return at;
        }).ToList();
        for (var i = 0; i < sides; i++) Draw(edge[i], edge[(i + 1) % sides]);
    }

    private bool Starts(object what)
    {
        if (what.Equals(_drawn)) return false;
        Clear();
        _drawn = what;
        return true;
    }

    public void Clear()
    {
        foreach (var beam in _beams.Where(b => b.IsValid)) beam.Remove();
        Forget();
    }

    /// <summary>For the end of a map, which removes the line by itself.</summary>
    public void Forget()
    {
        _beams.Clear();
        _drawn = null;
    }

    private void Draw(Vec3 from, Vec3 to)
    {
        const float above = 6;
        if (Utilities.CreateEntityByName<CBeam>("env_beam") is not { IsValid: true } beam) return;
        beam.Render = Color.FromArgb(160, 90, 200, 255);
        beam.Width = 1.5f;
        beam.Teleport(new Vector(from.X, from.Y, from.Z + above), new QAngle(0, 0, 0), new Vector(0, 0, 0));
        (beam.EndPos.X, beam.EndPos.Y, beam.EndPos.Z) = (to.X, to.Y, to.Z + above);
        beam.DispatchSpawn();
        _beams.Add(beam);
    }
}
