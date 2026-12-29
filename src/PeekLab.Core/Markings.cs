using System.Drawing;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using PeekLab.Api;

namespace PeekLab.Core;

/// <summary>Draws the marks of a mode on the ground. How they look is decided only here, so that all modes look the same.</summary>
internal sealed class Markings
{
    // The accent colour of the control panel, #efb395.
    private static readonly Color Accent = Color.FromArgb(255, 239, 179, 149);
    private const float Width = 2, TipLength = 20;

    private readonly List<CBeam> _beams = [];
    private object? _drawn;

    /// <param name="key">What the marks depend on. With the same key as before they are already there, and this does no work.</param>
    public void Show(CCSPlayerPawn player, object key, Func<IEnumerable<Mark>> marks)
    {
        if (key.Equals(_drawn)) return;
        Clear();
        _drawn = key;
        foreach (var mark in marks())
        {
            if (mark is PathMark path) DrawPath(path.Places.Select(p => Game.OnFloor(player, p)).ToList());
            else if (mark is AreaMark area) DrawArea(player, Game.OnFloor(player, area.Centre), area.Radius);
        }
    }

    public void Clear()
    {
        foreach (var beam in _beams.Where(b => b.IsValid)) beam.Remove();
        Forget();
    }

    /// <summary>For the end of a map, which removes the marks by itself.</summary>
    public void Forget()
    {
        _beams.Clear();
        _drawn = null;
    }

    private void DrawPath(List<Vec3> places)
    {
        for (var i = 1; i < places.Count; i++) Draw(places[i - 1], places[i]);
        if (places.Count < 2) return;
        var (end, back) = (places[^1], places[^2] - places[^1]);
        if (back.FlatLength < 1) return;
        var angle = MathF.Atan2(back.Y, back.X);
        foreach (var turn in (float[])[-0.6f, 0.6f])
        {
            var (sin, cos) = MathF.SinCos(angle + turn);
            Draw(end, new(end.X + cos * TipLength, end.Y + sin * TipLength, end.Z + back.Z / back.FlatLength * TipLength));
        }
    }

    private void DrawArea(CCSPlayerPawn player, Vec3 centre, float radius)
    {
        const int sides = 24, step = 15;
        var edge = Enumerable.Range(0, sides).Select(i =>
        {
            var (sin, cos) = MathF.SinCos(i * 2 * MathF.PI / sides);
            var at = centre;
            for (var far = Math.Min(step, radius); ; far = Math.Min(far + step, radius))
            {
                if (Game.StepTo(player, at, centre.X + cos * far, centre.Y + sin * far) is not { } next) break;
                at = next;
                if (far >= radius) break;
            }
            return at;
        }).ToList();
        for (var i = 0; i < sides; i++) Draw(edge[i], edge[(i + 1) % sides]);
    }

    private void Draw(Vec3 from, Vec3 to)
    {
        const float height = 6;
        if (Utilities.CreateEntityByName<CBeam>("env_beam") is not { IsValid: true } beam) return;
        beam.Render = Accent;
        beam.Width = Width;
        beam.Teleport(new Vector(from.X, from.Y, from.Z + height), new QAngle(0, 0, 0), new Vector(0, 0, 0));
        (beam.EndPos.X, beam.EndPos.Y, beam.EndPos.Z) = (to.X, to.Y, to.Z + height);
        beam.DispatchSpawn();
        _beams.Add(beam);
    }
}
