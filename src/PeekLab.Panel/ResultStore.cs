using PeekLab.Domain;

namespace PeekLab.Panel;

/// <param name="Reps">All reps so far.</param>
/// <param name="Recent">Whether the last reps were won, oldest first.</param>
public sealed record ArenaResults(int Reps, IReadOnlyList<bool> Recent);

/// <summary>Keeps how the one local user does in each arena.</summary>
public sealed class ResultStore
{
    // Enough to say something, and few enough that old reps do not hide progress.
    private const int KeptReps = 20;

    private readonly JsonFile<ArenaResults> _file;
    private readonly Dictionary<string, ArenaResults> _arenas;
    private readonly Lock _lock = new();

    public ResultStore(PanelOptions options, ILogger<ResultStore> log)
    {
        _file = new(Path.Combine(options.DataDir, "results.json"), log);
        _arenas = _file.Load(a => a.Recent is not null);
    }

    /// <summary>By "set/arena".</summary>
    public IReadOnlyDictionary<string, ArenaResults> View { get { lock (_lock) return new Dictionary<string, ArenaResults>(_arenas); } }

    public void Record(RepReport rep)
    {
        // In a restarted rep the player knew where the bots were.
        if (rep.Again) return;
        lock (_lock)
        {
            var key = $"{rep.Set}/{rep.Arena}";
            var before = _arenas.GetValueOrDefault(key) ?? new(0, []);
            _arenas[key] = new(before.Reps + 1, before.Recent.Append(rep.Won).TakeLast(KeptReps).ToList());
            _file.Save(_arenas);
        }
    }
}
