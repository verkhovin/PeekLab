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

    /// <summary>The angle between two view directions, in degrees.</summary>
    public static float Between((float Pitch, float Yaw) a, (float Pitch, float Yaw) b)
    {
        const double rad = Math.PI / 180;
        var cos = Math.Sin(a.Pitch * rad) * Math.Sin(b.Pitch * rad) + Math.Cos(a.Pitch * rad) * Math.Cos(b.Pitch * rad) * Math.Cos((a.Yaw - b.Yaw) * rad);
        return (float)(Math.Acos(Math.Clamp(cos, -1, 1)) / rad);
    }

    /// <summary>
    /// Keys for a direction between two of the 8. They change from tick to tick, and what one tick is off, the next ones make up for.
    /// Speed changes slowly, so the path is straight, whatever the view does.
    /// </summary>
    /// <param name="carry">What is still missing. Keep it between calls and start with zero.</param>
    public static (float Forward, float Left) KeysToward(float worldYaw, float viewYaw, ref (float X, float Y) carry)
    {
        const float rad = MathF.PI / 180f;
        var (sin, cos) = MathF.SinCos(worldYaw * rad);
        var want = (X: cos + carry.X, Y: sin + carry.Y);
        var keys = KeysToward(MathF.Atan2(want.Y, want.X) / rad, viewYaw);
        var (gotY, gotX) = MathF.SinCos(viewYaw * rad + MathF.Atan2(keys.Left, keys.Forward));
        carry = (Math.Clamp(want.X - gotX, -1, 1), Math.Clamp(want.Y - gotY, -1, 1));
        return keys;
    }

    /// <summary>
    /// The movement keys closest to a world direction, as forward and left input of -1, 0 or 1.
    /// CS2 only moves in the 8 keyboard directions, relative to the view.
    /// </summary>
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
