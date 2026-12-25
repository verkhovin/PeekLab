using System.Text.Json;
using PeekLab.Domain;

namespace PeekLab.Panel;

/// <param name="History">The rating before the first of these reps, and after each of them.</param>
public sealed record StoredRating(double Value, int Reps, IReadOnlyList<double> History);

/// <param name="Settings">How the bots play at this rating.</param>
public sealed record RatingView(double Value, int Reps, IReadOnlyList<double> History, IReadOnlyDictionary<string, string> Settings);

/// <param name="Start">For modes that were not played yet.</param>
public sealed record RatingsView(RatingView Start, IReadOnlyDictionary<string, RatingView> Modes);

/// <summary>Keeps the ratings of the one local user in a file. The plugin counts, because the next rep must not wait for us.</summary>
public sealed class RatingStore
{
    private const int KeptChanges = 200;

    private readonly string _path;
    private readonly string _rulesText = "";
    private readonly RatingRules? _rules;
    private readonly ILogger<RatingStore> _log;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, StoredRating> _modes = [];

    public RatingStore(PanelOptions options, ILogger<RatingStore> log)
    {
        (_path, _log) = (Path.Combine(options.DataDir, "ratings.json"), log);
        var rules = Path.Combine(options.ContentDir, "rating.json");
        try
        {
            _rulesText = File.ReadAllText(rules);
            (_rules, var issues) = RatingRules.Parse("rating.json", _rulesText);
            foreach (var issue in issues) log.LogError("{Issue}", issue.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogError("There are no ratings: {Reason}", e.Message); }

        if (!File.Exists(_path)) return;
        try
        {
            foreach (var (mode, rating) in JsonSerializer.Deserialize<Dictionary<string, StoredRating>>(File.ReadAllText(_path), Link.Json) ?? [])
                _modes[mode] = rating is { History: not null } ? rating : throw new JsonException($"The rating for {mode} is not complete.");
        }
        catch (JsonException e)
        {
            // The next rep would overwrite the file, and a person may still be able to repair it.
            _modes.Clear();
            File.Move(_path, _path + ".broken", overwrite: true);
            log.LogError("The ratings could not be read, so they start again. The old file is now {Path}: {Reason}", _path + ".broken", e.Message);
        }
    }

    /// <summary>Null when the rules are missing or wrong. Then everything else still works.</summary>
    public PluginRatings? ForPlugin()
    {
        lock (_lock) return _rules is null ? null : new(_rulesText, _modes.ToDictionary(m => m.Key, m => new ModeRating(m.Value.Value, m.Value.Reps)));
    }

    public RatingsView? View
    {
        get
        {
            lock (_lock) return _rules is null ? null
                : new(Show(new(_rules.Start, 0, [])), _modes.ToDictionary(m => m.Key, m => Show(m.Value)));
            RatingView Show(StoredRating r) => new(r.Value, r.Reps, r.History, _rules.SettingsAt(r.Value));
        }
    }

    public void Record(string mode, RatingChange change)
    {
        lock (_lock)
        {
            var before = _modes.TryGetValue(mode, out var old) ? old.History : [change.Now.Value - change.By];
            _modes[mode] = new(change.Now.Value, change.Now.Reps, before.Append(change.Now.Value).TakeLast(KeptChanges + 1).ToList());
            try
            {
                // A crash in the middle must not leave half a file.
                File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_modes, Link.Json));
                File.Move(_path + ".tmp", _path, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.LogError("The rating could not be saved: {Reason}", e.Message); }
        }
    }
}
