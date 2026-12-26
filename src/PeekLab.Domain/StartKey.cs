namespace PeekLab.Domain;

/// <summary>
/// Waits for a key that goes down. A key that is still held from the last rep does not count, or else there would be no pause.
/// </summary>
public sealed class StartKey
{
    /// <summary>Right after a respawn, the game can report held keys a little late.</summary>
    public const double IgnoreFor = 0.15;

    private ulong _held;
    private double _since;

    public void Wait(double now, ulong held) => (_since, _held) = (now, held);

    public bool Pressed(double now, ulong keys)
    {
        var fresh = (keys & ~_held) != 0;
        _held = keys;
        return fresh && now - _since >= IgnoreFor;
    }
}
