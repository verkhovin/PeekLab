using PeekLab.Api;

namespace PeekLab.Modes.Clear;

/// <summary>
/// Clear a path from zone to zone. Some bots hold an angle, and the others swing when the player comes near. The mode keeps
/// up the pressure: two that are close to each other often come together, and a kill brings the next one out.
/// </summary>
public sealed class ClearMode : IPracticeMode
{
    public string Id => "clear";
    public string DisplayName => "Clear";
    public string Description => "Follow a route and clear every angle.";
    public bool Uses(string setting) => setting is not ("botCount" or "areaRadius" or "doublePeekChance");
    public ModeSettings Defaults { get; } = new() { SwingShare = 0.6f };

    public string? Problem(ArenaDefinition arena) => arena.Route.Count > 0 ? null : "Clear needs a route";

    public RepPlan PlanRep(RepRequest request)
    {
        var (arena, settings, random) = (request.Arena, request.Settings, request.Random);
        var spawn = random.Pick(arena.PlayerSpawns);
        var leaders = arena.Leaders();
        var count = Share(leaders.Count, settings.SpotShare, 1);
        // A spot with swing data can be completely hidden, so a bot there always swings.
        var swinging = leaders.Where(s => s.Swing is not null).ToList();
        var still = leaders.Where(s => s.Swing is null).ToList();
        var swingers = Math.Clamp(Share(count, settings.SwingShare, 0), Math.Max(0, count - still.Count), Math.Min(count, swinging.Count));
        // Not the previous spots last: a spot that is sure to be empty would not have to be cleared.
        var places = leaders.ToDictionary(s => s.Id, s => Along(arena, spawn, s));
        // Chance alone often leaves half of the way empty, so a pick with a long empty part is made again.
        // A few reps are left to chance. Otherwise the only bot in a part of the way would always be there.
        var tries = random.Next() < LeftToChance ? 1 : Tries;
        List<BotSpot> spots = [];
        for (var (i, shortest) = (0, float.MaxValue); i < tries && shortest > EmptyIsFine; i++)
        {
            var pick = random.PickSpots(swinging, swingers, []).Concat(random.PickSpots(still, count - swingers, [])).ToList();
            var empty = LongestEmpty(pick.Select(s => places[s.Id]));
            if (empty < shortest) (spots, shortest) = (pick, empty);
        }
        return new(spawn, spots.WithPartners(arena).Select(s => new BotPlan(s, Swings: s.Swing is not null,
            Waits: s.IsPartner(), OnCall: s.Swing is not null && !s.IsPartner())).ToList());
    }

    private const int Tries = 20;
    private const float EmptyIsFine = 0.25f;
    private const double LeftToChance = 0.15;

    // Bots that are called within this many units of the route are close enough to come together or to trade.
    private const float Near = 300;
    // An arena from the community must be good practice without any extra settings, so these belong to the mode.
    private const double TogetherChance = 0.6;
    private const double TradeChance = 0.8, TradeMinMs = 200, TradeMaxMs = 700;
    // With the same start and the same speed, a bot with a longer way comes into view later.
    private const double RunSpeed = 225;

    /// <summary>What the mode remembers in one rep.</summary>
    private sealed class Calls
    {
        /// <summary>
        /// The zone that calls each swinging bot. When the arena does not say, it is one shortly before the bot. -1 is the start of the rep.
        /// </summary>
        public required Dictionary<string, int> Zone;
        /// <summary>Two bots that come together.</summary>
        public required Dictionary<string, string> Couple;
        public required float[] Along;
        public readonly HashSet<string> Called = [];
        public double NextAt = double.PositiveInfinity;
    }

    private static Calls CallsOf(IRepContext rep)
    {
        if (rep.State is Calls known) return known;
        var route = rep.Arena.Route;
        var (along, walked, from) = (new float[route.Count], 0f, rep.Spawn.Position);
        for (var i = 0; i < route.Count; i++) (along[i], from) = (walked += (route[i].Position - from).FlatLength, route[i].Position);
        var zone = rep.Bots.Where(b => b.IsOnCall).ToDictionary(b => b.SpotId, b =>
        {
            var listed = route.ToList().FindIndex(z => z.Activates.Contains(b.SpotId));
            if (listed >= 0) return listed;
            var at = Along(rep.Arena, rep.Spawn, rep.Arena.BotSpots.First(s => s.Id == b.SpotId)) * walked;
            return Array.FindLastIndex(along, a => a <= at - Near);
        });

        Dictionary<string, string> couple = [];
        var order = zone.OrderBy(z => z.Value).ThenBy(z => z.Key, StringComparer.Ordinal).ToList();
        for (var i = 1; i < order.Count && rep.Settings.MaxActiveSwingers > 1; i++)
        {
            var ((one, first), (two, second)) = (order[i - 1], order[i]);
            if (first < 0 || couple.ContainsKey(one) || along[second] - along[first] > Near) continue;
            // In one zone they always come together, so that the maker of an arena can decide it.
            if (first != second && rep.Random.Next() >= TogetherChance) continue;
            (couple[one], couple[two]) = (two, one);
            // Both wait for the second zone. The first one can still be seen from there.
            zone[one] = second;
        }
        var calls = new Calls { Zone = zone, Couple = couple, Along = along };
        rep.State = calls;
        return calls;
    }

    /// <summary>Calls a bot, and the one that comes with it. How far away they are makes no difference.</summary>
    private static void Call(IRepContext rep, Calls calls, IPracticeBot bot, double? waitMs = null)
    {
        calls.Called.Add(bot.SpotId);
        var other = calls.Couple.TryGetValue(bot.SpotId, out var id) ? rep.Bots.FirstOrDefault(b => b.SpotId == id && b.IsAlive && b.IsReady) : null;
        if (other is null) { bot.Activate(waitMs is { } ms ? TimeSpan.FromMilliseconds(ms) : null); return; }
        calls.Called.Add(other.SpotId);
        var (one, two) = (SwingOf(rep, bot), SwingOf(rep, other));
        var wait = waitMs ?? rep.Random.Range(one.MinDelayMs, one.MaxDelayMs);
        var longest = Math.Max(one.MaxDistance, two.MaxDistance);
        bot.Activate(TimeSpan.FromSeconds(wait / 1000 + (longest - one.MaxDistance) / RunSpeed));
        other.Activate(TimeSpan.FromSeconds(wait / 1000 + (longest - two.MaxDistance) / RunSpeed));
    }

    private static SwingData SwingOf(IRepContext rep, IPracticeBot bot) => rep.Arena.BotSpots.First(s => s.Id == bot.SpotId).Swing!;

    public void OnRepStarted(IRepContext rep)
    {
        var calls = CallsOf(rep);
        foreach (var bot in rep.Bots.Where(b => calls.Zone.GetValueOrDefault(b.SpotId, 0) < 0)) Call(rep, calls, bot);
    }

    /// <summary>A bot that was called and went back into cover comes again.</summary>
    public void OnTick(IRepContext rep, TimeSpan elapsed)
    {
        var (now, calls, settings) = (elapsed.TotalMilliseconds, CallsOf(rep), rep.Settings);
        var ready = rep.Bots.Where(b => b.IsAlive && b.IsReady && calls.Called.Contains(b.SpotId)).ToList();
        if (ready.Count == 0) { calls.NextAt = double.PositiveInfinity; return; }
        if (double.IsPositiveInfinity(calls.NextAt)) calls.NextAt = now + rep.Random.Range(settings.PeekGapMinMs, settings.PeekGapMaxMs);
        if (now < calls.NextAt || rep.Bots.Count(b => b.IsAlive && b.IsOnCall && !b.IsReady) >= settings.MaxActiveSwingers) return;
        // The latest zone first, because the player has often left the view of the others.
        Call(rep, calls, ready.MaxBy(b => calls.Zone[b.SpotId])!, 0);
        calls.NextAt = double.PositiveInfinity;
    }

    /// <summary>Somebody near trades the kill. A partner from the arena file does that by itself.</summary>
    private static void Trade(IRepContext rep, IPracticeBot dead)
    {
        if (rep.Arena.BotSpots.Any(s => s.Swing?.AfterDeathOf == dead.SpotId) || rep.Random.Next() >= TradeChance) return;
        var calls = CallsOf(rep);
        var walked = rep.ZonesEntered > 0 ? calls.Along[rep.ZonesEntered - 1] : 0;
        var next = rep.Bots.Where(b => b.IsAlive && b.IsReady && b.IsOnCall && (calls.Called.Contains(b.SpotId)
                || calls.Zone[b.SpotId] is var z and >= 0 && calls.Along[z] - walked <= Near))
            .MaxBy(b => (calls.Called.Contains(b.SpotId), calls.Zone[b.SpotId]));
        if (next is not null) Call(rep, calls, next, rep.Random.Range(TradeMinMs, TradeMaxMs));
    }

    /// <summary>The longest part of the route without a bot, when each bot is somewhere from 0 at the start to 1 at the end.</summary>
    private static float LongestEmpty(IEnumerable<float> places)
    {
        var (last, longest) = (0f, 0f);
        foreach (var at in places.Append(1).Order()) (longest, last) = (Math.Max(longest, at - last), at);
        return longest;
    }

    /// <summary>About where on the route the player meets a bot, from 0 to 1: at the zone that calls it, or where the route is closest.</summary>
    private static float Along(ArenaDefinition arena, PlayerSpawn spawn, BotSpot spot)
    {
        var (from, walked, best, at) = (spawn.Position, 0f, float.MaxValue, 0f);
        float? called = null;
        foreach (var zone in arena.Route)
        {
            var (way, to) = (zone.Position - from, spot.Position - from);
            var length = way.FlatLength;
            var share = length < 1 ? 0 : Math.Clamp((to.X * way.X + to.Y * way.Y) / (length * length), 0, 1);
            var away = new Vec3(to.X - way.X * share, to.Y - way.Y * share, 0).FlatLength;
            if (away < best) (best, at) = (away, walked + length * share);
            walked += length;
            if (zone.Activates.Contains(spot.Id)) called ??= walked;
            from = zone.Position;
        }
        return walked < 1 ? 0 : (called ?? at) / walked;
    }

    private static int Share(int all, float share, int min) =>
        Math.Clamp((int)MathF.Round(all * share, MidpointRounding.AwayFromZero), min, PeekLabApi.MaxBots);

    public void OnZoneEntered(IRepContext rep, int zoneIndex)
    {
        var calls = CallsOf(rep);
        foreach (var bot in rep.Bots.Where(b => b.IsAlive && b.IsReady && !calls.Called.Contains(b.SpotId) && calls.Zone.GetValueOrDefault(b.SpotId, -1) == zoneIndex).ToList())
            if (bot.IsReady) Call(rep, calls, bot);
        if (zoneIndex < rep.Arena.Route.Count - 1) return;
        if (rep.Bots.Count(b => b.IsAlive) is var left and > 0) rep.Show($"End of the route. {left} still alive");
        EndIfClear(rep);
    }

    public void OnBotKilled(IRepContext rep, IPracticeBot bot, KillInfo kill)
    {
        EndIfClear(rep);
        Trade(rep, bot);
        if (rep.ZonesEntered < rep.Arena.Route.Count && rep.Bots.All(b => !b.IsAlive)) rep.Show("All clear. Go to the end of the route");
    }

    public void OnPlayerDied(IRepContext rep, IPracticeBot? killer) => rep.EndRep(RepOutcome.Failure);

    private static void EndIfClear(IRepContext rep)
    {
        if (rep.ZonesEntered == rep.Arena.Route.Count && rep.Bots.All(b => !b.IsAlive)) rep.EndRep(RepOutcome.Success);
    }

    public IReadOnlyList<StatLine> Summarize(IReadOnlyList<RepResult> reps)
    {
        var wins = reps.Where(r => r.Outcome == RepOutcome.Success).ToList();
        var deaths = reps.Where(r => r.KilledBy is not null).GroupBy(r => $"{r.ArenaId}/{r.KilledBy}")
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(3).Select(g => $"{g.Key} {g.Count()}x").ToList();
        return
        [
            StatLine.Percent("Success", wins.Count, reps.Count),
            StatLine.Average("Clear time", wins.Select(r => r.Duration.TotalSeconds), " s"),
            StatLine.Percent("Bots killed", reps.Sum(r => r.Kills), reps.Sum(r => r.Bots)),
            StatLine.Percent("First bullet hits", reps.Sum(r => r.FirstBulletHits), reps.Sum(r => r.FirstBullets)),
            new("Died most to", deaths.Count == 0 ? "-" : string.Join(", ", deaths)),
        ];
    }
}
