using System.Globalization;
using PeekLab.Api;

namespace PeekLab.Domain;

public enum SettingKind { Whole, Number, Switch, Weapon, Choice }

/// <summary>One of the values that a setting can have.</summary>
public sealed record Option(string Value, string Label);

/// <summary>One setting that files, commands and the control panel can change by name.</summary>
/// <param name="Label">What the player reads.</param>
/// <param name="Group">Settings with the same group are shown together.</param>
/// <param name="Unit">Shown after the value.</param>
/// <param name="Help">What it does, when the label is not enough.</param>
/// <param name="Options">Only for a choice.</param>
public sealed record Setting(
    string Name, SettingKind Kind, string Group, string Label, string Unit, double Min, double Max,
    Func<ModeSettings, string> Read, Func<ModeSettings, string, ModeSettings?> Write, string Allowed,
    string Help = "", IReadOnlyList<Option>? Options = null);

public static class Settings
{
    /// <summary>Only these can be used, so a file can never make the server create something else.</summary>
    public static readonly IReadOnlyList<string> Weapons =
    [
        "ak47", "m4a1", "m4a1_silencer", "aug", "sg556", "famas", "galilar", "awp", "ssg08", "scar20", "g3sg1",
        "glock", "usp_silencer", "hkp2000", "p250", "fiveseven", "tec9", "cz75a", "elite", "deagle", "revolver",
        "mac10", "mp9", "mp7", "mp5sd", "ump45", "p90", "bizon", "nova", "xm1014", "mag7", "sawedoff", "m249", "negev",
    ];

    /// <summary>Whether a weapon goes on shooting while the button is down, so that a burst makes sense.</summary>
    public static bool IsAutomatic(string weapon) => weapon is "ak47" or "m4a1" or "m4a1_silencer" or "aug" or "sg556" or "famas" or "galilar"
        or "cz75a" or "mac10" or "mp9" or "mp7" or "mp5sd" or "ump45" or "p90" or "bizon" or "m249" or "negev";

    private static readonly (Armour, string)[] Armours = [(Armour.Helmet, "Kevlar and helmet"), (Armour.Kevlar, "Kevlar only"), (Armour.None, "None")];

    public static readonly IReadOnlyList<Setting> All =
    [
        Int("reactionMs", "Skill", "First reaction", "ms", 0, 5000, s => s.ReactionMs, (s, v) => s with { ReactionMs = v },
            "From first seeing you to the first shot"),
        Int("repeekReactionMs", "Skill", "Later reactions", "ms", 0, 5000, s => s.RepeekReactionMs, (s, v) => s with { RepeekReactionMs = v },
            "When a bot sees you again in the same rep"),
        Int("reactionSpreadMs", "Skill", "Random change in reaction", "ms", 0, 1000, s => s.ReactionSpreadMs, (s, v) => s with { ReactionSpreadMs = v },
            "Each reaction is this much faster or slower"),
        Float("aimErrorDeg", "Skill", "Aim error", "degrees", 0, 20, s => s.AimErrorDeg, (s, v) => s with { AimErrorDeg = v },
            "How far off a bot can aim. 0 is perfect aim"),
        Int("trackingDelayMs", "Skill", "Delay in following you", "ms", 0, 1000, s => s.TrackingDelayMs, (s, v) => s with { TrackingDelayMs = v },
            "How late a bot notices that you stop or turn"),
        Int("shotIntervalMs", "Behaviour", "Time between single shots", "ms", 60, 5000, s => s.ShotIntervalMs, (s, v) => s with { ShotIntervalMs = v }),
        Int("botCount", "Situation", "Most bots, 0 is all", "", 0, PeekLabApi.MaxBots, s => s.BotCount, (s, v) => s with { BotCount = v }),
        Int("areaRadius", "Situation", "Size of your area", "units", 32, 2000, s => s.AreaRadius, (s, v) => s with { AreaRadius = v }),
        Bool("showRoute", "Situation", "Show the route or your area", s => s.ShowRoute, (s, v) => s with { ShowRoute = v }),
        Int("maxActiveSwingers", "Situation", "Bots swinging at once", "", 1, 9, s => s.MaxActiveSwingers, (s, v) => s with { MaxActiveSwingers = v },
            "More of them make it harder"),
        Int("peekGapMinMs", "Situation", "Shortest time between peeks", "ms", 0, 20000, s => s.PeekGapMinMs, (s, v) => s with { PeekGapMinMs = v }),
        Int("peekGapMaxMs", "Situation", "Longest time between peeks", "ms", 0, 20000, s => s.PeekGapMaxMs, (s, v) => s with { PeekGapMaxMs = v }),
        Float("doublePeekChance", "Situation", "Chance that two peek together", "", 0, 1, s => s.DoublePeekChance, (s, v) => s with { DoublePeekChance = v }),
        Float("tradeChance", "Situation", "Chance that a kill is traded", "", 0, 1, s => s.TradeChance, (s, v) => s with { TradeChance = v },
            "A bot nearby comes out right after you kill one"),
        Int("swingMinMs", "Behaviour", "Shortest swing once in view", "ms", 50, 5000, s => s.SwingMinMs, (s, v) => s with { SwingMinMs = v }),
        Int("swingMaxMs", "Behaviour", "Longest swing once in view", "ms", 50, 5000, s => s.SwingMaxMs, (s, v) => s with { SwingMaxMs = v }),
        Int("jiggleMinMs", "Behaviour", "Shortest jiggle once in view", "ms", 50, 2000, s => s.JiggleMinMs, (s, v) => s with { JiggleMinMs = v }),
        Int("jiggleMaxMs", "Behaviour", "Longest jiggle once in view", "ms", 50, 2000, s => s.JiggleMaxMs, (s, v) => s with { JiggleMaxMs = v }),
        Float("jiggleChance", "Behaviour", "Chance of a jiggle", "", 0, 1, s => s.JiggleChance, (s, v) => s with { JiggleChance = v },
            "A quick peek with a few bullets, then back into cover"),
        Float("slideChance", "Behaviour", "Chance of a slide", "", 0, 1, s => s.SlideChance, (s, v) => s with { SlideChance = v },
            "A swing that ends in a crouch"),
        Float("shoulderChance", "Behaviour", "Chance of a shoulder peek", "", 0, 1, s => s.ShoulderChance, (s, v) => s with { ShoulderChance = v },
            "The bot shows itself without a shot, and comes out for real right after it"),
        Float("strafeChance", "Behaviour", "Chance to strafe in and out", "", 0, 1, s => s.StrafeChance, (s, v) => s with { StrafeChance = v },
            "The bot changes sides between its bursts"),
        Float("runChance", "Behaviour", "Chance of a run into the open", "", 0, 1, s => s.RunChance, (s, v) => s with { RunChance = v },
            "The bot runs on for a while before it stops and fights"),
        Float("crouchSwingChance", "Behaviour", "Chance to come out crouching", "", 0, 1, s => s.CrouchSwingChance, (s, v) => s with { CrouchSwingChance = v },
            "The bot crouches while it stops"),
        Float("crouchChance", "Behaviour", "Chance to crouch in a fight", "", 0, 1, s => s.CrouchChance, (s, v) => s with { CrouchChance = v }),
        Float("burstChance", "Behaviour", "Chance to shoot in bursts", "", 0, 1, s => s.BurstChance, (s, v) => s with { BurstChance = v }),
        Float("dodgeChance", "Behaviour", "Chance of a side step after a burst", "", 0, 1, s => s.DodgeChance, (s, v) => s with { DodgeChance = v }),
        Bool("headshotOnly", "Weapons", "Only headshots count", s => s.HeadshotOnly, (s, v) => s with { HeadshotOnly = v },
            "Shots at the body do nothing to bots"),
        Weapon("playerWeapon", "Weapons", "Your weapon", s => s.PlayerWeapon, (s, v) => s with { PlayerWeapon = v }),
        Weapon("botWeapon", "Weapons", "Bot weapon", s => s.BotWeapon, (s, v) => s with { BotWeapon = v }),
        Choice("ammo", "Weapons", "Your ammo", s => s.Ammo, (s, v) => s with { Ammo = v },
            (Ammo.Endless, "Endless, no reloading"), (Ammo.Reload, "Endless, with reloading"), (Ammo.Limited, "Limited, as in a match")),
        Choice("playerArmour", "Weapons", "Your armour", s => s.PlayerArmour, (s, v) => s with { PlayerArmour = v }, Armours),
        Choice("botArmour", "Weapons", "Bot armour", s => s.BotArmour, (s, v) => s with { BotArmour = v }, Armours),
        Int("repeatCount", "Order", "Reps per arena, 0 is endless", "", 0, 10000, s => s.RepeatCount, (s, v) => s with { RepeatCount = v },
            "A rep is one try at an arena"),
        Bool("shuffleArenas", "Order", "Random arena order", s => s.ShuffleArenas, (s, v) => s with { ShuffleArenas = v }),
    ];

    /// <summary>Whether a change makes the practice easier or harder, so that a rating would no longer be fair.</summary>
    public static bool AffectsDifficulty(string name) => name is not ("showRoute" or "repeatCount" or "shuffleArenas");

    public static Setting? Find(string name) =>
        All.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Applies layers of changes on top of the mode defaults. Later layers win:
    /// preset, then arena overrides, then what the player changed.
    /// Layers must hold checked values, so a bad one here is a bug.
    /// </summary>
    public static ModeSettings Resolve(ModeSettings defaults, params IReadOnlyDictionary<string, string>[] layers)
    {
        foreach (var (name, value) in layers.SelectMany(l => l))
            defaults = Find(name)?.Write(defaults, value)
                ?? throw new ArgumentException($"Setting '{name}' cannot be '{value}'.");
        return defaults;
    }

    /// <summary>Finds settings that contradict each other. Returns null when all is well.</summary>
    public static string? Conflict(ModeSettings s) =>
        s.SwingMinMs > s.SwingMaxMs ? "swingMinMs is above swingMaxMs"
        : s.PeekGapMinMs > s.PeekGapMaxMs ? "peekGapMinMs is above peekGapMaxMs"
        : s.JiggleMinMs > s.JiggleMaxMs ? "jiggleMinMs is above jiggleMaxMs"
        : null;

    private static Setting Int(string name, string group, string label, string unit, int min, int max, Func<ModeSettings, int> get, Func<ModeSettings, int, ModeSettings> set, string help = "") =>
        new(name, SettingKind.Whole, group, label, unit, min, max, s => get(s).ToString(CultureInfo.InvariantCulture),
            (s, text) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) && v >= min && v <= max ? set(s, v) : null,
            $"a whole number from {min} to {max}", help);

    private static Setting Float(string name, string group, string label, string unit, float min, float max, Func<ModeSettings, float> get, Func<ModeSettings, float, ModeSettings> set, string help = "") =>
        new(name, SettingKind.Number, group, label, unit, Math.Round(min, 3), max, s => get(s).ToString(CultureInfo.InvariantCulture),
            (s, text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= min && v <= max ? set(s, v) : null,
            $"a number from {min} to {max}", help);

    private static Setting Bool(string name, string group, string label, Func<ModeSettings, bool> get, Func<ModeSettings, bool, ModeSettings> set, string help = "") =>
        new(name, SettingKind.Switch, group, label, "", 0, 0, s => get(s) ? "true" : "false", (s, text) => bool.TryParse(text, out var v) ? set(s, v) : null, "true or false", help);

    private static Setting Choice<T>(string name, string group, string label, Func<ModeSettings, T> get, Func<ModeSettings, T, ModeSettings> set, params (T Value, string Label)[] options) where T : struct, Enum
    {
        // One lowercase word each, because people also type them in the chat.
        static string Text(T value) => value.ToString().ToLowerInvariant();
        return new(name, SettingKind.Choice, group, label, "", 0, 0, s => Text(get(s)),
            (s, text) => options.Where(o => Text(o.Value) == text).Select(o => set(s, o.Value)).FirstOrDefault(),
            string.Join(" or ", options.Select(o => Text(o.Value))), Options: [.. options.Select(o => new Option(Text(o.Value), o.Label))]);
    }

    private static Setting Weapon(string name, string group, string label, Func<ModeSettings, string> get, Func<ModeSettings, string, ModeSettings> set) =>
        new(name, SettingKind.Weapon, group, label, "", 0, 0, get, (s, text) => Weapons.Contains(text) ? set(s, text) : null, "a weapon name such as ak47 or usp_silencer");
}
