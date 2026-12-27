using PeekLab.Api;

namespace PeekLab.Modes.Clear;

/// <summary>Clear a path from zone to zone. Nearly every bot of the arena plays, and those with a swing come out on the way.</summary>
public sealed class ClearMode : IPracticeMode
{
    public string Id => "clear";
    public string DisplayName => "Clear";
    public string Description => "Follow a route and clear every angle.";
    public bool Uses(string setting) => setting is not ("botCount" or "areaRadius");
    public ModeSettings Defaults { get; } = new() { TradeChance = 0.8f };

    public string? Problem(ArenaDefinition arena) => arena.Route.Count > 0 ? null : "Clear needs a route";

    public RepPlan PlanRep(RepRequest request) => new(
        request.Random.Pick(request.Arena.PlayerSpawns),
        request.Random.MostOf(request.Arena, request.Settings.SpotShare).Select(s => new BotPlan(s, Swings: s.Swing is not null)).ToList());

    public void OnZoneEntered(IRepContext rep, int zoneIndex)
    {
        if (zoneIndex < rep.Arena.Route.Count - 1) return;
        if (rep.Bots.Count(b => b.IsAlive) is var left and > 0) rep.Show($"End of the route. {left} still alive");
        EndIfClear(rep);
    }

    public void OnBotKilled(IRepContext rep, IPracticeBot bot, KillInfo kill)
    {
        EndIfClear(rep);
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
