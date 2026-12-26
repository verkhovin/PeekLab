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

    private readonly JsonFile<StoredRating> _file;
    private readonly string _rulesText = "";
    private readonly RatingRules? _rules;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, StoredRating> _modes;

    public RatingStore(PanelOptions options, ILogger<RatingStore> log)
    {
        _file = new(Path.Combine(options.DataDir, "ratings.json"), log);
        var rules = Path.Combine(options.ContentDir, "rating.json");
        try
        {
            _rulesText = File.ReadAllText(rules);
            (_rules, var issues) = RatingRules.Parse("rating.json", _rulesText);
            foreach (var issue in issues) log.LogError("{Issue}", issue.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogError("There are no ratings: {Reason}", e.Message); }

        _modes = _file.Load(r => r.History is not null);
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
            _file.Save(_modes);
        }
    }
}
