namespace PeekLab.Api;

public static class PeekLabApi
{
    /// <summary>Goes up when existing modes have to be rebuilt.</summary>
    public const int Major = 4;
    /// <summary>The most bots in one rep. The server needs a place for each, and for the player.</summary>
    public const int MaxBots = 30;
    /// <summary>The CounterStrikeSharp plugin capability that returns the <see cref="ModeRegistry"/>.</summary>
    public const string Capability = "peeklab:modes";
}

/// <summary>Where mode plugins register. It lives in the shared assembly, so it survives a reload of the core.</summary>
public sealed class ModeRegistry
{
    public static ModeRegistry Shared { get; } = new();

    private readonly Dictionary<string, IPracticeMode> _modes = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<IPracticeMode> Modes => _modes.Values;

    /// <summary>Raised before a mode goes away, so that its session can end.</summary>
    public event Action<IPracticeMode>? Removing;

    /// <param name="builtFor">Leave this out. The compiler stores the API version that the mode was built with.</param>
    public void Register(IPracticeMode mode, int builtFor = PeekLabApi.Major)
    {
        if (builtFor != PeekLabApi.Major)
            throw new InvalidOperationException(
                $"Mode '{mode.Id}' was built for PeekLab API {builtFor}, but this is version {PeekLabApi.Major}. Get a newer version of the mode.");
        if (!_modes.TryAdd(mode.Id, mode))
            throw new InvalidOperationException($"A mode with the ID '{mode.Id}' is already registered.");
    }

    public void Unregister(IPracticeMode mode)
    {
        if (Find(mode.Id) != mode) return;
        Removing?.Invoke(mode);
        _modes.Remove(mode.Id);
    }

    public IPracticeMode? Find(string id) => _modes.GetValueOrDefault(id);
}
