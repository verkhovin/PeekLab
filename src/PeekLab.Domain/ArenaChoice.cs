using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>The arenas that the player chose for a session. They can come from several sets.</summary>
public sealed record ArenaChoice(ArenaSet Set, IReadOnlyList<SessionArena> Origins)
{
    /// <summary>Returns an explanation when nothing can be played.</summary>
    /// <param name="wanted">Empty means the first set that fits.</param>
    public static (ArenaChoice? Choice, string? Problem) Make(
        IReadOnlyList<ArenaSet> sets, string map, IPracticeMode mode, IReadOnlyList<ArenaRef> wanted, Action<string>? skipped = null)
    {
        var fitting = sets.Where(s => s.Map == map && s.Mode == mode.Id).ToList();
        if (wanted.Count == 0 && fitting.Count > 0) wanted = [new(fitting[0].Id)];
        if (wanted.Count == 0) return (null, $"There are no arenas for {mode.DisplayName} on {map}.");

        var chosen = new List<(ArenaSet Set, ArenaDefinition Arena)>();
        foreach (var (setId, arenaId) in wanted)
        {
            if (fitting.FirstOrDefault(s => s.Id == setId) is not { } set)
                return (null, sets.FirstOrDefault(s => s.Id == setId) is { } other
                    ? $"{other.Name} is for the mode '{other.Mode}' on {other.Map}, not for {mode.DisplayName} on {map}."
                    : $"There is no arena set '{setId}' for {mode.DisplayName} on {map}. Sets: {string.Join(", ", fitting.Select(s => s.Id))}");
            var arenas = set.Arenas.Where(a => arenaId is null || a.Id == arenaId).ToList();
            if (arenas.Count == 0) return (null, $"{set.Name} has no arena '{arenaId}'. Arenas: {string.Join(", ", set.Arenas.Select(a => a.Id))}");
            chosen.AddRange(arenas.Select(a => (set, a)));
        }

        var playable = new List<(ArenaSet Set, ArenaDefinition Arena)>();
        string? problem = null;
        foreach (var (set, arena) in chosen.Distinct())
        {
            if (mode.Problem(arena) is not { } found) { playable.Add((set, arena)); continue; }
            problem = found;
            skipped?.Invoke($"Set {set.Id}, arena {arena.Id} is skipped: {found}");
        }
        if (playable.Count == 0) return (null, $"None of these arenas works with {mode.DisplayName}: {problem}.");

        var several = playable.Select(p => p.Set.Id).Distinct().Count() > 1;
        var first = playable[0].Set;
        return (new(
            first with
            {
                Id = several ? "selection" : first.Id,
                Name = several ? "Your selection" : first.Name,
                // Two sets can use the same arena ID.
                Arenas = playable.Select(p => several ? p.Arena with { Id = $"{p.Set.Id}/{p.Arena.Id}" } : p.Arena).ToList(),
            },
            playable.Select(p => new SessionArena(p.Set.Id, p.Arena.Id, p.Arena.Name)).ToList()), null);
    }
}
