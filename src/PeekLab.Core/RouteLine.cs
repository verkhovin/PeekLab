using System.Drawing;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using PeekLab.Api;

namespace PeekLab.Core;

/// <summary>Shows a route as a line on the ground, from the player spawn to the last zone.</summary>
internal sealed class RouteLine
{
    private readonly List<CBeam> _beams = [];
    private ArenaDefinition? _drawn;

    /// <summary>Draws the route of an arena, or nothing. Does no work when it is already there.</summary>
    public void Show(ArenaDefinition? arena)
    {
        if (_drawn == arena) return;
        Clear();
        _drawn = arena;
        if (arena is null) return;
        var from = arena.PlayerSpawns[0].Position;
        foreach (var zone in arena.Route)
        {
            Draw(from, zone.Position);
            from = zone.Position;
        }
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
