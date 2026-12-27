using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>Strafes along a line and counter-strafes to a stop, using only keyboard directions.</summary>
public sealed class StrafeMotion(Vec3 from, float worldYaw, float distance, double start)
{
    public enum Status { Moving, Braking, Done, Stuck }

    private const float StoppedSpeed = 15f;
    // The bot still slides about this many seconds of travel while braking.
    private const float BrakeLead = 0.07f;
    private const double BrakeTimeout = 0.4, StuckAfter = 0.4;

    private double _progressAt = start, _brakeStart;
    private float _progress;
    private (float, float) _carry;

    public Status State { get; private set; } = Status.Moving;
    public float Travelled { get; private set; }

    /// <summary>Starts to brake, before the whole distance is done.</summary>
    public void Stop(double now)
    {
        if (State == Status.Moving) (State, _brakeStart, _carry) = (Status.Braking, now, default);
    }

    public (float Forward, float Left) Step(double now, Vec3 position, Vec3 velocity, float viewYaw)
    {
        if (State is Status.Done or Status.Stuck) return (0, 0);

        var rad = worldYaw * MathF.PI / 180f;
        var (dx, dy) = (MathF.Cos(rad), MathF.Sin(rad));
        var moved = position - from;
        Travelled = moved.X * dx + moved.Y * dy;
        var drift = moved.Y * dx - moved.X * dy;
        var speed = velocity.X * dx + velocity.Y * dy;

        if (State == Status.Moving)
        {
            // It may start while the bot still moves the other way.
            if (Travelled > _progress + 1f || speed < -StoppedSpeed) (_progress, _progressAt) = (Travelled, now);
            if (now - _progressAt > StuckAfter) { State = Status.Stuck; return (0, 0); }
            if (Travelled + speed * BrakeLead < distance)
                return AimMath.KeysToward(worldYaw - Math.Clamp(drift * 5f, -45f, 45f), viewYaw, ref _carry);
            Stop(now);
        }

        if (velocity.FlatLength <= StoppedSpeed || now - _brakeStart > BrakeTimeout) { State = Status.Done; return (0, 0); }
        return AimMath.KeysToward(MathF.Atan2(-velocity.Y, -velocity.X) * 180f / MathF.PI, viewYaw, ref _carry);
    }
}
