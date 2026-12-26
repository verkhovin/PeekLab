using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>Angles in degrees. Positive pitch looks down.</summary>
public static class AimMath
{
    public static float NormalizeYaw(float yaw)
    {
        yaw %= 360f;
        if (yaw >= 180f) yaw -= 360f;
        if (yaw < -180f) yaw += 360f;
        return yaw;
    }

    public static (float Pitch, float Yaw) AnglesTo(Vec3 from, Vec3 to)
    {
        const float deg = 180f / MathF.PI;
        var d = to - from;
        return (-MathF.Atan2(d.Z, d.FlatLength) * deg, MathF.Atan2(d.Y, d.X) * deg);
    }

    /// <summary>
    /// The movement keys closest to a world direction, as forward and left input of -1, 0 or 1.
    /// CS2 only moves in the 8 keyboard directions, relative to the view.
    /// </summary>
    /// <summary>The angle between two view directions, in degrees.</summary>
    public static float Between((float Pitch, float Yaw) a, (float Pitch, float Yaw) b)
    {
        const double rad = Math.PI / 180;
        var cos = Math.Sin(a.Pitch * rad) * Math.Sin(b.Pitch * rad) + Math.Cos(a.Pitch * rad) * Math.Cos(b.Pitch * rad) * Math.Cos((a.Yaw - b.Yaw) * rad);
        return (float)(Math.Acos(Math.Clamp(cos, -1, 1)) / rad);
    }

    public static (float Forward, float Left) KeysToward(float worldYaw, float viewYaw)
    {
        var rel = MathF.Round(NormalizeYaw(worldYaw - viewYaw) / 45f) * 45f * MathF.PI / 180f;
        return (Key(MathF.Cos(rel)), Key(MathF.Sin(rel)));
        static float Key(float v) => MathF.Abs(v) < 0.1f ? 0f : MathF.Sign(v);
    }

    /// <summary>One step of an eased turn: fast when far away, slow when close, never past the target.</summary>
    public static (float Pitch, float Yaw, float Error) TurnStep(
        float pitch, float yaw, float targetPitch, float targetYaw, float dt)
    {
        const float gain = 12f, minSpeed = 20f, maxSpeed = 500f;
        var dp = targetPitch - pitch;
        var dy = NormalizeYaw(targetYaw - yaw);
        var error = MathF.Sqrt(dp * dp + dy * dy);
        if (error < 0.0001f) return (targetPitch, NormalizeYaw(targetYaw), 0f);
        var step = MathF.Min(Math.Clamp(error * gain, minSpeed, maxSpeed) * dt, error);
        var k = step / error;
        return (pitch + dp * k, NormalizeYaw(yaw + dy * k), error - step);
    }
}
