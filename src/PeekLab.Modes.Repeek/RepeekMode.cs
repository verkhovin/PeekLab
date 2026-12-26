using PeekLab.Api;

namespace PeekLab.Modes.Repeek;

/// <summary>One static bot holds an angle. Peek as often as you like, then take the fight.</summary>
public sealed class RepeekMode : IPracticeMode
{
    public string Id => "repeek";
    public string DisplayName => "Re-peek";
    public string Description => "Peek a bot that holds an angle, then take the fight.";
    public bool Uses(string setting) => setting is not ("spotShare" or "swingShare" or "areaRadius" or "showRoute" or "maxActiveSwingers" or "peekGapMinMs" or "peekGapMaxMs" or "doublePeekChance"
        or "swingMinMs" or "swingMaxMs" or "jiggleMinMs" or "jiggleMaxMs" or "jiggleChance" or "slideChance");
    public ModeSettings Defaults { get; } = new() { BotCount = 1 };

    public RepPlan PlanRep(RepRequest request) => new(
        request.Random.Pick(request.Arena.PlayerSpawns),
        request.Random.PickSpots(request.Arena.Leaders(), request.Settings.BotCount, request.PreviousSpots).WithPartners(request.Arena)
            .Select(spot => new BotPlan(spot, Swings: spot.IsPartner(), Waits: spot.IsPartner())).ToList());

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
            StatLine.Percent("Success", wins.Count, reps.Count),
            StatLine.Average("Peeks before the kill", wins.Select(r => (double)r.Peeks)),
            StatLine.Average("Time exposed", reps.Select(r => r.Exposed.TotalSeconds), " s"),
            StatLine.Percent("First bullet hits", reps.Sum(r => r.FirstBulletHits), reps.Sum(r => r.FirstBullets)),
        ];
    }
}
