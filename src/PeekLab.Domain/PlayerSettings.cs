using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>The preset and the changed settings of one player. Chat commands and the control panel both change it.</summary>
/// <param name="book">Leave it out when there are no ratings.</param>
public sealed class PlayerSettings(RatingBook? book = null)
{
    private readonly Dictionary<string, string> _changes = [];

    public Preset? Preset { get; private set; }
    /// <summary>The bots follow the player's rating instead of a preset.</summary>
    public bool Rated { get; private set; }
    /// <summary>The preset ID, "rating" or null.</summary>
    public string? Difficulty => Rated ? RatingRules.Id : Preset?.Id;
    /// <summary>Whether the next rep counts for the rating.</summary>
    public bool Counts => Rated && !_changes.Keys.Any(Settings.AffectsDifficulty);
    public IReadOnlyDictionary<string, string> Changes => _changes;

    /// <summary>Null when the player does not practise with it.</summary>
    public double? RatingOf(string mode) => Rated && book?.Rules is not null ? book.Of(mode).Value : null;

    /// <summary>Changes the rating after a rep that counted.</summary>
    public RatingChange? Record(string mode, bool won) => book?.Rules is null ? null : book.Record(mode, won);

    /// <summary>Sets a value without checks. Call <see cref="Check"/> afterwards.</summary>
    public void Put(string name, string value) => _changes[name] = value;

    /// <summary>The settings for an arena. A preset for another mode is left out.</summary>
    public ModeSettings Resolve(IPracticeMode? mode, ArenaDefinition? arena) => Resolve(mode, arena, (Preset, Rated), _changes);

    private ModeSettings Resolve(IPracticeMode? mode, ArenaDefinition? arena, (Preset? Preset, bool Rated) level, IReadOnlyDictionary<string, string> changes)
    {
        var none = new Dictionary<string, string>();
        var chosen = level.Rated && mode is not null && book?.Rules is { } rules ? rules.SettingsAt(book.Of(mode.Id).Value)
            : level.Preset is { } preset && (mode is null || preset.IsFor(mode.Id)) ? preset.Settings : none;
        return Settings.Resolve(mode?.Defaults ?? new(), chosen, arena?.Overrides ?? none, changes);
    }

    // The methods below change nothing when they return a problem.

    public string? Change(string name, string value, IPracticeMode? mode)
    {
        if (Settings.Find(name) is not { } setting) return $"There is no setting '{name}'. Type !set to see them all.";
        return Try(mode, (Preset, Rated), new(_changes) { [setting.Name] = value });
    }

    /// <param name="name">Null means all settings.</param>
    public string? Reset(string? name, IPracticeMode? mode)
    {
        var left = new Dictionary<string, string>();
        if (name is not null)
        {
            if (Settings.Find(name) is not { } setting) return $"There is no setting '{name}'. Type !set to see them all.";
            left = new(_changes);
            left.Remove(setting.Name);
        }
        return Try(mode, (Preset, Rated), left);
    }

    /// <summary>
    /// Chooses a difficulty. Changes to the settings that it sets are undone, or else a player who changed the reaction and
    /// then chooses Hard would not get the reaction of Hard. The rating needs fair reps, so it undoes everything that affects the difficulty.
    /// </summary>
    /// <param name="id">Null means no preset, and "rating" means the player's own rating.</param>
    public string? Use(string? id, IReadOnlyList<Preset> presets, IPracticeMode? mode)
    {
        if (id == RatingRules.Id)
            return book?.Rules is null ? "Your rating needs the control panel. Use another difficulty." : Try(mode, (null, true), Without(Settings.AffectsDifficulty));
        var preset = presets.FirstOrDefault(p => p.Id == id);
        if (id is not null && preset is null) return $"There is no preset '{id}'. Presets: {string.Join(", ", presets.Select(p => p.Id))}";
        if (preset is not null && mode is not null && !preset.IsFor(mode.Id)) return $"{preset.Name} is not for {mode.DisplayName}.";
        return Try(mode, (preset, false), Without(name => preset?.Settings.ContainsKey(name) == true));
    }

    private Dictionary<string, string> Without(Func<string, bool> gone) => _changes.Where(c => !gone(c.Key)).ToDictionary(c => c.Key, c => c.Value);

    /// <summary>Finds the first problem in the changed settings.</summary>
    public string? Check(IPracticeMode? mode) => Check(mode, (Preset, Rated), _changes);

    private string? Try(IPracticeMode? mode, (Preset? Preset, bool Rated) level, Dictionary<string, string> changes)
    {
        if (Check(mode, level, changes) is { } problem) return problem;
        (Preset, Rated) = level;
        _changes.Clear();
        foreach (var (name, value) in changes) _changes[name] = value;
        return null;
    }

    private string? Check(IPracticeMode? mode, (Preset? Preset, bool Rated) level, IReadOnlyDictionary<string, string> changes)
    {
        foreach (var (name, value) in changes)
        {
            // Only the exact name, because these names are also keys.
            if (Settings.All.FirstOrDefault(s => s.Name == name) is not { } setting) return $"There is no setting '{name}'.";
            if (setting.Write(new(), value) is null) return $"{setting.Label} must be {setting.Allowed}.";
        }
        return Settings.Conflict(Resolve(mode, null, level, changes)) is { } conflict ? $"Not changed: {conflict}." : null;
    }
}
