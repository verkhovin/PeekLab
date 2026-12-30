namespace PeekLab.Api;

public enum Ammo
{
    /// <summary>The magazine stays full, so there is no reloading.</summary>
    Endless,
    /// <summary>The magazine gets empty, but there are always bullets to reload.</summary>
    Reload,
    /// <summary>Full at the start of a rep, and then like in a match.</summary>
    Limited,
}

public enum Armour
{
    /// <summary>Kevlar and a helmet.</summary>
    Helmet,
    Kevlar,
    None,
}

/// <summary>Every setting of a mode, with the default values. Times are in milliseconds.</summary>
public sealed record ModeSettings
{
    /// <summary>From first seeing the player to the first shot.</summary>
    public int ReactionMs { get; init; } = 600;
    /// <summary>The same, for later sightings in one rep.</summary>
    public int RepeekReactionMs { get; init; } = 400;
    public int ReactionSpreadMs { get; init; } = 100;
    public float AimErrorDeg { get; init; } = 2f;
    /// <summary>How late a bot notices that the player stops or turns.</summary>
    public int TrackingDelayMs { get; init; } = 160;
    /// <summary>Time between the bot's shots while it sees the player. Much less than 400 lets recoil build up.</summary>
    public int ShotIntervalMs { get; init; } = 400;
    /// <summary>The most bots in a rep, without partners. 0 means every bot that the arena wants.</summary>
    public int BotCount { get; init; }
    /// <summary>How far the player may go from the start, for modes that hold a position.</summary>
    public int AreaRadius { get; init; } = 150;
    /// <summary>Draws the marks of the mode on the ground: the route, or the area to hold.</summary>
    public bool ShowRoute { get; init; } = true;
    public int MaxActiveSwingers { get; init; } = 2;
    /// <summary>From one peek to the next, when several bots can come.</summary>
    public int PeekGapMinMs { get; init; } = 300;
    public int PeekGapMaxMs { get; init; } = 1500;
    /// <summary>How often a second bot comes out with the first.</summary>
    public float DoublePeekChance { get; init; } = 0.3f;
    /// <summary>How often a bot that is near comes out right after a kill, when the arena names no partner for it.</summary>
    public float TradeChance { get; init; }
    /// <summary>How long a wide swing goes on after the bot and the player see each other. Then the bot brakes and fights.</summary>
    public int SwingMinMs { get; init; } = 50;
    public int SwingMaxMs { get; init; } = 400;
    /// <summary>The same for a quick peek. Then the bot stops, shoots a few bullets and goes back.</summary>
    public int QuickMinMs { get; init; } = 50;
    public int QuickMaxMs { get; init; } = 150;
    /// <summary>Of all swings, also when a spot allows only some styles. Never two bots at once.</summary>
    public float JiggleChance { get; init; } = 0.08f;
    /// <summary>For spots that allow it. More often than pros do it, so that there is something to practice.</summary>
    public float SlideChance { get; init; } = 0.2f;
    public float QuickChance { get; init; } = 0.1f;
    public float StrafeChance { get; init; } = 0.15f;
    /// <summary>How many of the wide swings go on far into the open.</summary>
    public float FarSwingChance { get; init; } = 0.25f;
    /// <summary>How often a standing bot crouches shortly after its first shot.</summary>
    public float CrouchChance { get; init; } = 0.4f;
    /// <summary>How often a bot with an automatic weapon fights in bursts, like pros mostly do, and not with single shots.</summary>
    public float BurstChance { get; init; } = 0.8f;
    /// <summary>How often a bot steps to the side between two bursts.</summary>
    public float DodgeChance { get; init; } = 0.5f;
    public bool HeadshotOnly { get; init; }
    /// <summary>The ammo of the player. Bots never run out.</summary>
    public Ammo Ammo { get; init; } = Ammo.Endless;
    public Armour PlayerArmour { get; init; } = Armour.Helmet;
    public Armour BotArmour { get; init; } = Armour.Helmet;
    public string PlayerWeapon { get; init; } = "ak47";
    public string BotWeapon { get; init; } = "ak47";
    /// <summary>Reps of one arena before moving on. 0 means endless.</summary>
    public int RepeatCount { get; init; } = 1;
    public bool ShuffleArenas { get; init; } = true;
}
