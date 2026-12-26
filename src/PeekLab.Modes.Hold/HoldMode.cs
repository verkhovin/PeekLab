using PeekLab.Api;

namespace PeekLab.Modes.Hold;

/// <summary>Hold a position while hidden bots swing out at random times.</summary>
public sealed class HoldMode : IPracticeMode
{
    private static readonly TimeSpan MayLeaveFor = TimeSpan.FromSeconds(2);

    public string Id => "hold";
    public string DisplayName => "Hold";
    public string Description => "Hold a position while hidden bots swing out.";
    public bool Uses(string setting) => setting is not ("spotShare" or "swingShare" or "showRoute");
    public ModeSettings Defaults { get; } = new() { BotCount = 4 };

    public string? Problem(ArenaDefinition arena) =>
        arena.BotSpots.All(s => s.Swing is null) ? "Hold needs at least one bot spot with swing data"
        : arena.BotSpots.FirstOrDefault(s => s.IsPartner() && arena.BotSpots.Any(l => l.Id == s.Swing!.AfterDeathOf && l.Swing is null)) is { } partner
            ? $"Hold needs a swing on bot '{partner.Swing!.AfterDeathOf}', because '{partner.Id}' waits for it"
        : null;

    public RepPlan PlanRep(RepRequest request) => new(
        request.Random.Pick(request.Arena.PlayerSpawns),
        request.Random.PickSpots(request.Arena.Leaders().Where(s => s.Swing is not null).ToList(), request.Settings.BotCount, request.PreviousSpots)
            .WithPartners(request.Arena).Select(spot => new BotPlan(spot, Swings: true, Waits: spot.IsPartner())).ToList());

    public void OnTick(IRepContext rep, TimeSpan elapsed)
    {
        if ((rep.PlayerPosition - rep.Spawn.Position).FlatLength <= rep.Settings.AreaRadius) rep.State = null;
        else if (rep.State is not TimeSpan left)
        {
            rep.State = elapsed;
            rep.Show("Go back to your position");
        }
        else if (elapsed - left > MayLeaveFor) rep.RestartRep();
    }

    public void OnBotKilled(IRepContext rep, IPracticeBot bot, KillInfo kill)
    {
        if (rep.Bots.All(b => !b.IsAlive)) rep.EndRep(RepOutcome.Success);
    }

    public void OnPlayerDied(IRepContext rep, IPracticeBot? killer) => rep.EndRep(RepOutcome.Failure);

    public IReadOnlyList<StatLine> Summarize(IReadOnlyList<RepResult> reps)
    {
        var kills = reps.Sum(r => r.Kills);
        return
        [
            StatLine.Percent("Success", reps.Count(r => r.Outcome == RepOutcome.Success), reps.Count),
            new("Kills", $"{kills}"),
            new("Deaths", $"{reps.Count(r => r.Outcome == RepOutcome.Failure)}"),
            StatLine.Percent("Headshots", reps.Sum(r => r.Headshots), kills),
            StatLine.Average("Time to kill", kills == 0 ? [] : [reps.Sum(r => r.KillTime.TotalSeconds) / kills], " s"),
            StatLine.Percent("Multi-kill reps", reps.Count(r => r.Kills > 1), reps.Count),
        ];
    }
}
