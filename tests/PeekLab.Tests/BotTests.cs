using PeekLab.Api;
using PeekLab.Domain;
using Xunit;

namespace PeekLab.Tests;

public class BotTests
{
    private const float Dt = 1 / 64f;

    /// <summary>A bot in a world with CS2-like ground movement: 8 directions, 215 u/s, acceleration and friction.</summary>
    private sealed class World
    {
        public readonly BotBrain Brain;
        public readonly List<double> Shots = [];
        public readonly List<int> Sightings = [];
        public readonly List<string> Warnings = [];
        public double Now;
        public Vec3 Position, Velocity, Player = new(600, 0, 0);
        public bool Visible, Blocked, MaySwing = true, MayJiggle = true;
        /// <summary>When set, the player is only in view while the bot is this far from its spot.</summary>
        public float? VisibleFrom;
        public int Resets;
        public BotOutput Last;
        public double Farthest;
        public readonly List<(double At, bool Crouch, float Speed, double Away)> ShotsAt = [];
        /// <summary>When set, there is no room for a side step.</summary>
        public bool Walls;
        /// <summary>When set, a crouching bot does not see over its cover.</summary>
        public bool LowCover;

        public World(ModeSettings settings, SwingData? swing = null, float yaw = 0, bool waits = false, bool onCall = false)
        {
            var spot = new BotSpot("a", default, yaw, Stance.Stand, swing, 0);
            Brain = new(new(spot, swing is not null), default, settings, new SeededRandom(7), 0, waits, onCall, (_, to) => !Walls || Math.Abs(to.Y) < 1,
                (from, _) => VisibleFrom is { } d ? from.FlatLength > d : Visible);
            Brain.Spotted += Sightings.Add;
            Brain.Warning += Warnings.Add;
        }

        public void Run(double seconds, Func<bool>? until = null)
        {
            for (var end = Now + seconds; Now < end && until?.Invoke() != true;)
            {
                if (VisibleFrom is { } d) Visible = Position.FlatLength > d;
                if (LowCover) Visible = !Last.Crouch;
                var head = new Vec3(Player.X, Player.Y, 64);
                Last = Brain.Tick(new(Now, Dt, Visible, Visible, new(Position.X, Position.Y, 64), head, head, Position, Velocity, MaySwing, MayJiggle));
                if (Last.Fire) { Shots.Add(Now); ShotsAt.Add((Now, Last.Crouch, Velocity.FlatLength, Position.FlatLength)); }
                if (Last.ResetToSpot) { Resets++; Position = default; Velocity = default; }
                Move();
                Now += Dt;
            }
        }

        private void Move()
        {
            var speed = Velocity.FlatLength;
            var keep = speed < 0.1f ? 0 : Math.Max(0, speed - Math.Max(speed, 80) * 5.2f * Dt) / speed;
            var (vx, vy) = (Velocity.X * keep, Velocity.Y * keep);
            if ((Last.Forward, Last.Left) != (0, 0))
            {
                var dir = Last.Yaw * MathF.PI / 180 + MathF.Atan2(Last.Left, Last.Forward);
                var (dx, dy) = (MathF.Cos(dir), MathF.Sin(dir));
                var add = Math.Clamp((Last.Crouch ? 73 : 215) - (vx * dx + vy * dy), 0, 5.5f * 215 * Dt);
                (vx, vy) = (vx + dx * add, vy + dy * add);
            }
            Velocity = Blocked ? default : new(vx, vy, 0);
            Position = new(Position.X + Velocity.X * Dt, Position.Y + Velocity.Y * Dt, 0);
            Farthest = Math.Max(Farthest, Position.FlatLength);
        }
    }

    private static readonly ModeSettings Exact = new()
    {
        ReactionMs = 450, RepeekReactionMs = 250, ReactionSpreadMs = 0, AimErrorDeg = 0, TrackingDelayMs = 0, SwingMinMs = 100, SwingMaxMs = 100, QuickMinMs = 50, QuickMaxMs = 50, CrouchChance = 0, BurstChance = 0, DodgeChance = 0,
        QuickChance = 0, StrafeChance = 0, FarSwingChance = 0,
    };
    private static SwingData Swing(SwingStyle style, params Side[] sides) => new(sides, [style], 200, 400, 96);

    [Fact]
    public void Static_bot_waits_for_the_player_and_then_for_its_reaction()
    {
        var w = new World(Exact);
        w.Run(2);
        Assert.Equal(BotState.Holding, w.Brain.State);
        Assert.Empty(w.Shots);
        w.Visible = true;
        w.Run(1);
        Assert.Equal(BotState.Fighting, w.Brain.State);
        Assert.InRange(w.Shots[0] - 2, 0.45, 0.45 + 2 * Dt);
        Assert.InRange(w.Shots[1] - w.Shots[0], 0.4, 0.4 + 2 * Dt);
    }

    [Fact]
    public void Hiding_cancels_the_shot_and_the_second_sighting_is_faster()
    {
        var w = new World(Exact) { Visible = true };
        w.Run(0.4);
        w.Visible = false;
        w.Run(1);
        Assert.Empty(w.Shots);
        Assert.Equal(BotState.Holding, w.Brain.State);
        var again = w.Now;
        w.Visible = true;
        w.Run(0.5);
        Assert.Equal([1, 2], w.Sightings);
        Assert.InRange(w.Shots[0] - again, 0.25, 0.25 + 2 * Dt);
    }

    [Fact]
    public void A_short_flicker_is_the_same_sighting_but_restarts_the_reaction()
    {
        var w = new World(Exact) { Visible = true };
        w.Run(0.4);
        w.Visible = false;
        w.Run(0.1);
        var again = w.Now;
        w.Visible = true;
        w.Run(0.6);
        Assert.Equal([1], w.Sightings);
        Assert.InRange(w.Shots[0] - again, 0.45, 0.45 + 2 * Dt);
    }

    [Fact]
    public void Reaction_spread_stays_in_its_range()
    {
        var settings = Exact with { ReactionSpreadMs = 60, RepeekReactionMs = 450 };
        var w = new World(settings);
        var times = new List<double>();
        for (var i = 0; i < 100; i++)
        {
            w.Visible = false; w.Run(0.3); w.Shots.Clear();
            var seen = w.Now;
            w.Visible = true; w.Run(1, () => w.Shots.Count > 0);
            times.Add(w.Shots[0] - seen);
        }
        Assert.InRange(times.Min(), 0.39, 0.41);
        Assert.InRange(times.Max(), 0.49, 0.51 + 2 * Dt);
    }

    [Fact]
    public void Turns_over_several_ticks()
    {
        var w = new World(Exact, yaw: 40) { Visible = true };
        float last = 40, biggest = 0;
        for (var i = 0; i < 64; i++)
        {
            w.Run(Dt / 2);
            biggest = Math.Max(biggest, Math.Abs(last - w.Last.Yaw));
            last = w.Last.Yaw;
        }
        Assert.InRange(last, -0.1f, 0.1f);
        Assert.InRange(biggest, 1, 10);
    }

    [Fact]
    public void Keeps_shooting_at_a_strafing_player()
    {
        var w = new World(Exact with { ShotIntervalMs = 200 }) { Visible = true, Player = new(300, -150, 0) };
        for (var i = 0; i < 90; i++) { w.Player = new(300, w.Player.Y + 215 * Dt, 0); w.Run(Dt / 2); }
        Assert.InRange(w.Shots.Count, 4, 6);
    }

    /// <summary>How far the aim is from the player, in units, while the player strafes and then does something else.</summary>
    private static (float Strafing, float After) Miss(int delayMs, float speedAfter)
    {
        var w = new World(Exact with { TrackingDelayMs = delayMs }) { Visible = true, Player = new(600, -200, 0) };
        float Off() => MathF.Abs(MathF.Tan(w.Last.Yaw * MathF.PI / 180) * 600 - w.Player.Y);
        var (strafing, after) = (0f, 0f);
        for (var i = 0; i < 110; i++)
        {
            w.Player = w.Player with { Y = w.Player.Y + (i < 90 ? 215 : speedAfter) * Dt };
            w.Run(Dt / 2);
            if (i is >= 75 and < 90) strafing = Math.Max(strafing, Off());
            if (i >= 90) after = Math.Max(after, Off());
        }
        return (strafing, after);
    }

    [Fact]
    public void A_delay_lets_the_player_shake_off_the_aim()
    {
        var (perfect, easy, hard) = (Miss(0, -215), Miss(250, -215), Miss(40, -215));
        Assert.True(perfect.Strafing < 4 && perfect.After < 4, $"{perfect}");
        // An even strafe is followed closely, but not exactly. Half a body is 16 units.
        Assert.InRange(easy.Strafing, 6, 16);
        Assert.True(hard.Strafing < easy.Strafing);
        // Turning around throws the aim off the body, and more so with a longer delay.
        Assert.True(easy.After > 60, $"{easy}");
        Assert.True(hard.After < easy.After / 3, $"{hard}");
        Assert.True(Miss(160, 0).After > 16);
    }

    [Fact]
    public void Aim_error_is_used_and_limited()
    {
        var w = new World(Exact with { AimErrorDeg = 2, ShotIntervalMs = 200 }) { Visible = true };
        var errors = new List<float>();
        for (var i = 0; i < 1500; i++) { w.Run(Dt / 2); if (w.Last.Fire) errors.Add(MathF.Sqrt(w.Last.Yaw * w.Last.Yaw + w.Last.Pitch * w.Last.Pitch)); }
        Assert.InRange(errors.Max(), 1.2f, 2.3f);
        Assert.True(errors.Count > 50);
    }

    [Fact]
    public void A_bot_knows_whether_it_was_found_before_its_swing()
    {
        var found = new World(Exact, Swing(SwingStyle.Wide, Side.Left), waits: true, onCall: true) { Visible = true };
        found.Run(1);
        Assert.Equal((BotState.Fighting, true), (found.Brain.State, found.Brain.WasFound));

        // Seen for the first time in its swing, and again when it is back in cover.
        var swung = new World(Exact, Swing(SwingStyle.Wide, Side.Left));
        swung.Run(3, () => swung.Brain.State == BotState.Fighting);
        swung.Run(4, () => swung.Brain.State == BotState.Hidden);
        swung.Visible = true;
        swung.Run(1);
        Assert.False(swung.Brain.WasFound);
    }

    [Theory]
    [InlineData(Side.Left, 0f)]
    [InlineData(Side.Right, 0f)]
    [InlineData(Side.Left, 37f)]
    public void Wide_swing_stops_fights_hides_and_swings_again(Side side, float yaw)
    {
        var w = new World(Exact, Swing(SwingStyle.Wide, side), yaw);
        w.Run(3, () => w.Brain.State == BotState.Fighting);
        Assert.Equal(BotState.Fighting, w.Brain.State);
        Assert.InRange(w.Velocity.FlatLength, 0, 20);
        Assert.InRange(w.Position.FlatLength, 40, 110);
        var angle = MathF.Atan2(w.Position.Y, w.Position.X) * 180 / MathF.PI - yaw;
        Assert.InRange(AimMath.NormalizeYaw(angle) * (side == Side.Left ? 1 : -1), 80, 100);

        w.Visible = true;
        w.Run(1);
        Assert.NotEmpty(w.Shots);
        w.Visible = false;
        w.Run(4, () => w.Brain.State == BotState.Hidden);
        Assert.Equal(BotState.Hidden, w.Brain.State);
        Assert.InRange(w.Position.FlatLength, 0, 12);
        w.Run(2, () => w.Brain.State == BotState.Swinging);
        Assert.Equal(BotState.Swinging, w.Brain.State);
        Assert.Empty(w.Warnings);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(60)]
    [InlineData(120)]
    public void Wide_swing_goes_to_the_corner_and_stops_soon_after_it(float corner)
    {
        var w = new World(Exact, Swing(SwingStyle.Wide, Side.Left) with { MaxDistance = 300 }) { VisibleFrom = corner };
        w.Run(3, () => w.Brain.State == BotState.Fighting);
        // 100 ms at most 215 units per second, and then the brakes.
        Assert.InRange(w.Position.FlatLength, corner + 5, corner + 50);
        w.Run(1);
        Assert.NotEmpty(w.Shots);
    }

    [Theory]
    [InlineData("ak47", 2, 4)]
    [InlineData("awp", 1, 1)]
    public void Quick_peek_shoots_a_few_bullets_and_hides(string weapon, int least, int most)
    {
        var w = new World(Exact with { BotWeapon = weapon }, Swing(SwingStyle.Quick, Side.Left) with { MaxDistance = 200 }) { VisibleFrom = 80 };
        for (var i = 0; i < 10; i++)
        {
            w.Shots.Clear();
            w.Run(3, () => w.Brain.State == BotState.Swinging);
            w.Run(3, () => w.Brain.State == BotState.Hidden);
            Assert.Equal(BotState.Hidden, w.Brain.State);
            Assert.InRange(w.Shots.Count, least, most);
        }
        Assert.InRange(w.Farthest, 85, 125);
        Assert.All(w.ShotsAt, s => Assert.False(s.Crouch));
        Assert.Empty(w.Warnings);
    }

    [Fact]
    public void Quick_peek_shoots_before_its_reaction_ends_but_never_blindly()
    {
        var w = new World(Exact with { ReactionMs = 600 }, Swing(SwingStyle.Quick, Side.Left)) { VisibleFrom = 20 };
        w.Run(3, () => w.Shots.Count > 0);
        Assert.InRange(w.Shots[0] - w.Brain.SeesSince, 0.6 * 0.35, 0.6 * 0.6 + 2 * Dt);

        // The player is not there.
        w = new World(Exact, Swing(SwingStyle.Quick, Side.Left));
        w.Run(5);
        Assert.Empty(w.Shots);
        Assert.True(w.Farthest > 60);
        Assert.Empty(w.Warnings);
    }

    [Fact]
    public void Slide_turns_around_without_a_stop_and_crouches_only_at_speed()
    {
        var w = new World(Exact with { SwingMinMs = 250, SwingMaxMs = 250 }, Swing(SwingStyle.Slide, Side.Left) with { MaxDistance = 75 }) { VisibleFrom = 20 };
        for (var i = 0; i < 10; i++)
        {
            w.ShotsAt.Clear();
            w.Run(3, () => w.Brain.State == BotState.Swinging);
            // From full speed in one direction to the other, standing.
            var (slow, crouchSpeed, crouchAt) = (0, 0f, 0f);
            w.Run(3, () =>
            {
                if (w.Brain.IsSliding && !w.Last.Crouch && w.Velocity.FlatLength < 15) slow++;
                if (w.Last.Crouch && crouchSpeed == 0) (crouchSpeed, crouchAt) = (-w.Velocity.Y, w.Position.FlatLength);
                return w.Brain.State == BotState.Hidden;
            });
            Assert.InRange(slow, 0, 3);
            Assert.InRange(crouchSpeed, 80, 160);
            Assert.True(crouchAt > 35, $"{crouchAt}");
            Assert.Contains(w.ShotsAt, s => s.Crouch);
            Assert.True(w.ShotsAt.Count >= 3, $"{w.ShotsAt.Count} shots");
            Assert.InRange(w.Position.FlatLength, 0, 12);
        }
        Assert.Equal(0, w.Resets);
        Assert.Empty(w.Warnings);
    }

    [Theory]
    [InlineData(SwingStyle.Wide)]
    [InlineData(SwingStyle.Jiggle)]
    [InlineData(SwingStyle.Slide)]
    [InlineData(SwingStyle.Strafe)]
    [InlineData(SwingStyle.Quick)]
    public void Never_shoots_on_the_run(SwingStyle style)
    {
        // It wants to shoot from the first moment, so only its speed holds it back.
        var w = new World(Exact with { ReactionMs = 0, RepeekReactionMs = 0, SwingMinMs = 50, SwingMaxMs = 400, BurstChance = 1, DodgeChance = 0.5f, CrouchChance = 0.4f }, Swing(style, Side.Left)) { VisibleFrom = 20 };
        w.Run(60);
        Assert.True(w.ShotsAt.Count > 20, $"{w.ShotsAt.Count} shots");
        Assert.All(w.ShotsAt, s => Assert.InRange(s.Speed, 0, s.Crouch ? 75 : 60));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(80)]
    [InlineData(150)]
    public void Jiggle_shows_half_the_body_for_a_moment_and_then_peeks_for_real(float corner)
    {
        // When the bot sees the player, half of its body is out. The other half is 16 units.
        var w = new World(Exact with { JiggleChance = 1 }, Swing(SwingStyle.Jiggle, Side.Left) with { Styles = [SwingStyle.Jiggle, SwingStyle.Wide], MaxDistance = 240 }, onCall: true);
        var counts = new List<int>();
        var (quiet, loud) = (0, 0);
        for (var i = 0; i < 60; i++)
        {
            w.VisibleFrom = corner;
            w.Run(1, () => w.Brain.IsReady);
            w.Brain.Activate(w.Now, 0);
            w.Run(1, () => w.Brain.State == BotState.Swinging);
            var (looks, was, since, far, shots) = (0, false, 0.0, 0f, 0);
            w.Run(8, () =>
            {
                if (w.Brain.Style != SwingStyle.Jiggle) return true;
                var isOut = w.Position.FlatLength > corner - 12;
                if (isOut && !was) (since, far, shots) = (w.Now, 0, w.Shots.Count);
                far = Math.Max(far, w.Position.FlatLength);
                if (!isOut && was)
                {
                    looks++;
                    shots = w.Shots.Count - shots;
                    Assert.InRange(shots, 0, looks == 1 ? 0 : 2);
                    Assert.InRange(far, corner - 12, corner + (shots > 0 ? 24 : 14));
                    // A look that wanted to shoot, but hid again first, is one of the longer quiet ones.
                    Assert.InRange(w.Now - since, 0.05, shots > 0 ? 0.75 : 0.5);
                    if (shots > 0) loud++; else quiet++;
                }
                was = isOut;
                return false;
            });
            counts.Add(looks);
            w.Run(3, () => w.Brain.State == BotState.Fighting);
            Assert.Equal((BotState.Fighting, SwingStyle.Wide), (w.Brain.State, w.Brain.Style));
            w.VisibleFrom = 1000;
            w.Run(8, () => w.Brain.IsReady);
            Assert.True(w.Brain.IsReady);
        }
        Assert.Equal([1, 2, 3], counts.Distinct().Order());
        // About 70% of the looks after the first one, which is always quiet.
        Assert.InRange(loud, quiet / 4, quiet);
        Assert.Empty(w.Warnings);
    }

    [Fact]
    public void Share_of_jiggles_does_not_grow_when_other_styles_are_left_out()
    {
        int Jiggles(bool may)
        {
            var spot = Swing(SwingStyle.Wide, Side.Left) with { Styles = [SwingStyle.Wide, SwingStyle.Jiggle], MinDelayMs = 0, MaxDelayMs = 0 };
            var w = new World(Exact with { JiggleChance = 0.1f }, spot) { MayJiggle = may };
            var n = 0;
            for (var i = 0; i < 400; i++)
            {
                w.Run(5, () => w.Brain.State == BotState.Swinging);
                if (w.Brain.IsJiggling) n++;
                w.Run(12, () => w.Brain.State == BotState.Hidden);
            }
            return n;
        }
        Assert.InRange(Jiggles(true), 20, 62);
        Assert.Equal(0, Jiggles(false));
    }

    [Fact]
    public void Real_peek_after_a_jiggle_mostly_reacts_faster_but_not_at_once()
    {
        var settings = Exact with { ReactionMs = 600, RepeekReactionMs = 400, JiggleChance = 1 };
        var reactions = new List<double>();
        var w = new World(settings, Swing(SwingStyle.Jiggle, Side.Left) with { Styles = [SwingStyle.Jiggle, SwingStyle.Wide], MaxDistance = 240 }, onCall: true);
        for (var i = 0; i < 60; i++)
        {
            w.VisibleFrom = 80;
            w.Brain.Activate(w.Now, 0);
            w.Run(1, () => w.Brain.IsJiggling);
            w.Run(8, () => w.Brain.IsOut && !w.Brain.IsJiggling && w.Brain.SeesPlayer);
            reactions.Add(w.Brain.ReactsAt!.Value - w.Brain.SeesSince);
            w.VisibleFrom = 1000;
            w.Run(10, () => w.Brain.IsReady);
            w.Run(6);
        }
        Assert.All(reactions, r => Assert.InRange(r, 0.19, 0.61));
        Assert.InRange(reactions.Count(r => r < 0.35), 32, 57);
    }

    [Fact]
    public void Jiggle_that_meets_nobody_goes_home()
    {
        var w = new World(Exact, Swing(SwingStyle.Jiggle, Side.Left));
        w.Run(3, () => w.Brain.State == BotState.Swinging);
        w.Run(3, () => w.Brain.State == BotState.Hidden);
        Assert.Equal(BotState.Hidden, w.Brain.State);
        Assert.Empty(w.Shots);
        Assert.Empty(w.Warnings);
    }

    [Fact]
    public void Slide_can_go_on_into_the_open_and_shoots_while_it_glides()
    {
        // The corner is too far away to slide back.
        var w = new World(Exact with { ReactionMs = 300 }, Swing(SwingStyle.Slide, Side.Left) with { MaxDistance = 320 }) { VisibleFrom = 120 };
        w.Run(4, () => w.Brain.IsSliding);
        var from = w.Position.FlatLength;
        w.Run(3, () => w.Brain.State == BotState.Fighting);
        Assert.InRange(w.Position.FlatLength - from, 40, 130);
        Assert.True(w.ShotsAt.Count >= 2, $"{w.ShotsAt.Count} shots");
        Assert.All(w.ShotsAt, s => Assert.True(s.Crouch));
        Assert.Contains(w.ShotsAt, s => s.Speed > 40);
        Assert.Empty(w.Warnings);
    }

    [Fact]
    public void Slide_goes_both_ways_when_there_is_room()
    {
        var w = new World(Exact, Swing(SwingStyle.Slide, Side.Left) with { MaxDistance = 200 }) { VisibleFrom = 40 };
        var (back, on) = (0, 0);
        for (var i = 0; i < 30; i++)
        {
            w.VisibleFrom = 40;
            w.Run(4, () => w.Brain.IsSliding);
            if (w.Brain.State == BotState.Swinging) on++; else back++;
            w.VisibleFrom = 1000;
            w.Run(8, () => w.Brain.State == BotState.Hidden);
        }
        Assert.InRange(back, 6, 24);
        Assert.InRange(on, 6, 24);
        Assert.Empty(w.Warnings);
    }

    [Fact]
    public void Strafing_bot_goes_in_and_out_of_cover_and_shoots_in_between()
    {
        var w = new World(Exact with { BurstChance = 1 }, Swing(SwingStyle.Strafe, Side.Left) with { MaxDistance = 170 }) { VisibleFrom = 80 };
        var (turns, side) = (0, 0);
        w.Run(3, () => w.Brain.State == BotState.Fighting);
        w.Run(10, () =>
        {
            var now = w.Velocity.Y > 60 ? 1 : w.Velocity.Y < -60 ? -1 : side;
            if (now != side) turns++;
            side = now;
            return false;
        });
        Assert.InRange(turns, 3, 7);
        Assert.InRange(w.Farthest, 100, 180);
        Assert.True(w.Shots.Count > 6, $"{w.Shots.Count} shots");
        w.VisibleFrom = 1000;
        w.Run(8, () => w.Brain.State == BotState.Hidden);
        Assert.InRange(w.Position.FlatLength, 0, 12);
        Assert.Empty(w.Warnings);
    }

    [Fact]
    public void Some_wide_swings_go_much_further()
    {
        var w = new World(Exact with { FarSwingChance = 1 }, Swing(SwingStyle.Wide, Side.Left) with { MaxDistance = 300 }) { VisibleFrom = 40 };
        w.Run(4, () => w.Brain.State == BotState.Fighting);
        Assert.InRange(w.Position.FlatLength, 120, 270);
        w.Run(1);
        Assert.NotEmpty(w.Shots);
    }

    /// <summary>What a bot does in 300 swings out of the mix.</summary>
    private static Dictionary<SwingStyle, int> Mixed(float corner, float farthest)
    {
        var d = new ModeSettings();
        var w = new World(d, Swing(SwingStyle.Wide, Side.Left) with { Styles = SwingData.Mix, MinDelayMs = 0, MaxDelayMs = 0, MaxDistance = farthest }) { VisibleFrom = corner };
        var seen = new Dictionary<SwingStyle, int>();
        for (var i = 0; i < 300; i++)
        {
            w.VisibleFrom = corner;
            w.Run(5, () => w.Brain.State == BotState.Swinging);
            w.Run(5, () => w.Brain.State is BotState.Fighting or BotState.Returning);
            seen[w.Brain.Style] = seen.GetValueOrDefault(w.Brain.Style) + 1;
            w.VisibleFrom = 1000;
            w.Run(12, () => w.Brain.State == BotState.Hidden);
        }
        Assert.Empty(w.Warnings);
        return seen;
    }

    [Fact]
    public void Mix_uses_everything_that_fits_the_corner()
    {
        var near = Mixed(40, 130);
        Assert.Equal(SwingData.Mix.Order(), near.Keys.Order());
        Assert.All(near.Values, n => Assert.InRange(n, 5, 180));

        Assert.Equal([SwingStyle.Wide, SwingStyle.Jiggle, SwingStyle.Slide, SwingStyle.Strafe], Mixed(150, 240).Keys.Order());
        Assert.Equal([SwingStyle.Wide, SwingStyle.Jiggle, SwingStyle.Strafe], Mixed(150, 190).Keys.Order());
    }

    [Fact]
    public void Slide_can_shoot_before_it_crouches()
    {
        var w = new World(Exact with { ReactionMs = 300 }, Swing(SwingStyle.Slide, Side.Left)) { VisibleFrom = 20 };
        w.Run(3, () => w.Shots.Count > 0);
        Assert.False(w.ShotsAt[0].Crouch);
    }

    [Theory]
    [InlineData(400, 4, 8)]
    [InlineData(1000, 3, 5)]
    [InlineData(2000, 1, 3)]
    public void Slide_shoots_in_bursts_that_are_shorter_far_away(float distance, int least, int most)
    {
        var w = new World(Exact with { SwingMinMs = 350, SwingMaxMs = 350 }, Swing(SwingStyle.Slide, Side.Left) with { MaxDistance = 300 }) { VisibleFrom = 5, Player = new(distance, 0, 0) };
        w.Run(40);
        var bursts = new List<int>();
        for (var i = 0; i < w.Shots.Count; i++)
        {
            if (i == 0 || w.Shots[i] - w.Shots[i - 1] > 0.2) bursts.Add(0);
            bursts[^1]++;
        }
        // The way back into cover may cut a burst short, but never makes it longer.
        Assert.InRange(bursts.Max(), least, most);
        Assert.True(bursts.Count > 5);
    }

    private static List<int> Bursts(World w)
    {
        var bursts = new List<int>();
        for (var i = 0; i < w.Shots.Count; i++)
        {
            if (i == 0 || w.Shots[i] - w.Shots[i - 1] > 0.2) bursts.Add(0);
            bursts[^1]++;
        }
        return bursts;
    }

    [Theory]
    [InlineData("ak47", 1f, 400, 4, 8)]
    [InlineData("ak47", 1f, 2000, 1, 3)]
    [InlineData("ak47", 0f, 400, 1, 1)]
    [InlineData("deagle", 1f, 400, 1, 1)]
    public void Standing_bot_shoots_in_bursts_with_an_automatic_weapon(string weapon, float chance, float distance, int least, int most)
    {
        var w = new World(Exact with { BurstChance = chance, BotWeapon = weapon }) { Visible = true, Player = new(distance, 0, 0) };
        w.Run(20);
        var bursts = Bursts(w);
        Assert.True(bursts.Count > 15);
        // The end of the test may cut the last one.
        Assert.All(bursts.SkipLast(1), b => Assert.InRange(b, least, most));
        Assert.InRange(bursts.Max(), most - 1, most);
    }

    [Fact]
    public void Standing_bot_steps_aside_between_bursts_and_goes_back_to_its_place()
    {
        var w = new World(Exact with { BurstChance = 1, DodgeChance = 1 }) { Visible = true };
        var moved = 0f;
        var last = w.Position;
        w.Run(15, () => { moved += (w.Position - last).FlatLength; last = w.Position; return false; });
        Assert.True(moved > 200, $"{moved}");
        // Up to 48 units, and a little more to stop.
        Assert.InRange(w.Farthest, 24, 60);
        // It moves across the view of the player, and never shoots on the run.
        Assert.InRange(w.Position.X, -25, 25);
        Assert.All(w.ShotsAt, s => Assert.InRange(s.Speed, 0, 60));
        w.Visible = false;
        w.Run(3);
        Assert.Equal(BotState.Holding, w.Brain.State);
        Assert.InRange(w.Position.FlatLength, 0, 14);
        Assert.False(w.Brain.IsOut);
        Assert.Empty(w.Warnings);
    }

    [Fact]
    public void Bot_without_room_stays_where_it_is()
    {
        var w = new World(Exact with { BurstChance = 1, DodgeChance = 1 }) { Visible = true, Walls = true };
        w.Run(5);
        Assert.Equal(0, w.Farthest);
        Assert.True(w.Shots.Count > 10);
    }

    [Fact]
    public void Swinging_bot_steps_aside_and_still_finds_its_way_back()
    {
        var w = new World(Exact with { BurstChance = 1, DodgeChance = 1 }, Swing(SwingStyle.Wide, Side.Left) with { MaxDistance = 150 }) { VisibleFrom = 30 };
        w.Run(12);
        Assert.InRange(w.Farthest, 60, 170);
        w.VisibleFrom = 1000;
        w.Run(5, () => w.Brain.State == BotState.Hidden);
        Assert.InRange(w.Position.FlatLength, 0, 12);
        Assert.Empty(w.Warnings);
    }

    [Fact]
    public void Bot_crouches_and_stands_up_during_a_fight()
    {
        var w = new World(Exact with { BurstChance = 1, CrouchChance = 0.6f }) { Visible = true };
        var (changes, before) = (0, false);
        w.Run(20, () => { if (w.Last.Crouch != before) changes++; before = w.Last.Crouch; return false; });
        Assert.InRange(changes, 4, 30);
    }

    [Fact]
    public void Slide_runs_home_when_the_player_hides_first()
    {
        var w = new World(Exact, Swing(SwingStyle.Slide, Side.Left)) { VisibleFrom = 20 };
        w.Run(3, () => w.Brain.IsSliding);
        Assert.True(w.Brain.IsSliding);
        w.VisibleFrom = 1000;
        w.Run(3, () => { Assert.False(w.Last.Crouch); return w.Brain.State == BotState.Hidden; });
        Assert.Equal(BotState.Hidden, w.Brain.State);
        Assert.Empty(w.Shots);
    }

    [Fact]
    public void Slide_that_meets_nobody_is_a_normal_swing()
    {
        var w = new World(Exact, Swing(SwingStyle.Slide, Side.Left));
        w.Run(3, () => w.Brain.State == BotState.Fighting);
        Assert.Equal(BotState.Fighting, w.Brain.State);
        w.Visible = true;
        w.Run(1);
        Assert.Equal(BotState.Fighting, w.Brain.State);
        Assert.InRange(w.Shots[0] - w.Brain.SeesSince, 0.45, 0.45 + 2 * Dt);
    }

    [Theory]
    [InlineData(1f, 0f, false, true, false)]
    [InlineData(0f, 1f, false, false, true)]
    [InlineData(0f, 0f, true, false, false)]
    [InlineData(0.3f, 0.3f, true, true, true)]
    public void Chances_decide_between_the_styles(float quick, float slide, bool wides, bool quicks, bool slides)
    {
        var swing = Swing(SwingStyle.Wide, Side.Left) with { Styles = [SwingStyle.Wide, SwingStyle.Quick, SwingStyle.Slide], MinDelayMs = 0, MaxDelayMs = 0, MaxDistance = 75 };
        var w = new World(Exact with { JiggleChance = 0, QuickChance = quick, SlideChance = slide }, swing) { VisibleFrom = 20 };
        var (wide, peeked, slid) = (false, false, false);
        var before = BotState.Hidden;
        w.Run(60, () =>
        {
            var state = w.Brain.State;
            if (w.Brain.IsSliding) slid = true;
            // It goes back by itself, while the player is still in view.
            if (state == BotState.Returning && !w.Brain.IsSliding && before != state && w.VisibleFrom == 20) peeked = true;
            // The player hides from a wide swing, so that the bot goes back.
            if (state == BotState.Fighting && w.Now - w.Brain.SeesSince > 2) { wide = true; w.VisibleFrom = 1000; }
            if (state == BotState.Hidden) w.VisibleFrom = 20;
            before = state;
            return false;
        });
        Assert.Equal((wides, quicks, slides), (wide, peeked, slid));
    }

    [Theory]
    [InlineData(0f, false)]
    [InlineData(1f, true)]
    public void Standing_bot_may_crouch_after_its_first_shot(float chance, bool crouches)
    {
        var w = new World(Exact with { CrouchChance = chance }) { Visible = true };
        w.Run(0.5);
        Assert.False(w.Last.Crouch);
        // It may stand up again with a later shot.
        w.Run(0.5, () => w.Last.Crouch);
        Assert.Equal(crouches, w.Last.Crouch);
        w.Visible = false;
        w.Run(0.5);
        Assert.False(w.Last.Crouch);
    }

    [Fact]
    public void Bot_that_cannot_see_over_its_cover_stays_up()
    {
        var w = new World(Exact with { CrouchChance = 1 }) { LowCover = true };
        w.Run(1, () => w.Last.Crouch);
        Assert.True(w.Last.Crouch);
        w.Run(1);
        w.Run(4, () => { Assert.False(w.Last.Crouch); return false; });
        Assert.True(w.Shots.Count > 3);
    }

    [Fact]
    public void Waits_until_it_may_swing()
    {
        var w = new World(Exact, Swing(SwingStyle.Wide, Side.Left)) { MaySwing = false };
        w.Run(3);
        Assert.Equal(BotState.Hidden, w.Brain.State);
        // Not at once, or every bot that had to wait would come out together.
        w.MaySwing = true;
        w.Run(0.15);
        Assert.Equal(BotState.Hidden, w.Brain.State);
        w.Run(0.35, () => w.Brain.IsOut);
        Assert.Equal(BotState.Swinging, w.Brain.State);
    }

    [Fact]
    public void Waiting_bot_swings_only_after_it_is_activated()
    {
        var w = new World(Exact, Swing(SwingStyle.Wide, Side.Left), waits: true);
        w.Run(5);
        Assert.Equal(BotState.Hidden, w.Brain.State);
        w.Brain.Activate(w.Now);
        w.Run(0.15);
        Assert.Equal(BotState.Hidden, w.Brain.State);
        w.Run(0.35, () => w.Brain.IsOut);
        Assert.Equal(BotState.Swinging, w.Brain.State);
    }

    [Fact]
    public void A_bot_on_call_waits_again_after_each_swing()
    {
        var w = new World(Exact, Swing(SwingStyle.Wide, Side.Left), onCall: true);
        w.Run(3);
        Assert.True(w.Brain is { IsReady: true, State: BotState.Hidden });
        w.Brain.Activate(w.Now, 0);
        w.Run(0.05);
        Assert.True(w.Brain is { IsReady: false, State: BotState.Swinging });
        w.Run(4, () => w.Brain.IsReady);
        w.Run(3);
        Assert.True(w.Brain is { IsReady: true, State: BotState.Hidden });
    }

    [Theory]
    [InlineData(600, 0)]
    [InlineData(300, 300)]
    [InlineData(500, -200)]
    public void Swings_in_a_straight_line_with_the_crosshair_on_the_player(float x, float y)
    {
        var w = new World(Exact, Swing(SwingStyle.Wide, Side.Left) with { MaxDistance = 200 }) { Player = new(x, y, 0) };
        w.Run(2, () => w.Brain.IsOut);
        var (aside, off) = (0f, 0f);
        while (w.Position.Y < 150 && w.Now < 5)
        {
            w.Run(Dt / 2);
            aside = Math.Max(aside, Math.Abs(w.Position.X));
            if (w.Position.Y > 100) off = Math.Max(off, Math.Abs(AimMath.NormalizeYaw(w.Last.Yaw - AimMath.AnglesTo(w.Position, w.Player).Yaw)));
        }
        Assert.InRange(w.Position.Y, 150, 160);
        // Also while it stops.
        w.Run(2, () => w.Brain.State == BotState.Fighting);
        Assert.InRange(w.Velocity.FlatLength, 0, 20);
        Assert.InRange(Math.Max(aside, Math.Abs(w.Position.X)), 0, 3);
        Assert.InRange(off, 0, 4);
    }

    [Fact]
    public void The_wait_before_a_swing_starts_with_the_rep()
    {
        // Placed at 0, and the player starts the rep after a long pause.
        var w = new World(Exact, Swing(SwingStyle.Wide, Side.Left)) { Now = 30 };
        w.Brain.Start(30);
        w.Run(0.19);
        Assert.Equal(BotState.Hidden, w.Brain.State);
        w.Run(0.3);
        Assert.Equal(BotState.Swinging, w.Brain.State);
    }

    [Fact]
    public void Hidden_bot_fights_when_the_player_walks_up_to_it()
    {
        var w = new World(Exact, Swing(SwingStyle.Wide, Side.Left), waits: true) { Visible = true };
        w.Run(1);
        Assert.Equal(BotState.Fighting, w.Brain.State);
        Assert.InRange(w.Shots[0], 0.45, 0.45 + 2 * Dt);
        Assert.Equal(1, w.Brain.InViewFor(w.Now), 1);
        w.Visible = false;
        w.Run(3);
        Assert.Equal(BotState.Hidden, w.Brain.State);
        Assert.Empty(w.Warnings);
    }

    [Fact]
    public void Stuck_bot_warns_and_goes_back_to_its_spot()
    {
        var w = new World(Exact, Swing(SwingStyle.Wide, Side.Left));
        w.Run(2, () => w.Position.FlatLength > 40);
        w.Blocked = true;
        w.Run(2, () => w.Resets > 0);
        Assert.Equal((1, BotState.Hidden, 2), (w.Resets, w.Brain.State, w.Warnings.Count));
    }

    [Fact]
    public void Pushed_too_far_returns_with_a_warning()
    {
        var w = new World(Exact, Swing(SwingStyle.Wide, Side.Left));
        w.Run(2, () => w.Brain.State == BotState.Swinging);
        w.Position = new(0, 200, 0);
        w.Run(Dt / 2);
        Assert.Equal(BotState.Returning, w.Brain.State);
        Assert.Contains("limit is 96", Assert.Single(w.Warnings));
    }

    [Fact]
    public void Dead_bot_does_nothing()
    {
        foreach (var swing in new[] { null, Swing(SwingStyle.Wide, Side.Left) })
        {
            var w = new World(Exact, swing) { Visible = true };
            w.Run(0.3);
            w.Brain.Die();
            w.Run(2);
            Assert.Equal(BotState.Dead, w.Brain.State);
            Assert.Empty(w.Shots);
            Assert.Equal((0f, 0f), (w.Last.Forward, w.Last.Left));
        }
    }

    [Theory]
    [InlineData(0, 0, 1, 0)]
    [InlineData(90, 0, 0, 1)]
    [InlineData(-90, 0, 0, -1)]
    [InlineData(30, 0, 1, 1)]
    [InlineData(179, -179, 1, 0)]
    public void Keys_follow_the_view(float world, float view, float forward, float left) =>
        Assert.Equal((forward, left), AimMath.KeysToward(world, view));
}
