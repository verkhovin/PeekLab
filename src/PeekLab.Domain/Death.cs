namespace PeekLab.Domain;

public enum KillerMove { Held, Swung, Traded }

/// <summary>What the player can learn from a death.</summary>
/// <param name="Spot">Where the bot stood.</param>
/// <param name="SawFor">Seconds from the moment that it saw the player to the last shot.</param>
/// <param name="Off">How far the crosshair was away from the bot at that first moment, in degrees.</param>
/// <param name="FiredAfter">Seconds from that moment to the player's first shot, or null without a shot.</param>
public sealed record Death(string Spot, KillerMove Move, double SawFor, float Off, double? FiredAfter)
{
    public override string ToString()
    {
        var move = Move switch { KillerMove.Traded => "traded its partner", KillerMove.Swung => "swung out", _ => "held the angle" };
        return FormattableString.Invariant($"{Spot} {move} and killed you {SawFor * 1000:F0} ms after it saw you\n")
            + FormattableString.Invariant($"Your crosshair was {Off:F0} degrees away. ")
            + (FiredAfter is { } fired ? FormattableString.Invariant($"You fired after {fired * 1000:F0} ms") : "You did not fire");
    }
}
