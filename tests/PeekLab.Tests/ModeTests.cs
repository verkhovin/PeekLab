using PeekLab.Api;
using PeekLab.Domain;
using PeekLab.Modes.Clear;
using PeekLab.Modes.Hold;
using PeekLab.Modes.Repeek;
using Xunit;

namespace PeekLab.Tests;

public partial class RulesTests
{
    private static readonly SwingData Out = new([Side.Left], [SwingStyle.Wide], 300, 900, 96);
    private static BotSpot Swinger(string id) => Spot(id) with { Swing = Out };
    private static RouteZone Zone(float x, params string[] activates) => new(new(x, 0, 0), 50, activates);

    // ---- Hold ----

    [Fact]
    public void Hold_uses_only_swinging_bots()
    {
        var arena = Arena("x", Spot("static"), Swinger("a"), Swinger("b"), Swinger("c"), Swinger("d"), Swinger("e"));
        var mode = new HoldMode();
        var plan = mode.PlanRep(new(arena, mode.Defaults, new SeededRandom(1), []));
        Assert.Equal(4, plan.Bots.Select(b => b.Spot.Id).Distinct().Count());
        Assert.All(plan.Bots, b => Assert.True(b is { Swings: true, Waits: false } && b.Spot.Id != "static"));
        Assert.Null(mode.Problem(arena));
        Assert.NotNull(mode.Problem(Arena("y", Spot("static"))));
    }

    [Fact]
    public void Partners_come_with_their_leader_and_wait_for_its_death()
    {
        BotSpot After(string id, string leader) => Spot(id) with { Swing = Out with { AfterDeathOf = leader } };
        var arena = Arena("x", Swinger("a"), Swinger("b"), After("a2", "a"), After("a3", "a2"));
        var seen = new HashSet<string>();
        for (var seed = 1; seed <= 20; seed++)
        {
            var hold = new HoldMode().PlanRep(new(arena, new() { BotCount = 1 }, new SeededRandom(seed), [])).Bots;
            var ids = string.Join(' ', hold.Select(b => b.Spot.Id));
            seen.Add(ids);
            Assert.All(hold, b => Assert.Equal(b.Spot.IsPartner(), b.Waits));
            // They never play without the bot that they wait for, or the rep could not end.
            var clear = new ClearMode().PlanRep(new(arena, new() { SpotShare = 0.5f }, new SeededRandom(seed), [])).Bots.Select(b => b.Spot.Id).ToList();
            Assert.Equal(clear.Contains("a"), clear.Contains("a3"));
        }
        Assert.Equal(["a a2 a3", "b"], seen.Order());

        var still = Arena("y", Spot("a"), After("a2", "a"));
        var repeek = new RepeekMode().PlanRep(new(still, new() { BotCount = 1 }, new SeededRandom(1), [])).Bots;
        Assert.Equal([(false, false), (true, true)], repeek.Select(b => (b.Swings, b.Waits)));
        Assert.Contains("'a2' waits for it", new HoldMode().Problem(still));
        Assert.Null(new HoldMode().Problem(arena));
    }

    [Fact]
    public void There_are_never_more_bots_than_the_game_allows()
    {
        var spots = Enumerable.Range(0, 8).SelectMany(i => new[] { Swinger($"a{i}"), Swinger($"b{i}") with { Swing = Out with { AfterDeathOf = $"a{i}" } } });
        Assert.Equal(PeekLabApi.MaxBots, new HoldMode().PlanRep(new(Arena("x", [.. spots]), new() { BotCount = 8 }, new SeededRandom(1), [])).Bots.Count);
    }

    [Fact]
    public void Hold_restarts_when_the_player_stays_away()
    {
        var (mode, rep) = (new HoldMode(), new Rep(true));
        void At(double seconds, float x) { rep.PlayerPosition = new(x, 0, 0); mode.OnTick(rep, TimeSpan.FromSeconds(seconds)); }
        At(0, 149); At(1, 151); At(2.9, 200);
        Assert.Equal((0, 1), (rep.Restarts, rep.Shown.Count));
        At(3, 100); At(4, 200); At(5.9, 200);
        Assert.Equal((0, 2), (rep.Restarts, rep.Shown.Count));
        At(6.1, 200);
        Assert.Equal(1, rep.Restarts);
        Assert.Null(rep.Ended);
    }

    [Fact]
    public void Hold_ends_when_all_bots_or_the_player_die()
    {
        var mode = new HoldMode();
        var rep = new Rep(false, true);
        mode.OnBotKilled(rep, rep.Bots[0], new("ak47", true));
        Assert.Null(rep.Ended);
        mode.OnPlayerDied(rep, null);
        Assert.Equal(RepOutcome.Failure, rep.Ended);
        rep = new Rep(false, false);
        mode.OnBotKilled(rep, rep.Bots[0], new("ak47", true));
        Assert.Equal(RepOutcome.Success, rep.Ended);
    }

    [Fact]
    public void Hold_summary()
    {
        RepResult Rep(RepOutcome o, int kills, int heads, double time) => new("x", o, default, 0, default, 0, 0, kills, heads, 4, TimeSpan.FromSeconds(time));
        var lines = new HoldMode().Summarize([Rep(RepOutcome.Success, 4, 2, 2), Rep(RepOutcome.Failure, 1, 1, 1), Rep(RepOutcome.Failure, 0, 0, 0)]);
        Assert.Equal(["33% (1 of 3)", "5", "2", "60% (3 of 5)", "0.6 s", "33% (1 of 3)"], lines.Select(l => l.Value));
        Assert.NotEmpty(new HoldMode().Summarize([]));
    }

    // ---- Clear ----

    private static ArenaDefinition ClearArena => Arena("x", [.. "abcdefg".Select(c => Spot(c.ToString())), Swinger("h"), Swinger("i"), Swinger("j")])
        with { Route = [Zone(0, "h"), Zone(100, "i"), Zone(200)] };

    [Fact]
    public void Clear_uses_a_random_share_of_the_spots()
    {
        var (mode, random, used) = (new ClearMode(), new SeededRandom(1), new HashSet<string>());
        for (var i = 0; i < 200; i++)
        {
            var bots = mode.PlanRep(new(ClearArena, mode.Defaults, random, [])).Bots;
            Assert.Equal(7, bots.Select(b => b.Spot.Id).Distinct().Count());
            Assert.Equal(2, bots.Count(b => b.Swings));
            Assert.All(bots, b => Assert.Equal(b.Spot.Swing is not null, b.Swings));
            Assert.All(bots, b => Assert.Equal(b.Spot.Id is "h" or "i", b.Waits));
            used.UnionWith(bots.Select(b => b.Spot.Id));
        }
        Assert.Equal(10, used.Count);
    }

    [Fact]
    public void Clear_fills_up_with_the_other_kind_when_there_are_too_few()
    {
        int Swingers(float share, params BotSpot[] spots)
        {
            var bots = new ClearMode().PlanRep(new(Arena("x", spots), new() { SpotShare = 1, SwingShare = share }, new SeededRandom(1), [])).Bots;
            Assert.Equal(spots.Length, bots.Count);
            return bots.Count(b => b.Swings);
        }
        Assert.Equal(3, Swingers(0, Spot("a"), Swinger("b"), Swinger("c"), Swinger("d")));
        Assert.Equal(1, Swingers(1, Spot("a"), Spot("b"), Swinger("c")));
    }

    [Theory]
    [InlineData(1, 0.1f, 1)]
    [InlineData(20, 1f, PeekLabApi.MaxBots)]
    public void Clear_always_has_a_bot_and_never_too_many(int spots, float share, int expected)
    {
        var arena = Arena("x", [.. Enumerable.Range(0, spots).Select(i => Spot($"s{i}"))]);
        Assert.Equal(expected, new ClearMode().PlanRep(new(arena, new() { SpotShare = share }, new SeededRandom(1), [])).Bots.Count);
        Assert.NotNull(new ClearMode().Problem(arena));
    }

    [Fact]
    public void Clear_activates_the_bots_of_a_zone()
    {
        var rep = new Rep(true, true) { Arena = Arena("x", Swinger("a"), Swinger("b")) with { Route = [Zone(0, "a"), Zone(9, "b")] } };
        rep.ZonesEntered = 1;
        new ClearMode().OnZoneEntered(rep, 0);
        Assert.Equal("a", rep.ActiveBots);
        rep.ZonesEntered = 2;
        new ClearMode().OnZoneEntered(rep, 1);
        Assert.Equal("ab", rep.ActiveBots);
        Assert.Null(rep.Ended);
        Assert.Contains("2 still alive", Assert.Single(rep.Shown));
    }

    [Fact]
    public void Clear_needs_all_kills_and_the_last_zone()
    {
        var mode = new ClearMode();
        var arena = Arena("x", Spot("a")) with { Route = [Zone(0), Zone(9)] };
        var rep = new Rep(false) { Arena = arena, ZonesEntered = 1 };
        mode.OnBotKilled(rep, rep.Bots[0], new("ak47", true));
        Assert.Null(rep.Ended);
        rep.ZonesEntered = 2;
        mode.OnZoneEntered(rep, 1);
        Assert.Equal(RepOutcome.Success, rep.Ended);
        rep = new Rep(false) { Arena = arena, ZonesEntered = 2 };
        mode.OnBotKilled(rep, rep.Bots[0], new("ak47", true));
        Assert.Equal(RepOutcome.Success, rep.Ended);
    }

    [Fact]
    public void Clear_summary()
    {
        RepResult Rep(RepOutcome o, double seconds, int kills, string? by) => new("x", o, TimeSpan.FromSeconds(seconds), 0, default, 2, 1, kills, 0, 5, default, by);
        var lines = new ClearMode().Summarize([Rep(RepOutcome.Success, 20, 5, null), Rep(RepOutcome.Failure, 5, 2, "b"), Rep(RepOutcome.Failure, 5, 3, "b"), Rep(RepOutcome.Failure, 5, 0, "a")]);
        Assert.Equal(["25% (1 of 4)", "20.0 s", "50% (10 of 20)", "50% (4 of 8)", "x/b 2x, x/a 1x"], lines.Select(l => l.Value));
    }

    [Fact]
    public void Route_zones_are_entered_once_and_in_order()
    {
        var route = new RouteTracker([Zone(0), Zone(100), Zone(200), Zone(300)]);
        Assert.Equal([0], route.Update(new(10, 0, 0)));
        Assert.Empty(route.Update(new(10, 0, 0)));
        Assert.Empty(route.Update(new(200, 0, 100))); // the floor above
        Assert.Equal([1, 2], route.Update(new(210, 0, 0))); // went past the second one
        Assert.Empty(route.Update(new(100, 0, 0)));
        Assert.Equal(3, route.Entered);
    }

    // ---- built-in content ----

    [Fact]
    public void Built_in_arenas_work_with_their_mode()
    {
        var content = ArenaLoader.LoadFolder(Path.Combine(AppContext.BaseDirectory, "content", "arenas"));
        Assert.Empty(content.Issues);
        IPracticeMode[] modes = [new RepeekMode(), new HoldMode(), new ClearMode()];
        foreach (var mode in modes)
        {
            var arenas = content.Sets.Where(s => s.Mode == mode.Id).SelectMany(s => s.Arenas).ToList();
            Assert.True(arenas.Count >= 5, $"{mode.Id} has {arenas.Count} arenas");
            Assert.All(arenas, a => Assert.Null(mode.Problem(a)));
        }
    }
}
