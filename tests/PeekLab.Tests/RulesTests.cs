using PeekLab.Api;
using PeekLab.Domain;
using PeekLab.Modes.Repeek;
using Xunit;

namespace PeekLab.Tests;

public partial class RulesTests
{
    private static BotSpot Spot(string id, float chance = 1) => new(id, default, 0, Stance.Stand, null, 0, chance);
    private static ArenaDefinition Arena(string id, params BotSpot[] spots) =>
        new(id, id, [new(default, 0, 0)], spots, [], new Dictionary<string, string>());

    // ---- settings ----

    [Fact]
    public void Later_layers_win()
    {
        var defaults = new ModeSettings { ReactionMs = 1, RepeekReactionMs = 1, AimErrorDeg = 1, BotCount = 1 };
        var s = Settings.Resolve(defaults,
            new Dictionary<string, string> { ["repeekReactionMs"] = "2", ["aimErrorDeg"] = "2", ["botCount"] = "2" },
            new Dictionary<string, string> { ["aimErrorDeg"] = "3.5", ["botCount"] = "3" },
            new Dictionary<string, string> { ["botCount"] = "4" });
        Assert.Equal((1, 2, 3.5f, 4), (s.ReactionMs, s.RepeekReactionMs, s.AimErrorDeg, s.BotCount));
    }

    [Fact]
    public void Every_setting_reads_back_what_was_written()
    {
        var properties = typeof(ModeSettings).GetProperties().Select(p => p.Name.ToLowerInvariant()).Order();
        Assert.Equal(properties, Settings.All.Select(s => s.Name.ToLowerInvariant()).Order());
        foreach (var setting in Settings.All)
        {
            var value = setting.Read(new()) switch { "true" => "false", "false" => "true", "ak47" => "awp", _ => setting.Name is "jiggleChance" or "slideChance" or "quickChance" or "strafeChance" or "farSwingChance" or "crouchChance" or "doublePeekChance" ? "0.5" : setting.Name is "dodgeChance" ? "0.6" : "99" };
            if (setting.Allowed.EndsWith(" 9") || setting.Name == "botCount") value = "7";
            if (setting.Name == "aimErrorDeg") value = "2.5";
            if (setting.Name is "tradeChance" or "burstChance") value = "0.5";
            if (setting.Options is { } options) value = options[^1].Value;
            var changed = setting.Write(new(), value);
            Assert.NotNull(changed);
            Assert.Equal(value, setting.Read(changed));
            Assert.Null(setting.Write(new(), "nonsense"));
        }
    }

    [Theory]
    [InlineData("aimErrorDeg", "NaN")]
    [InlineData("aimErrorDeg", "1,5")]
    [InlineData("reactionMs", "-1")]
    [InlineData("botCount", "-1")]
    [InlineData("playerWeapon", "c4")]
    public void Bad_values_are_refused(string name, string value) => Assert.Null(Settings.Find(name)!.Write(new(), value));

    [Fact]
    public void Contradicting_settings_are_found()
    {
        Assert.Null(Settings.Conflict(new()));
        Assert.NotNull(Settings.Conflict(new() { SwingMinMs = 2000 }));
        Assert.NotNull(Settings.Conflict(new() { QuickMinMs = 1000 }));
    }

    // ---- random choices ----

    [Fact]
    public void Same_seed_gives_the_same_plan()
    {
        var arena = Arena("x", [.. "abcdef".Select(c => Spot(c.ToString()))]);
        string Run(int seed)
        {
            var random = new SeededRandom(seed);
            return string.Concat(Enumerable.Range(0, 30).Select(_ => new RepeekMode().PlanRep(new(arena, new() { BotCount = 1 }, random, [])).Bots[0].Spot.Id));
        }
        Assert.Equal(Run(42), Run(42));
        Assert.NotEqual(Run(42), Run(43));
    }

    [Fact]
    public void Chances_decide_who_is_picked_when_only_one_plays()
    {
        var random = new SeededRandom(1);
        var arena = Arena("x", Spot("a", 0.25f), Spot("b", 0.75f));
        var b = Enumerable.Range(0, 10000).Count(_ => new RepeekMode().PlanRep(new(arena, new() { BotCount = 1 }, random, [])).Bots.Single().Spot.Id == "b");
        // Both are ready in 3 of 16 reps, and nobody in 3 of 16.
        Assert.InRange(b, 7800, 8100 + 200);
    }

    [Fact]
    public void The_same_spot_never_comes_twice_in_a_row()
    {
        var random = new SeededRandom(1);
        var arena = Arena("x", Spot("a"), Spot("b", 0.2f), Spot("c", 0.2f));
        string[] previous = [];
        for (var i = 0; i < 1000; i++)
        {
            var next = new RepeekMode().PlanRep(new(arena, new() { BotCount = 1 }, random, previous)).Bots.Select(x => x.Spot.Id).ToArray();
            Assert.DoesNotContain(next[0], previous);
            previous = next;
        }
        Assert.Equal("a", new RepeekMode().PlanRep(new(Arena("y", Spot("a")), new(), random, ["a"])).Bots[0].Spot.Id);
    }

    [Fact]
    public void Several_bots_get_different_spots()
    {
        var arena = Arena("x", Spot("a"), Spot("b"), Spot("c"));
        List<string> Play(int most) => new RepeekMode().PlanRep(new(arena, new() { BotCount = most }, new SeededRandom(5), ["b"])).Bots.Select(b => b.Spot.Id).Order().ToList();
        Assert.Equal(["a", "c"], Play(2));
        Assert.Equal(["a", "b", "c"], Play(9));
    }

    // ---- arena order ----

    [Fact]
    public void Shuffled_arenas_all_play_once_per_round_without_repeats()
    {
        var rotation = new ArenaRotation([Arena("a"), Arena("b"), Arena("c")], new SeededRandom(3));
        var played = Enumerable.Range(0, 300).Select(_ => rotation.Advance(1, true).Id).ToList();
        foreach (var round in played.Chunk(3)) Assert.Equal(["a", "b", "c"], round.Order());
        for (var i = 1; i < played.Count; i++) Assert.NotEqual(played[i - 1], played[i]);
    }

    [Fact]
    public void Repeats_then_moves_on()
    {
        var rotation = new ArenaRotation([Arena("a"), Arena("b")], new SeededRandom(3));
        Assert.Equal("aaabbba", string.Concat(Enumerable.Range(0, 7).Select(_ => rotation.Advance(3, false).Id)));
        Assert.Equal("aaaa", string.Concat(Enumerable.Range(0, 4).Select(_ => rotation.Advance(0, false).Id)));
    }

    [Fact]
    public void Next_and_previous_wrap_around()
    {
        var rotation = new ArenaRotation([Arena("a"), Arena("b"), Arena("c")], new SeededRandom(3));
        rotation.Advance(0, false);
        rotation.Skip(-1, false);
        Assert.Equal("c", rotation.Advance(0, false).Id);
        rotation.Skip(1, false);
        Assert.Equal("a", rotation.Advance(0, false).Id);
        Assert.Equal("a", rotation.Advance(0, false).Id);
    }

    // ---- session ----

    [Fact]
    public void A_session_goes_round()
    {
        var s = new SessionMachine();
        s.Load(0);
        s.Begin(0.5);
        Assert.Equal(SessionState.Loading, s.State);
        s.Loaded(1);
        // The player can take a long break.
        Assert.True(s.Tick(4));
        Assert.Equal(SessionState.Ready, s.State);
        s.Begin(4);
        Assert.Equal(SessionState.Live, s.State);
        Assert.True(s.EndRep(5));
        Assert.False(s.EndRep(5));
        s.Tick(5.3);
        Assert.Equal(SessionState.Result, s.State);
        s.Tick(5.5);
        Assert.Equal(SessionState.Loading, s.State);
        s.Loaded(5.6);
        Assert.Equal(SessionState.Ready, s.State);
        s.Load(6);
        Assert.Equal(SessionState.Loading, s.State);
        s.Stop(6);
        Assert.Equal(SessionState.Idle, s.State);
        s.Loaded(7);
        s.Begin(7);
        Assert.False(s.EndRep(7));
        Assert.Equal(SessionState.Idle, s.State);
    }

    [Fact]
    public void Only_a_key_that_goes_down_starts_a_rep()
    {
        var key = new StartKey();
        key.Wait(10, held: 1);
        Assert.False(key.Pressed(10.1, 1 | 2));  // reported late after the respawn
        Assert.False(key.Pressed(11, 1 | 2));
        Assert.False(key.Pressed(12, 1));
        Assert.True(key.Pressed(13, 1 | 2));
        key.Wait(20, held: 1);
        Assert.False(key.Pressed(21, 0));
        Assert.True(key.Pressed(22, 1));
    }

    [Fact]
    public void A_death_is_explained()
    {
        Assert.Equal("ramp held the angle and killed you 640 ms after it saw you\nYour crosshair was 23 degrees away. You did not fire", new Death("ramp", KillerMove.Held, 0.64, 23.4f, null).ToString());
        Assert.Contains("You fired after 400 ms", new Death("ramp", KillerMove.Traded, 0.64, 23.4f, 0.4).ToString());
        Assert.Equal("ramp swung out, 320 ms to kill\nCrosshair 14\u00b0 off, fired after 410 ms", new Death("ramp", KillerMove.Swung, 0.32, 14, 0.41).Short);
        var r = new RepRecorder(10);
        r.PlayerFired(11);
        r.PlayerFired(12);
        Assert.Equal((11, 12, null), (r.FirstShotSince(10.5), r.FirstShotSince(12), r.FirstShotSince(12.5)));
        Assert.Equal(90, AimMath.Between((0, 0), (0, -90)), 3);
        Assert.Equal(20, AimMath.Between((0, 170), (0, -170)), 3);
        Assert.Equal(30, AimMath.Between((10, 45), (-20, 45)), 3);
    }

    [Fact]
    public void Loading_that_hangs_is_reported()
    {
        var s = new SessionMachine();
        s.Load(0);
        Assert.True(s.Tick(9.9));
        Assert.False(s.Tick(10));
    }

    // ---- stats ----

    [Fact]
    public void Records_peeks_exposure_and_first_bullets()
    {
        var r = new RepRecorder(10, bots: 3);
        r.PlayerFired(10.1);            // nobody visible: ignored
        r.Sighting(); r.Tick(0.5, true);
        r.PlayerFired(11); r.PlayerHit(11.2); // too late to belong to that bullet
        r.PlayerFired(11.3); r.PlayerHit(11.3); // second bullet
        r.Tick(0.5, false);
        r.Sighting(); r.Tick(0.25, true);
        r.PlayerFired(12); r.PlayerHit(12); r.PlayerHit(12); // two hits of one shotgun blast
        r.Kill(true, 0.5);
        Assert.Equal(new RepResult("x", RepOutcome.Success, TimeSpan.FromSeconds(2), 2, TimeSpan.FromSeconds(0.75), 2, 1, 1, 1, 3, TimeSpan.FromSeconds(0.5), "a"),
            r.Finish(12, "x", RepOutcome.Success, "a"));
    }

    [Fact]
    public void Repeek_summary()
    {
        RepResult Rep(RepOutcome o, int peeks, double exposed, int hits) => new("x", o, default, peeks, TimeSpan.FromSeconds(exposed), 1, hits, 0, 0);
        var lines = new RepeekMode().Summarize([Rep(RepOutcome.Success, 2, 1, 1), Rep(RepOutcome.Success, 3, 2, 0), Rep(RepOutcome.Failure, 9, 3, 0)]);
        Assert.Equal(["67% (2 of 3)", "2.5", "2.0 s", "33% (1 of 3)"], lines.Select(l => l.Value));
        Assert.All(new RepeekMode().Summarize([]), l => Assert.Equal("-", l.Value));
    }

    // ---- mode ----

    private sealed class Rep(params bool[] alive) : IRepContext
    {
        private sealed class Bot(string spot, bool alive) : IPracticeBot
        {
            public string SpotId => spot;
            public bool IsAlive => alive;
        }
        public RepOutcome? Ended;
        public List<string> Shown = [];
        public ArenaDefinition Arena { get; init; } = RulesTests.Arena("x", Spot("a"));
        public ModeSettings Settings { get; init; } = new();
        public TimeSpan Elapsed => default;
        public PlayerSpawn Spawn => Arena.PlayerSpawns[0];
        public Vec3 PlayerPosition { get; set; }
        public int ZonesEntered { get; set; }
        public object? State { get; set; }
        public void RestartRep() { }
        public IRandom Random { get; init; } = new SeededRandom(1);
        public void Show(string text) => Shown.Add(text);
        public IReadOnlyList<IPracticeBot> Bots { get; } = alive.Select((a, i) => new Bot(((char)('a' + i)).ToString(), a)).ToList();
        public void EndRep(RepOutcome outcome) => Ended ??= outcome;
    }

    [Fact]
    public void Repeek_ends_when_all_bots_or_the_player_die()
    {
        var mode = new RepeekMode();
        var rep = new Rep(false, true);
        mode.OnBotKilled(rep, rep.Bots[0], new("ak47", true));
        Assert.Null(rep.Ended);
        mode.OnPlayerDied(rep, rep.Bots[1]);
        Assert.Equal(RepOutcome.Failure, rep.Ended);
        rep = new Rep(false);
        mode.OnBotKilled(rep, rep.Bots[0], new("ak47", true));
        Assert.Equal(RepOutcome.Success, rep.Ended);
    }

    [Fact]
    public void Registry_refuses_other_versions_and_duplicates()
    {
        var registry = new ModeRegistry();
        var mode = new RepeekMode();
        Assert.Contains("version", Assert.Throws<InvalidOperationException>(() => registry.Register(mode, PeekLabApi.Major + 1)).Message);
        registry.Register(mode);
        Assert.Throws<InvalidOperationException>(() => registry.Register(new RepeekMode()));
        Assert.Same(mode, registry.Find("REPEEK"));
        var removed = 0;
        registry.Removing += _ => removed++;
        registry.Unregister(new RepeekMode());
        registry.Unregister(mode);
        Assert.Equal(1, removed);
        Assert.Null(registry.Find("repeek"));
    }
}
