using System.Text.Json;
using System.Text.Json.Serialization;

namespace PeekLab.Domain;

/// <summary>
/// What the plugin and the backend tell each other over the live link. The plugin connects to the backend,
/// sends its state at every change, and answers each command with a reply.
/// </summary>
public static class Link
{
    /// <summary>Goes up when an older plugin and a newer backend would misunderstand each other.</summary>
    public const int Version = 3;
    public const string Path = "/link", VersionHeader = "X-PeekLab-Link";
    /// <summary>Environment variables that the backend sets for the server that it starts.</summary>
    public const string UrlVariable = "PEEKLAB_LINK_URL", KeyVariable = "PEEKLAB_LINK_KEY";
    public const int MaxMessageBytes = 32 * 1024 * 1024;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
}

public enum PanelAction { Start, Stop, Next, Prev, Restart, Repeat, Set, Reset, Preset, Map }

/// <summary>From the backend. One of the parts is filled in.</summary>
public sealed record ToPlugin(PanelCommand? Command = null, PluginContent? Content = null, PluginRatings? Ratings = null);

/// <summary>Sent once for each connection. After that the plugin keeps count and reports every change.</summary>
public sealed record PluginRatings(string Rules, IReadOnlyDictionary<string, ModeRating> Modes);

/// <summary>All arena sets and presets, as JSON text. The plugin checks them again and forgets its earlier ones.</summary>
public sealed record PluginContent(IReadOnlyList<string> Sets, IReadOnlyList<string> Presets);

/// <param name="Name">The setting for Set and Reset, the preset for Preset, or the map for Map.</param>
public sealed record PanelCommand(string Id, PanelAction Action, PracticeRequest? Start = null, string? Name = null, string? Value = null, int? Times = null);

/// <summary>Replaces the arenas, the preset and all changed settings of the player.</summary>
public sealed record PracticeRequest(string Mode, IReadOnlyList<ArenaRef> Arenas, string? Preset, IReadOnlyDictionary<string, string> Settings);

/// <param name="Arena">Null means every arena of the set.</param>
public sealed record ArenaRef(string Set, string? Arena = null);

/// <summary>From the plugin. One of the parts is filled in.</summary>
public sealed record FromPlugin(GameState? State = null, CommandReply? Reply = null, RepReport? Rep = null);

/// <param name="Error">What to tell the player, or null when it worked.</param>
public sealed record CommandReply(string Id, string? Error);

public enum PlayerState { None, NoTeam, Ready }

public sealed record GameState(string Map, PlayerState Player, IReadOnlyList<ModeInfo> Modes, SessionInfo? Session);

/// <param name="Settings">The default values of the settings that this mode uses.</param>
public sealed record ModeInfo(string Id, string Name, string Description, IReadOnlyDictionary<string, string> Settings);

/// <param name="Current">The position in Arenas, or null while the first one loads.</param>
/// <param name="Preset">A preset ID, or "rating".</param>
/// <param name="Changes">Settings that the player changed.</param>
/// <param name="Values">The values that count for the next rep in this arena.</param>
public sealed record SessionInfo(
    string Mode, IReadOnlyList<SessionArena> Arenas, int? Current, string? Preset,
    IReadOnlyDictionary<string, string> Changes, IReadOnlyDictionary<string, string> Values, int Reps, int Won);

public sealed record SessionArena(string Set, string Id, string Name);

/// <param name="Again">The player restarted this rep, and knew where the bots were.</param>
public sealed record RepReport(string Mode, string Set, string Arena, bool Won, double Seconds, int Kills, int Bots, RatingChange? Rating = null, bool Again = false);
