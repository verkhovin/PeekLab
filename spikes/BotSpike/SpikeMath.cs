namespace PeekLab.Spikes;

/// <summary>Game-free math, so it can be unit tested.</summary>
public static class SpikeMath
{
    public static float NormalizeYaw(float yaw)
    {
        yaw %= 360f;
        if (yaw >= 180f) yaw -= 360f;
        if (yaw < -180f) yaw += 360f;
        return yaw;
    }

    /// <summary>Movement input is relative to the view. Converts a world direction to forward/left input.</summary>
    public static (float Forward, float Left) MoveInput(float worldYaw, float viewYaw)
    {
        var rel = NormalizeYaw(worldYaw - viewYaw) * MathF.PI / 180f;
        return (Snap(MathF.Cos(rel)), Snap(MathF.Sin(rel)));

        // BotController holds W/A/S/D for any non-zero value, so drop rounding noise.
        static float Snap(float v) => MathF.Abs(v) < 0.05f ? 0f : v;
    }

    /// <summary>Source angles: positive pitch looks down.</summary>
    public static (float Pitch, float Yaw) AnglesTo(float dx, float dy, float dz)
    {
        const float deg = 180f / MathF.PI;
        return (-MathF.Atan2(dz, MathF.Sqrt(dx * dx + dy * dy)) * deg, MathF.Atan2(dy, dx) * deg);
    }

    /// <summary>One step of an eased turn: fast when far away, slow when close, never past the target.</summary>
    public static (float Pitch, float Yaw, float ErrorDeg) TurnStep(
        float pitch, float yaw, float targetPitch, float targetYaw, float dt,
        float gain = 12f, float minSpeed = 20f, float maxSpeed = 500f)
    {
        var dp = targetPitch - pitch;
        var dy = NormalizeYaw(targetYaw - yaw);
        var error = MathF.Sqrt(dp * dp + dy * dy);
        if (error < 0.0001f) return (targetPitch, NormalizeYaw(targetYaw), 0f);
        var step = MathF.Min(Math.Clamp(error * gain, minSpeed, maxSpeed) * dt, error);
        var k = step / error;
        return (pitch + dp * k, NormalizeYaw(yaw + dy * k), error - step);
    }
}
