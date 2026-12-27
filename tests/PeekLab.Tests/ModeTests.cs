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
        Assert.All(plan.Bots, b => Assert.True(b.Swings && b.Spot.Id != "static"));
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
            // They never play without the bot that they wait for, or the rep could not end.
            var clear = new ClearMode().PlanRep(new(arena, new() { SpotShare = 0.5f }, new SeededRandom(seed), [])).Bots.Select(b => b.Spot.Id).ToList();
            Assert.True(clear.Contains("a") || !clear.Contains("a2") && !clear.Contains("a3"));
        }
        Assert.Equal(["a a2 a3", "b"], seen.Order());

        var still = Arena("y", Spot("a"), After("a2", "a"));
        var repeek = new RepeekMode().PlanRep(new(still, new() { BotCount = 1 }, new SeededRandom(1), [])).Bots;
        Assert.Equal([false, true], repeek.Select(b => b.Swings));
        Assert.Contains("'a2' waits for it", new HoldMode().Problem(still));
        Assert.Null(new HoldMode().Problem(arena));
    }

    [Fact]
    public void There_are_never_more_bots_than_the_game_allows()
    {
        var spots = Enumerable.Range(0, 20).SelectMany(i => new[] { Swinger($"a{i}"), Swinger($"b{i}") with { Swing = Out with { AfterDeathOf = $"a{i}" } } });
        Assert.Equal(PeekLabApi.MaxBots, new HoldMode().PlanRep(new(Arena("x", [.. spots]), new() { BotCount = 20 }, new SeededRandom(1), [])).Bots.Count);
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

    [Fact]
    public void Clear_uses_most_of_the_bots_and_keeps_their_swings()
    {
        var arena = Arena("x", [.. Enumerable.Range(0, 14).Select(i => Spot($"s{i}")), .. Enumerable.Range(0, 6).Select(i => Swinger($"w{i}"))]);
        var (mode, random, used) = (new ClearMode(), new SeededRandom(1), new HashSet<string>());
        for (var i = 0; i < 100; i++)
        {
            var bots = mode.PlanRep(new(arena, mode.Defaults, random, [])).Bots;
            Assert.Equal(17, bots.Select(b => b.Spot.Id).Distinct().Count());
            Assert.All(bots, b => Assert.Equal(b.Spot.Swing is not null, b.Swings));
            used.UnionWith(bots.Select(b => b.Spot.Id));
        }
        Assert.Equal(20, used.Count);
        Assert.Equal(20, mode.PlanRep(new(arena, new() { SpotShare = 1 }, random, [])).Bots.Count);
        Assert.NotNull(mode.Problem(arena));
    }

    [Fact]
    public void Bots_that_always_play_are_never_left_out()
    {
        var after = Out with { AfterDeathOf = "s1" };
        var arena = Arena("x", [.. Enumerable.Range(0, 10).Select(i => Spot($"s{i}") with { Always = i == 0 }), Spot("t") with { Swing = after, Always = true }]);
        for (var seed = 1; seed <= 100; seed++)
        {
            var ids = new SeededRandom(seed).MostOf(arena, 0.5f).Select(s => s.Id).ToList();
            Assert.Equal(6, ids.Count);
            // s1 as well, because t waits for it.
            Assert.Subset(ids.ToHashSet(), new HashSet<string> { "s0", "s1", "t" });
            Assert.Contains("s0", new RepeekMode().PlanRep(new(Arena("y", Spot("a"), Spot("s0") with { Always = true }), new(), new SeededRandom(seed), ["s0"])).Bots.Select(b => b.Spot.Id));
        }
    }

    [Fact]
    public void Crowded_bots_are_left_out_first_and_partners_go_with_their_leader()
    {
        var arena = Arena("x", [.. Enumerable.Range(0, 10).Select(i => Spot($"far{i}") with { Position = new(1000 * i, 0, 0) }), .. Enumerable.Range(0, 4).Select(i => Spot($"near{i}") with { Position = new(20000 + 50 * i, 0, 0) })]);
        var left = Enumerable.Range(1, 300).SelectMany(seed => arena.BotSpots.Except(new SeededRandom(seed).MostOf(arena, 0.85f))).ToList();
        Assert.Equal(600, left.Count);
        Assert.InRange(left.Count(s => s.Id.StartsWith("near")), 420, 599);

        BotSpot After(string id, string leader) => Spot(id) with { Swing = Out with { AfterDeathOf = leader } };
        var chain = Arena("y", Spot("a"), After("a2", "a"), After("a3", "a2"), Spot("b"), Spot("c"), Spot("d"));
        for (var seed = 1; seed <= 100; seed++)
        {
            var ids = new SeededRandom(seed).MostOf(chain, 0.5f).Select(s => s.Id).ToList();
            Assert.Equal(3, ids.Count);
            Assert.True((!ids.Contains("a2") || ids.Contains("a")) && (!ids.Contains("a3") || ids.Contains("a2")));
        }
    }

    [Fact]
    public void An_arena_with_too_many_bots_still_works()
    {
        BotSpot[] always = [.. Enumerable.Range(0, 40).Select(i => i % 2 == 0 ? Spot($"s{i}") with { Always = true } : Spot($"s{i}") with { Always = true, Swing = Out with { AfterDeathOf = $"s{i - 1}" } })];
        foreach (var spots in new[] { always, [.. always.Select(s => s with { Always = false })] })
        {
            var bots = new SeededRandom(1).MostOf(Arena("x", spots), 1);
            Assert.InRange(bots.Count, 20, PeekLabApi.MaxBots);
            Assert.All(bots, b => Assert.True(b.Swing is null || bots.Any(l => l.Id == b.Swing.AfterDeathOf)));
        }
        Assert.Single(new SeededRandom(1).MostOf(Arena("x", Spot("a")), 0.1f));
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
