using PeekLab.Api;
using PeekLab.Domain;
using Xunit;

namespace PeekLab.Tests;

public class SwingDirectorTests
{
    private static readonly SwingData Out = new([Side.Left], [SwingStyle.Wide], 300, 900, 96);

    private sealed class Bot(string id, SwingData swing, float x) : ISwinger
    {
        public BotSpot Spot { get; } = new(id, new(x, 100, 0), 0, Stance.Stand, swing, 1, 0);
        public bool IsAlive { get; set; } = true;
        public bool IsReady { get; set; } = true;
        public TimeSpan? After { get; private set; }
        public void Activate(TimeSpan? after = null) => (After, IsReady) = (after, false);
    }

    private static Bot B(string id, float x = 0, float reach = 96, string? after = null, int wait = 300) => new(id, Out with { MaxDistance = reach, AfterDeathOf = after, MinDelayMs = wait }, x);
    private static RouteZone Zone(float x, params string[] activates) => new(new(x, 0, 0), 50, activates);

    private static SwingDirector Direct(ModeSettings settings, int seed, RouteZone[] route, params Bot[] bots) =>
        new(new("x", "x", [new(default, 0, 0)], bots.Select(b => b.Spot).ToList(), route, new Dictionary<string, string>()), new(default, 0, 0), settings, new SeededRandom(seed), bots);

    private static string OutNow(params Bot[] bots) => string.Concat(bots.Where(b => !b.IsReady).Select(b => b.Spot.Id));

    // ---- without a route ----

    /// <summary>When each peek comes, in ms. A bot is back in cover after a second.</summary>
    private static List<(int At, int Bots)> Peeks(ModeSettings settings, int seed, bool stayOut = false)
    {
        Bot[] bots = [B("a"), B("b"), B("c"), B("d")];
        var (director, peeks, back) = (Direct(settings, seed, [], bots), new List<(int, int)>(), int.MaxValue);
        director.Start();
        for (var ms = 0; ms < 20000; ms += 15)
        {
            if (ms >= back) { foreach (var b in bots) b.IsReady = true; back = int.MaxValue; }
            var before = OutNow(bots);
            director.Tick(ms);
            var now = OutNow(bots);
            if (now == before) continue;
            peeks.Add((ms, now.Except(before).Count()));
            if (!stayOut && back == int.MaxValue) back = ms + 1000;
        }
        return peeks;
    }

    [Fact]
    public void The_player_never_waits_long()
    {
        var settings = new ModeSettings { MaxActiveSwingers = 2, PeekGapMinMs = 300, PeekGapMaxMs = 1500, DoublePeekChance = 0.3f };
        var (together, all) = (0, 0);
        for (var seed = 1; seed <= 20; seed++)
        {
            var peeks = Peeks(settings, seed);
            Assert.InRange(peeks[0].At, 400, 1215);
            Assert.All(peeks.Zip(peeks.Skip(1)), p => Assert.InRange(p.Second.At - p.First.At, 300, 1515));
            Assert.All(peeks, p => Assert.InRange(p.Bots, 1, 2));
            (together, all) = (together + peeks.Count(p => p.Bots == 2), all + peeks.Count);
        }
        Assert.InRange((double)together / all, 0.1, 0.35);
    }

    [Fact]
    public void Nobody_is_called_while_enough_bots_are_out()
    {
        Assert.Single(Peeks(new() { MaxActiveSwingers = 1, DoublePeekChance = 1 }, 1, stayOut: true));
        Assert.Equal(3, Peeks(new() { MaxActiveSwingers = 3, DoublePeekChance = 0 }, 1, stayOut: true).Count);
        Assert.All(Peeks(new() { MaxActiveSwingers = 3, DoublePeekChance = 1 }, 1), p => Assert.True(p.Bots <= 2));
    }

    // ---- with a route ----

    [Fact]
    public void A_zone_calls_its_bots_and_no_others()
    {
        Bot a = B("a"), b = B("b");
        var director = Direct(new() { DoublePeekChance = 1 }, 1, [Zone(100, "a"), Zone(200, "b")], a, b);
        director.Start();
        Assert.Equal("", OutNow(a, b));
        director.Enter(0);
        Assert.Equal("a", OutNow(a, b));
        // Null is the wait from the arena.
        Assert.Null(a.After);
        director.Enter(1);
        Assert.Equal("ab", OutNow(a, b));
    }

    [Fact]
    public void Bots_of_one_zone_arrive_together_unless_their_waits_differ()
    {
        Bot a = B("a", reach: 50), b = B("b", reach: 275), c = B("c", reach: 50), late = B("d", wait: 800);
        var director = Direct(new() { MaxActiveSwingers = 1 }, 1, [Zone(100, "a", "b", "c", "d")], a, b, c, late);
        director.Enter(0);
        Assert.Equal("abcd", OutNow(a, b, c, late));
        // The one with the longer way starts a second earlier.
        Assert.Equal(1, (a.After - b.After)!.Value.TotalSeconds, 3);
        Assert.Equal(a.After, c.After);
        Assert.Null(late.After);
    }

    [Fact]
    public void A_bot_without_a_zone_comes_shortly_before_the_player_reaches_it()
    {
        Bot a = B("a", 950), b = B("b", 100);
        var director = Direct(new() { DoublePeekChance = 0 }, 1, [Zone(200), Zone(500), Zone(800), Zone(1100)], a, b);
        director.Start();
        Assert.Equal("b", OutNow(a, b));
        director.Enter(0);
        Assert.Equal("b", OutNow(a, b));
        director.Enter(1);
        Assert.Equal("ab", OutNow(a, b));
    }

    [Theory]
    [InlineData(0, 2, 0)]
    [InlineData(1, 2, 100)]
    [InlineData(1, 1, 0)]
    public void Bots_without_a_zone_may_come_together(float chance, int most, int expected)
    {
        var joined = Enumerable.Range(1, 100).Count(seed =>
        {
            Bot a = B("a", 600), b = B("b", 800);
            Direct(new() { DoublePeekChance = chance, MaxActiveSwingers = most }, seed, [Zone(300), Zone(500), Zone(1000)], a, b).Enter(0);
            return OutNow(a, b) == "";
        });
        Assert.Equal(expected, joined);
    }

    [Fact]
    public void A_called_bot_comes_out_again()
    {
        Bot a = B("a"), b = B("b");
        var director = Direct(new() { PeekGapMinMs = 300, PeekGapMaxMs = 600 }, 1, [Zone(100, "a"), Zone(900, "b")], a, b);
        director.Enter(0);
        a.IsReady = true;
        for (var ms = 0; ms < 300; ms += 15) director.Tick(ms);
        Assert.Equal("", OutNow(a, b));
        for (var ms = 300; ms < 630; ms += 15) director.Tick(ms);
        Assert.Equal("a", OutNow(a, b));
    }

    // ---- trades ----

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0.8f, 140, 180)]
    public void A_bot_that_is_near_trades_a_kill(float chance, int least, int most)
    {
        var trades = 0;
        for (var seed = 1; seed <= 200; seed++)
        {
            Bot b = B("b"), c = B("c");
            var director = Direct(new() { TradeChance = chance }, seed, [Zone(100), Zone(300, "b"), Zone(900, "c")], b, c);
            director.Enter(0);
            director.Killed("still");
            if (OutNow(b, c) == "") continue;
            trades++;
            Assert.Equal("b", OutNow(b, c));
            Assert.InRange(b.After!.Value.TotalMilliseconds, 200, 700);
        }
        Assert.InRange(trades, least, most);
    }

    [Fact]
    public void A_partner_trades_its_bot_in_every_mode_and_nobody_else_does()
    {
        foreach (var route in new RouteZone[][] { [], [Zone(100, "b")] })
        {
            Bot a = B("a", after: "still"), b = B("b");
            var director = Direct(new() { TradeChance = 1 }, 1, route, a, b);
            director.Start();
            director.Killed("other-still");
            Assert.False(a.IsReady is false);
            b.IsReady = true;
            director.Killed("still");
            Assert.Equal("a", OutNow(a, b));
            Assert.Null(a.After);
        }
    }
}
