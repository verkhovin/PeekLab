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

    [Fact]
    public void Each_mode_marks_what_the_player_should_do()
    {
        var arena = Arena("x", Swinger("a")) with { Route = [Zone(100), Zone(200)] };
        var spawn = new PlayerSpawn(new(1, 2, 3), 0, 0);
        var settings = new ModeSettings { AreaRadius = 70 };
        Assert.Equal([spawn.Position, new(100, 0, 0), new(200, 0, 0)], Assert.IsType<PathMark>(Assert.Single(new ClearMode().Marks(arena, spawn, settings))).Places);
        Assert.Equal(new AreaMark(spawn.Position, 70), Assert.Single(new HoldMode().Marks(arena, spawn, settings)));
        IPracticeMode repeek = new RepeekMode();
        Assert.Empty(repeek.Marks(arena, spawn, settings));
        Assert.False(repeek.Uses("showRoute"));
    }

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
            var clear = new ClearMode().PlanRep(new(arena, new() { BotCount = 1 }, new SeededRandom(seed), [])).Bots.Select(b => b.Spot.Id).ToList();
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
        var spots = Enumerable.Range(0, 30).SelectMany(i => new[] { Swinger($"a{i}"), Swinger($"b{i}") with { Swing = Out with { AfterDeathOf = $"a{i}" } } });
        Assert.Equal(PeekLabApi.MaxBots, new HoldMode().PlanRep(new(Arena("x", [.. spots]), new() { BotCount = 25 }, new SeededRandom(1), [])).Bots.Count);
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
    public void Without_a_chance_every_bot_of_the_arena_plays()
    {
        var arena = Arena("x", [.. Enumerable.Range(0, 14).Select(i => Spot($"s{i}")), .. Enumerable.Range(0, 6).Select(i => Swinger($"w{i}"))]);
        var mode = new ClearMode();
        for (var seed = 1; seed <= 20; seed++)
        {
            var bots = mode.PlanRep(new(arena, mode.Defaults, new SeededRandom(seed), arena.BotSpots.Select(s => s.Id).ToList())).Bots;
            Assert.Equal(arena.BotSpots, bots.Select(b => b.Spot));
            Assert.All(bots, b => Assert.Equal(b.Spot.Swing is not null, b.Swings));
        }
        Assert.NotNull(mode.Problem(arena));
    }

    public static TheoryData<IPracticeMode> Modes => [new ClearMode(), new HoldMode(), new RepeekMode()];

    [Theory]
    [MemberData(nameof(Modes))]
    public void Chances_mean_the_same_in_every_mode(IPracticeMode mode)
    {
        BotSpot After(string id, string leader, float chance = 1) => Spot(id, chance) with { Swing = Out with { AfterDeathOf = leader } };
        // The partners stand in the same place as the bots that they wait for. That changes nothing.
        var arena = Arena("x", Swinger("a"), Swinger("b"), Swinger("half") with { Chance = 0.5f }, After("half2", "half"), After("a2", "a", 0.25f));
        var random = new SeededRandom(1);
        var seen = new Dictionary<string, int>();
        for (var i = 0; i < 4000; i++)
        {
            var ids = mode.PlanRep(new(arena, new() { BotCount = 0 }, random, ["a", "b"])).Bots.Select(b => b.Spot.Id).ToList();
            Assert.Equal(ids.Contains("half"), ids.Contains("half2"));
            foreach (var id in ids) seen[id] = seen.GetValueOrDefault(id) + 1;
        }
        Assert.Equal((4000, 4000), (seen["a"], seen["b"]));
        Assert.InRange(seen["half"], 1880, 2120);
        Assert.InRange(seen["a2"], 900, 1100);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void A_number_of_bots_is_a_limit_in_every_mode(IPracticeMode mode)
    {
        var arena = Arena("x", [.. Enumerable.Range(0, 8).Select(i => Swinger($"s{i}"))]);
        var random = new SeededRandom(1);
        List<string> before = [];
        for (var i = 0; i < 200; i++)
        {
            var ids = mode.PlanRep(new(arena, new() { BotCount = 3 }, random, before)).Bots.Select(b => b.Spot.Id).ToList();
            Assert.Equal(3, ids.Distinct().Count());
            Assert.Empty(ids.Intersect(before));
            before = ids;
        }
        var rare = Arena("y", Swinger("a") with { Chance = 0.01f }, Swinger("b") with { Chance = 0.01f });
        for (var i = 0; i < 200; i++) Assert.NotEmpty(mode.PlanRep(new(rare, new() { BotCount = 0 }, random, [])).Bots);
    }

    [Fact]
    public void An_arena_with_too_many_bots_still_works()
    {
        BotSpot[] spots = [.. Enumerable.Range(0, 60).Select(i => i % 2 == 0 ? Spot($"s{i}") : Spot($"s{i}") with { Swing = Out with { AfterDeathOf = $"s{i - 1}" } }), .. Enumerable.Range(0, 30).Select(i => Spot($"t{i}"))];
        var seen = new HashSet<string>();
        for (var seed = 1; seed <= 50; seed++)
        {
            var bots = new ClearMode().PlanRep(new(Arena("x", spots), new(), new SeededRandom(seed), [])).Bots.Select(b => b.Spot).ToList();
            Assert.Equal(PeekLabApi.MaxBots, bots.Count);
            Assert.All(bots, b => Assert.True(b.Swing is null || bots.Any(l => l.Id == b.Swing.AfterDeathOf)));
            seen.UnionWith(bots.Select(b => b.Id));
        }
        // Not always the same ones are missing.
        Assert.True(seen.Count(id => id[0] == 't') == 30);
    }

    [Fact]
    public void Clear_ends_when_all_bots_die_anywhere_on_the_route()
    {
        var mode = new ClearMode();
        var arena = Arena("x", Spot("a")) with { Route = [Zone(0), Zone(9)] };
        var rep = new Rep(true, false) { Arena = arena, ZonesEntered = 2 };
        mode.OnZoneEntered(rep, 1);
        mode.OnBotKilled(rep, rep.Bots[1], new("ak47", true));
        Assert.Null(rep.Ended);
        rep = new Rep(false, false) { Arena = arena, ZonesEntered = 0 };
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
