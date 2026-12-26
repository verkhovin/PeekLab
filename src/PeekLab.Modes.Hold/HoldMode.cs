using PeekLab.Api;

namespace PeekLab.Modes.Hold;

/// <summary>
/// Hold a position while hidden bots swing out. The mode decides who comes and when, so that the player is always under
/// pressure: a new peek soon after the last one, and sometimes two at once.
/// </summary>
public sealed class HoldMode : IPracticeMode
{
    // The first peek does not come at once, and two that come together are not exactly even.
    private const double FirstMinMs = 400, FirstMaxMs = 1200, TogetherMaxMs = 250;

    private sealed class Pace { public double NextAt; public string? Last; }

    public string Id => "hold";
    public string DisplayName => "Hold";
    public string Description => "Hold a position while hidden bots swing out.";
    public bool Uses(string setting) => setting is not ("spotShare" or "swingShare");
    public ModeSettings Defaults { get; } = new() { BotCount = 4 };

    public string? Problem(ArenaDefinition arena) =>
        arena.BotSpots.All(s => s.Swing is null) ? "Hold needs at least one bot spot with swing data"
        : arena.BotSpots.FirstOrDefault(s => s.IsPartner() && arena.BotSpots.Any(l => l.Id == s.Swing!.AfterDeathOf && l.Swing is null)) is { } partner
            ? $"Hold needs a swing on bot '{partner.Swing!.AfterDeathOf}', because '{partner.Id}' waits for it"
        : null;

    public RepPlan PlanRep(RepRequest request) => new(
        request.Random.Pick(request.Arena.PlayerSpawns),
        request.Random.PickSpots(request.Arena.Leaders().Where(s => s.Swing is not null).ToList(), request.Settings.BotCount, request.PreviousSpots)
            .WithPartners(request.Arena).Select(spot => new BotPlan(spot, Swings: true, Waits: spot.IsPartner(), OnCall: !spot.IsPartner())).ToList());

    public void OnTick(IRepContext rep, TimeSpan elapsed)
    {
        var (now, settings, random) = (elapsed.TotalMilliseconds, rep.Settings, rep.Random);
        if (rep.State is not Pace pace) rep.State = pace = new() { NextAt = now + random.Range(FirstMinMs, FirstMaxMs) };
        var free = settings.MaxActiveSwingers - rep.Bots.Count(b => b.IsAlive && b.IsOnCall && !b.IsReady);
        // Somebody has to leave first, and then the next one still takes a moment.
        if (free <= 0) pace.NextAt = Math.Max(pace.NextAt, now + settings.PeekGapMinMs);
        if (now < pace.NextAt) return;
        var ready = rep.Bots.Where(b => b.IsAlive && b.IsReady).ToList();
        if (ready.Count == 0) return;

        var first = Take();
        first.Activate(TimeSpan.Zero);
        if (free > 1 && ready.Count > 0 && random.Next() < settings.DoublePeekChance) Take().Activate(TimeSpan.FromMilliseconds(random.Range(0, TogetherMaxMs)));
        pace.NextAt = now + random.Range(settings.PeekGapMinMs, settings.PeekGapMaxMs);

        // Not the same one twice in a row when there is a choice.
        IPracticeBot Take()
        {
            var others = ready.Where(b => b.SpotId != pace.Last).ToList();
            var bot = random.Pick(others.Count > 0 ? others : ready);
            ready.Remove(bot);
            pace.Last = bot.SpotId;
            return bot;
        }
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
