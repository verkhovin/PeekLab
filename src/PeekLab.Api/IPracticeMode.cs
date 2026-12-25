namespace PeekLab.Api;

/// <summary>
/// A practice mode. Experimental until Re-peek, Hold and Clear all work on it.
/// One instance serves every session, so keep per-session state out of it.
/// </summary>
public interface IPracticeMode
{
    /// <summary>Used in commands and files, for example "repeek".</summary>
    string Id { get; }
    string DisplayName { get; }
    ModeSettings Defaults { get; }

    /// <summary>Chooses the player spawn and the bots for one rep.</summary>
    RepPlan PlanRep(RepRequest request);

    void OnRepStarted(IRepContext rep) { }
    /// <summary>A bot sees the player. The first sighting in a rep is number 1.</summary>
    void OnBotSpotted(IRepContext rep, IPracticeBot bot, int sightingNumber) { }
    void OnBotKilled(IRepContext rep, IPracticeBot bot, KillInfo kill) { }
    /// <summary>The killer is null when no bot of this rep did it.</summary>
    void OnPlayerDied(IRepContext rep, IPracticeBot? killer) { }
    void OnTick(IRepContext rep, TimeSpan elapsed) { }
    void OnRepEnded(IRepContext rep, RepResult result) { }

    /// <summary>Turns finished reps into the lines shown to the player.</summary>
    IReadOnlyList<StatLine> Summarize(IReadOnlyList<RepResult> reps);
}

/// <param name="PreviousSpots">Spot IDs of the last rep, if it used the same arena.</param>
public sealed record RepRequest(
    ArenaDefinition Arena, ModeSettings Settings, IRandom Random, IReadOnlyCollection<string> PreviousSpots);

public sealed record RepPlan(PlayerSpawn PlayerSpawn, IReadOnlyList<BotPlan> Bots);

/// <param name="Swings">True needs swing data on the spot.</param>
public sealed record BotPlan(BotSpot Spot, bool Swings);

public interface IRepContext
{
    ArenaDefinition Arena { get; }
    ModeSettings Settings { get; }
    TimeSpan Elapsed { get; }
    IReadOnlyList<IPracticeBot> Bots { get; }
    /// <summary>Ends the rep. Only the first call in a rep counts.</summary>
    void EndRep(RepOutcome outcome);
}

public interface IPracticeBot
{
    string SpotId { get; }
    bool IsAlive { get; }
}

public sealed record KillInfo(string Weapon, bool Headshot);

public enum RepOutcome { Success, Failure }

/// <param name="Peeks">How many times a bot saw the player.</param>
/// <param name="Exposed">Total time that a living bot could see the player.</param>
/// <param name="FirstBullets">Peeks in which the player fired.</param>
/// <param name="FirstBulletHits">Peeks in which the first bullet hit.</param>
public sealed record RepResult(
    string ArenaId, RepOutcome Outcome, TimeSpan Duration, int Peeks, TimeSpan Exposed,
    int FirstBullets, int FirstBulletHits, int Kills, int Headshots);

public sealed record StatLine(string Label, string Value);
