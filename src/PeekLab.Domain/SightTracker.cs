namespace PeekLab.Domain;

/// <summary>Counts how often a bot sees the player. A new sighting needs the player fully hidden for a moment first.</summary>
public sealed class SightTracker
{
    public const double HiddenForNewSighting = 0.15;

    private double _hiddenSince = double.NegativeInfinity;

    public int Count { get; private set; }
    public bool Visible { get; private set; }
    /// <summary>Start of the current unbroken view of the player.</summary>
    public double VisibleSince { get; private set; }
    public double HiddenFor(double now) => Visible ? 0 : now - _hiddenSince;

    /// <summary>Returns true when a new sighting starts.</summary>
    public bool Update(double now, bool visible)
    {
        if (visible == Visible) return false;
        Visible = visible;
        if (!visible) { _hiddenSince = now; return false; }
        VisibleSince = now;
        if (Count > 0 && now - _hiddenSince < HiddenForNewSighting) return false;
        Count++;
        return true;
    }
}
