using System.Globalization;
using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>How good the player is in one mode.</summary>
/// <param name="Reps">Reps that counted so far.</param>
public sealed record ModeRating(double Value, int Reps);

/// <param name="By">How much this rep changed the rating.</param>
public sealed record RatingChange(ModeRating Now, double By);

/// <summary>
/// The rating rules, from content/rating.json. The bots play at the level of the rating, so a win always raises it
/// and a loss lowers it. It stays level when the player wins the target share of the reps.
/// </summary>
public sealed record RatingRules(double Start, double Target, double FirstK, int FirstReps, double LaterK, IReadOnlyList<RatingLevel> Levels)
{
    /// <summary>Used in place of a preset ID.</summary>
    public const string Id = "rating";

    public ModeRating New => new(Start, 0);

    public RatingChange After(ModeRating before, bool won)
    {
        var k = before.Reps < FirstReps ? FirstK : LaterK;
        // Beyond the last level the bots do not change any more, so a higher number would mean nothing.
        var value = Math.Clamp(before.Value + k * ((won ? 1 : 0) - Target), Levels[0].Rating, Levels[^1].Rating);
        return new(new(value, before.Reps + 1), value - before.Value);
    }

    /// <summary>The bot settings for a rating. Between two levels the values change evenly.</summary>
    public IReadOnlyDictionary<string, string> SettingsAt(double rating)
    {
        var next = Levels.TakeWhile(l => l.Rating < rating).Count();
        var (low, high) = (Levels[Math.Max(0, next - 1)], Levels[Math.Min(next, Levels.Count - 1)]);
        var part = high.Rating > low.Rating ? (rating - low.Rating) / (high.Rating - low.Rating) : 0;
        return low.Values.ToDictionary(v => v.Key, v =>
        {
            var value = v.Value + (high.Values[v.Key] - v.Value) * part;
            return Math.Round(value, Settings.Find(v.Key)!.Kind == SettingKind.Whole ? 0 : 2).ToString(CultureInfo.InvariantCulture);
        });
    }

    /// <summary>Returns no rules when there is at least one error.</summary>
    public static (RatingRules? Rules, IReadOnlyList<ContentIssue> Issues) Parse(string file, string json) =>
        ContentNode.ReadFile(file, json, root =>
        {
            var levels = root.List("levels", required: true).Select(n =>
            {
                var values = new Dictionary<string, double>();
                foreach (var (name, text) in n.Settings("settings"))
                    if (Settings.Find(name)!.Kind is SettingKind.Whole or SettingKind.Number) values[name] = double.Parse(text, CultureInfo.InvariantCulture);
                    else n.Error("settings", $"{name} is not a number");
                return n.Done(new RatingLevel(n.Float("rating", null, 0, 10000), values));
            }).ToList();
            var rules = new RatingRules(root.Float("start", null, 0, 10000), Math.Round(root.Float("targetWinShare", null, 0.05f, 0.95f), 4),
                root.Float("firstK", null, 0.1f, 500), root.Int("firstReps", null, 0, 1000), root.Float("laterK", null, 0.1f, 500), levels);
            if (levels.Zip(levels.Skip(1)).Any(p => p.First.Rating >= p.Second.Rating)) root.Error("levels", "must go from the lowest rating to the highest");
            if (levels.Any(l => !l.Values.Keys.ToHashSet().SetEquals(levels[0].Values.Keys))) root.Error("levels", "must all have the same settings");
            if (levels.Count > 0 && (rules.Start < levels[0].Rating || rules.Start > levels[^1].Rating)) root.Error("start", "is outside the levels");
            return rules;
        });
}

public sealed record RatingLevel(double Rating, IReadOnlyDictionary<string, double> Values);

/// <summary>The ratings of one player during play. The backend keeps them between sessions.</summary>
public sealed class RatingBook
{
    private readonly Dictionary<string, ModeRating> _ratings = [];

    public RatingRules? Rules { get; private set; }

    /// <summary>Ratings need the backend, because nothing else remembers them.</summary>
    public void Open(RatingRules? rules, IReadOnlyDictionary<string, ModeRating> ratings)
    {
        Rules = rules;
        _ratings.Clear();
        foreach (var (mode, rating) in ratings) _ratings[mode] = rating;
    }

    public ModeRating Of(string mode) => _ratings.TryGetValue(mode, out var rating) ? rating : Rules!.New;

    public RatingChange Record(string mode, bool won)
    {
        var change = Rules!.After(Of(mode), won);
        _ratings[mode] = change.Now;
        return change;
    }
}
