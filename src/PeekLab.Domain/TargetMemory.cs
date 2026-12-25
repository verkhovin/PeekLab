using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>
/// Where a bot thinks the player is. People see movement late, but expect it to go on. So a player who strafes evenly
/// is followed closely, and one who stops or turns is noticed only after the delay.
/// </summary>
public sealed class TargetMemory(double delay)
{
    // How much of the delay people make up for by expecting the movement to go on.
    private const float Lead = 0.8f;
    // Speed is measured over this time.
    private const double SpeedWindow = 0.05;

    private readonly record struct Sample(double Time, Vec3 Head, Vec3 Chest);

    private readonly List<Sample> _seen = [];

    /// <summary>Call this every tick while the player is in view.</summary>
    public void See(double now, Vec3 head, Vec3 chest)
    {
        _seen.Add(new(now, head, chest));
        // One sample older than needed stays, to measure speed from.
        var old = _seen.FindLastIndex(s => s.Time <= now - delay - SpeedWindow);
        if (old > 0) _seen.RemoveRange(0, old);
    }

    public void Forget() => _seen.Clear();

    public Vec3 Guess(double now, bool head)
    {
        if (delay <= 0) return At(_seen[^1]);
        // Early in a sighting there is nothing older than the first moment.
        var known = _seen[Math.Max(0, _seen.FindLastIndex(s => s.Time <= now - delay + 1e-6))];
        var before = _seen[Math.Max(0, _seen.FindLastIndex(s => s.Time <= known.Time - SpeedWindow + 1e-6))];
        if (known.Time <= before.Time) return At(known);
        var ahead = (float)((now - known.Time) / (known.Time - before.Time)) * Lead;
        var (at, moved) = (At(known), At(known) - At(before));
        return new(at.X + moved.X * ahead, at.Y + moved.Y * ahead, at.Z + moved.Z * ahead);

        Vec3 At(Sample s) => head ? s.Head : s.Chest;
    }
}
