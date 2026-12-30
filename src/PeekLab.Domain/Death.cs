namespace PeekLab.Domain;

public enum KillerMove { Held, Swung, Traded }

/// <summary>What the player can learn from a death.</summary>
/// <param name="Spot">Where the bot stood.</param>
/// <param name="SawFor">Seconds from the moment that it saw the player to the last shot.</param>
/// <param name="Off">How far the crosshair was away from the bot at that first moment, in degrees.</param>
/// <param name="FiredAfter">Seconds from that moment to the player's first shot, or null without a shot.</param>
public sealed record Death(string Spot, KillerMove Move, double SawFor, float Off, double? FiredAfter)
{
    private string Moved => Move switch { KillerMove.Traded => "traded its partner", KillerMove.Swung => "swung out", _ => "held the angle" };

    /// <summary>For the small panel in the game.</summary>
    public string Short => FormattableString.Invariant($"{Spot} {Moved}, {SawFor * 1000:F0} ms to kill\nCrosshair {Off:F0}\u00b0 off, ")
        + (FiredAfter is { } fired ? FormattableString.Invariant($"fired after {fired * 1000:F0} ms") : "did not fire");

    public override string ToString()
    {
        return FormattableString.Invariant($"{Spot} {Moved} and killed you {SawFor * 1000:F0} ms after it saw you\n")
            + FormattableString.Invariant($"Your crosshair was {Off:F0} degrees away. ")
            + (FiredAfter is { } fired ? FormattableString.Invariant($"You fired after {fired * 1000:F0} ms") : "You did not fire");
    }
}
