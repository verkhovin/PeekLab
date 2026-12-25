using PeekLab.Api;

namespace PeekLab.Modes.Repeek;

/// <summary>One static bot holds an angle. Peek as often as you like, then take the fight.</summary>
public sealed class RepeekMode : IPracticeMode
{
    public string Id => "repeek";
    public string DisplayName => "Re-peek";
    public ModeSettings Defaults { get; } = new() { BotCount = 1 };

    public RepPlan PlanRep(RepRequest request) => new(
        request.Random.Pick(request.Arena.PlayerSpawns),
        request.Random.PickSpots(request.Arena.BotSpots, request.Settings.BotCount, request.PreviousSpots)
            .Select(spot => new BotPlan(spot, Swings: false)).ToList());

    public void OnBotKilled(IRepContext rep, IPracticeBot bot, KillInfo kill)
    {
        if (rep.Bots.All(b => !b.IsAlive)) rep.EndRep(RepOutcome.Success);
    }

    public void OnPlayerDied(IRepContext rep, IPracticeBot? killer) => rep.EndRep(RepOutcome.Failure);

    public IReadOnlyList<StatLine> Summarize(IReadOnlyList<RepResult> reps)
    {
        var wins = reps.Where(r => r.Outcome == RepOutcome.Success).ToList();
        return
        [
            new("Success", Percent(wins.Count, reps.Count)),
            new("Peeks before the kill", wins.Count == 0 ? "-" : FormattableString.Invariant($"{wins.Average(r => r.Peeks):F1}")),
            new("Time exposed", reps.Count == 0 ? "-" : FormattableString.Invariant($"{reps.Average(r => r.Exposed.TotalSeconds):F1} s")),
            new("First bullet hits", Percent(reps.Sum(r => r.FirstBulletHits), reps.Sum(r => r.FirstBullets))),
        ];
    }

    private static string Percent(int part, int all) => all == 0 ? "-" : $"{100.0 * part / all:F0}% ({part} of {all})";
}
