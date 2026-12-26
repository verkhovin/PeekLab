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
    /// <summary>One short sentence for the control panel.</summary>
    string Description => "";
    ModeSettings Defaults { get; }
    /// <summary>Whether a setting does anything in this mode. The control panel hides the others.</summary>
    /// <param name="setting">A name as in files and commands, for example "spotShare".</param>
    bool Uses(string setting) => true;

    /// <summary>Says why this mode cannot use an arena, or returns null when it can.</summary>
    string? Problem(ArenaDefinition arena) => null;

    /// <summary>Chooses the player spawn and the bots for one rep.</summary>
    RepPlan PlanRep(RepRequest request);

    void OnRepStarted(IRepContext rep) { }
    /// <summary>A bot sees the player. The first sighting in a rep is number 1.</summary>
    void OnBotSpotted(IRepContext rep, IPracticeBot bot, int sightingNumber) { }
    void OnBotKilled(IRepContext rep, IPracticeBot bot, KillInfo kill) { }
    /// <summary>The killer is null when no bot of this rep did it.</summary>
    void OnPlayerDied(IRepContext rep, IPracticeBot? killer) { }
    /// <summary>
    /// The player entered a route zone for the first time in this rep. Zones that were passed by count as entered first,
    /// so the calls always come in order.
    /// </summary>
    void OnZoneEntered(IRepContext rep, int zoneIndex) { }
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
/// <param name="Waits">A swinging bot stays hidden until <see cref="IPracticeBot.Activate"/>. The core does that for a partner when its leader dies.</param>
/// <param name="OnCall">The mode decides about every swing: the bot also waits again after it came back.</param>
public sealed record BotPlan(BotSpot Spot, bool Swings, bool Waits = false, bool OnCall = false);

public interface IRepContext
{
    ArenaDefinition Arena { get; }
    ModeSettings Settings { get; }
    TimeSpan Elapsed { get; }
    /// <summary>Where the player started this rep.</summary>
    PlayerSpawn Spawn { get; }
    Vec3 PlayerPosition { get; }
    /// <summary>How many route zones the player has reached.</summary>
    int ZonesEntered { get; }
    /// <summary>Anything the mode wants to remember during this rep.</summary>
    object? State { get; set; }
    IReadOnlyList<IPracticeBot> Bots { get; }
    IRandom Random { get; }
    /// <summary>Ends the rep. Only the first call in a rep counts.</summary>
    void EndRep(RepOutcome outcome);
    /// <summary>Plays the same rep again. This one does not count.</summary>
    void RestartRep();
    /// <summary>Shows a short message to the player.</summary>
    void Show(string text);
}

public interface IPracticeBot
{
    string SpotId { get; }
    bool IsAlive { get; }
    /// <summary>A bot on call that is hidden and waits. It is not ready while it swings, fights or walks back.</summary>
    bool IsReady { get; }
    /// <summary>A bot that swings when the mode says so.</summary>
    bool IsOnCall { get; }
    /// <summary>Lets a waiting bot start to swing.</summary>
    /// <param name="after">Null means the random wait of its spot.</param>
    void Activate(TimeSpan? after = null);
}

public sealed record KillInfo(string Weapon, bool Headshot);

public enum RepOutcome { Success, Failure }

/// <param name="Peeks">How many times a bot saw the player.</param>
/// <param name="Exposed">Total time that a living bot could see the player.</param>
/// <param name="FirstBullets">Peeks in which the player fired.</param>
/// <param name="FirstBulletHits">Peeks in which the first bullet hit.</param>
/// <param name="Bots">Bots in this rep.</param>
/// <param name="KillTime">For each kill, how long that bot had been in view. Added up.</param>
/// <param name="KilledBy">The spot of the bot that killed the player, if one did.</param>
public sealed record RepResult(
    string ArenaId, RepOutcome Outcome, TimeSpan Duration, int Peeks, TimeSpan Exposed,
    int FirstBullets, int FirstBulletHits, int Kills, int Headshots,
    int Bots = 1, TimeSpan KillTime = default, string? KilledBy = null);

public sealed record StatLine(string Label, string Value)
{
    /// <summary>For example "67% (2 of 3)", or "-" when there is nothing to count.</summary>
    public static StatLine Percent(string label, int part, int all) =>
        new(label, all == 0 ? "-" : $"{100.0 * part / all:F0}% ({part} of {all})");

    /// <summary>The average with one digit, or "-" when there is nothing to count.</summary>
    public static StatLine Average(string label, IEnumerable<double> values, string unit = "") =>
        new(label, values.ToList() is { Count: > 0 } list ? FormattableString.Invariant($"{list.Average():F1}{unit}") : "-");
}
