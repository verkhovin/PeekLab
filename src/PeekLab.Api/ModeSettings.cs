namespace PeekLab.Api;

/// <summary>Every setting of a mode, with the default values. Times are in milliseconds.</summary>
public sealed record ModeSettings
{
    /// <summary>From first seeing the player to the first shot.</summary>
    public int ReactionMs { get; init; } = 450;
    /// <summary>The same, for later sightings in one rep.</summary>
    public int RepeekReactionMs { get; init; } = 250;
    public int ReactionSpreadMs { get; init; } = 60;
    public float AimErrorDeg { get; init; } = 1f;
    /// <summary>Time between the bot's shots while it sees the player. Much less than 400 lets recoil build up.</summary>
    public int ShotIntervalMs { get; init; } = 400;
    public int BotCount { get; init; } = 1;
    public int MaxActiveSwingers { get; init; } = 1;
    public int SwingMinMs { get; init; } = 350;
    public int SwingMaxMs { get; init; } = 900;
    public int JiggleMinMs { get; init; } = 120;
    public int JiggleMaxMs { get; init; } = 250;
    public float JiggleChance { get; init; } = 0.25f;
    public bool HeadshotOnly { get; init; }
    public string PlayerWeapon { get; init; } = "ak47";
    public string BotWeapon { get; init; } = "ak47";
    /// <summary>Reps of one arena before moving on. 0 means endless.</summary>
    public int RepeatCount { get; init; } = 1;
    public bool ShuffleArenas { get; init; } = true;
}
