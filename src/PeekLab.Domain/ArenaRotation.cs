using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>Decides which arena comes next.</summary>
public sealed class ArenaRotation(IReadOnlyList<ArenaDefinition> arenas, IRandom random)
{
    private List<int> _order = [];
    private int _index = -1;
    private int _played;

    public ArenaDefinition Current => arenas[_order[_index]];

    /// <summary>The arena for the next rep. Moves on after <paramref name="repeatCount"/> reps, or never when that is 0.</summary>
    public ArenaDefinition Advance(int repeatCount, bool shuffle)
    {
        if (_index < 0 || (repeatCount > 0 && _played >= repeatCount)) Skip(1, shuffle);
        _played++;
        return Current;
    }

    /// <summary>Moves to another arena by hand. The next Advance call then plays it.</summary>
    public void Skip(int step, bool shuffle)
    {
        _played = 0;
        var next = _index + step;
        if (_index < 0 || next >= arenas.Count)
        {
            var last = _index < 0 ? -1 : _order[_index];
            _order = Enumerable.Range(0, arenas.Count).ToList();
            if (shuffle)
            {
                for (var i = _order.Count - 1; i > 0; i--)
                {
                    var j = Math.Min((int)(random.Next() * (i + 1)), i);
                    (_order[i], _order[j]) = (_order[j], _order[i]);
                }
                // Not the same arena twice in a row across two rounds.
                if (_order.Count > 1 && _order[0] == last) (_order[0], _order[^1]) = (_order[^1], _order[0]);
            }
            _index = 0;
        }
        else _index = next < 0 ? arenas.Count - 1 : next;
    }

    /// <summary>Starts counting repeats from zero, for a new repeat count.</summary>
    public void ResetCount() => _played = 0;
}
