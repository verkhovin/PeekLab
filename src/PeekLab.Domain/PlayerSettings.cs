using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>The preset and the changed settings of one player. Chat commands and the control panel both change it.</summary>
public sealed class PlayerSettings
{
    private readonly Dictionary<string, string> _changes = [];

    public Preset? Preset { get; private set; }
    public IReadOnlyDictionary<string, string> Changes => _changes;

    /// <summary>Sets a value without checks. Call <see cref="Check"/> afterwards.</summary>
    public void Put(string name, string value) => _changes[name] = value;

    /// <summary>The settings for an arena. A preset for another mode is left out.</summary>
    public ModeSettings Resolve(IPracticeMode? mode, ArenaDefinition? arena) => Resolve(mode, arena, Preset, _changes);

    private static ModeSettings Resolve(IPracticeMode? mode, ArenaDefinition? arena, Preset? preset, IReadOnlyDictionary<string, string> changes)
    {
        var none = new Dictionary<string, string>();
        return Settings.Resolve(mode?.Defaults ?? new(), preset is not null && (mode is null || preset.IsFor(mode.Id)) ? preset.Settings : none, arena?.Overrides ?? none, changes);
    }

    // The methods below change nothing when they return a problem.

    public string? Change(string name, string value, IPracticeMode? mode)
    {
        if (Settings.Find(name) is not { } setting) return $"There is no setting '{name}'. Type !set to see them all.";
        return Try(mode, Preset, new(_changes) { [setting.Name] = value });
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
        return Try(mode, Preset, left);
    }

    /// <param name="id">Null means no preset.</param>
    public string? Use(string? id, IReadOnlyList<Preset> presets, IPracticeMode? mode)
    {
        var preset = presets.FirstOrDefault(p => p.Id == id);
        if (id is not null && preset is null) return $"There is no preset '{id}'. Presets: {string.Join(", ", presets.Select(p => p.Id))}";
        if (preset is not null && mode is not null && !preset.IsFor(mode.Id)) return $"{preset.Name} is not for {mode.DisplayName}.";
        return Try(mode, preset, new(_changes));
    }

    /// <summary>Finds the first problem in the changed settings.</summary>
    public string? Check(IPracticeMode? mode) => Check(mode, Preset, _changes);

    private string? Try(IPracticeMode? mode, Preset? preset, Dictionary<string, string> changes)
    {
        if (Check(mode, preset, changes) is { } problem) return problem;
        Preset = preset;
        _changes.Clear();
        foreach (var (name, value) in changes) _changes[name] = value;
        return null;
    }

    private static string? Check(IPracticeMode? mode, Preset? preset, IReadOnlyDictionary<string, string> changes)
    {
        foreach (var (name, value) in changes)
        {
            // Only the exact name, because these names are also keys.
            if (Settings.All.FirstOrDefault(s => s.Name == name) is not { } setting) return $"There is no setting '{name}'.";
            if (setting.Write(new(), value) is null) return $"{setting.Label} must be {setting.Allowed}.";
        }
        return Settings.Conflict(Resolve(mode, null, preset, changes)) is { } conflict ? $"Not changed: {conflict}." : null;
    }
}
