using PeekLab.Spikes;
using Xunit;

public class SpikeMathTests
{
    [Theory]
    [InlineData(90, 0, 0, 1)]     // left of the view
    [InlineData(-90, 0, 0, -1)]   // right
    [InlineData(0, 0, 1, 0)]      // ahead
    [InlineData(180, 0, -1, 0)]   // behind
    [InlineData(-170, 100, 0, 1)] // across the 180 degree wrap
    [InlineData(30, 0, 1, 1)]     // snaps to the diagonal
    [InlineData(150, 0, -1, 1)]
    [InlineData(10, 0, 1, 0)]     // snaps to straight ahead
    public void KeysToward_picks_the_closest_keys(float world, float view, float forward, float left) =>
        Assert.Equal((forward, left), SpikeMath.KeysToward(world, view));

    [Fact]
    public void AnglesTo_uses_source_pitch()
    {
        Assert.Equal((-45f, 0f), SpikeMath.AnglesTo(10, 0, 10)); // up is negative
        Assert.Equal((0f, 90f), SpikeMath.AnglesTo(0, 10, 0));
    }

    [Fact]
    public void Turn_is_gradual_takes_the_short_way_and_arrives()
    {
        float pitch = 0, yaw = 170, error = float.MaxValue;
        var ticks = 0;
        while (error > 0.25f && ticks < 64)
        {
            var before = yaw;
            float next;
            (pitch, yaw, next) = SpikeMath.TurnStep(pitch, yaw, 5, -170, 1 / 64f);
            Assert.True(next < error);
            Assert.True(MathF.Abs(SpikeMath.NormalizeYaw(yaw - before)) <= 500 / 64f + 0.01f);
            error = next;
            ticks++;
        }
        Assert.InRange(ticks, 5, 40);
    }
}
