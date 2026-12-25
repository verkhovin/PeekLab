using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>Follows the player along the zones of a route.</summary>
public sealed class RouteTracker(IReadOnlyList<RouteZone> route)
{
    // Zones are flat, but a player on the floor above or below is not in them.
    private const float Height = 72f;

    /// <summary>How many zones the player has reached.</summary>
    public int Entered { get; private set; }

    /// <summary>
    /// The zones entered since the last call, in order. Entering a later zone also enters the ones before it,
    /// because the player has gone past them.
    /// </summary>
    public IEnumerable<int> Update(Vec3 player)
    {
        for (var last = route.Count - 1; last >= Entered; last--)
        {
            var d = route[last].Position - player;
            if (d.FlatLength > route[last].Radius || MathF.Abs(d.Z) > Height) continue;
            while (Entered <= last) yield return Entered++;
            yield break;
        }
    }
}
