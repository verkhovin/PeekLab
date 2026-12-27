using System.Text.Json;
using System.Text.Json.Nodes;
using PeekLab.Api;
using PeekLab.Domain;
using PeekLab.Modes.Clear;
using PeekLab.Modes.Hold;
using PeekLab.Modes.Repeek;

namespace PeekLab.Panel;

public sealed record EditorIssue(bool IsError, string? Arena, string Field, string Message);
/// <param name="IsDraft">Whether it has changes that are not saved to the library.</param>
/// <param name="CopyOf">The name of the built-in set that this is a copy of.</param>
public sealed record EditorFile(JsonObject Json, bool IsDraft, string? CopyOf, IReadOnlyList<EditorIssue> Issues);
public sealed record DraftInfo(string Id, string Name, string Map, string Mode, int Arenas, bool IsNew);

/// <summary>
/// Opens arena sets for the editor and keeps drafts, which may be unfinished. A draft has the ID of the set that it will become.
/// </summary>
public sealed class EditorService(IContentStore store, LibraryService library, LiveFeed live, IGameLauncher launcher)
{
    /// <summary>The modes that come with PeekLab. Their rules also count while the server is off.</summary>
    public static readonly IReadOnlyList<IPracticeMode> Modes = [new ClearMode(), new HoldMode(), new RepeekMode()];

    public static IReadOnlyList<ModeInfo> ModeInfos { get; } = Modes.Select(m => new ModeInfo(m.Id, m.DisplayName, m.Description,
        Settings.All.Where(s => m.Uses(s.Name)).ToDictionary(s => s.Name, s => s.Read(m.Defaults)))).ToList();

    private readonly Lock _lock = new();

    public IReadOnlyList<DraftInfo> Drafts(string user, Library content) => store.Drafts(user).Where(d => content.CanEdit(d.Id)).Select(d => new DraftInfo(
        d.Id, Text(d.Json, "name"), Text(d.Json, "map"), Text(d.Json, "mode"), (d.Json["arenas"] as JsonArray)?.Count ?? 0,
        content.BuiltIn(ContentKind.ArenaSet, d.Id) is null)).ToList();

    /// <summary>Nothing is stored yet. The first change makes a draft.</summary>
    public (EditorFile? File, string? Problem) New(string user, string map, string mode, string name, string author)
    {
        name = name.Trim();
        if (name == "") return (null, "Give it a name first.");
        if (!launcher.Maps.Contains(map)) return (null, $"The map {map} is not on this server.");
        if (!ArenaLoader.IsId(mode)) return (null, "Choose a mode.");
        var json = new JsonObject
        {
            ["formatVersion"] = 1, ["id"] = FreeId(user, Slug(name)), ["name"] = name, ["author"] = author.Trim(), ["map"] = map, ["mode"] = mode,
            ["arenas"] = new JsonArray(new JsonObject { ["id"] = "arena-1", ["name"] = "Arena 1", ["playerSpawns"] = new JsonArray(), ["botSpots"] = new JsonArray(), ["route"] = new JsonArray(), ["overrides"] = new JsonObject() }),
        };
        return (new(json, false, null, Check(json)), null);
    }

    public (EditorFile? File, string? Problem) Open(string user, string id)
    {
        var content = store.Load(user);
        // A draft of a built-in set waits until PeekLab runs with EditBuiltIn again.
        if (content.CanEdit(id) && store.Drafts(user).FirstOrDefault(d => d.Id == id) is { Json: { } draft }) return (new(draft, true, null, Check(draft)), null);
        if (content.Sets.FirstOrDefault(s => s.Item.Id == id) is not { } set) return (null, "It does not exist any more.");
        var json = set.Json.DeepClone().AsObject();
        if (!set.CanEdit)
        {
            json["id"] = FreeId(user, id);
            json["name"] = $"{set.Item.Name} (my copy)";
        }
        return (new(json, false, set.CanEdit ? null : set.Item.Name, Check(json)), null);
    }

    /// <summary>Keeps the current state, also when it has problems.</summary>
    public (IReadOnlyList<EditorIssue>? Issues, string? Problem) Keep(string user, string text)
    {
        var (json, id, problem) = Read(user, text);
        if (json is null) return (null, problem);
        bool isNew;
        lock (_lock)
        {
            isNew = store.Drafts(user).All(d => d.Id != id);
            store.SaveDraft(user, id, json);
        }
        if (isNew) live.LibraryChanged();
        return (Check(json), null);
    }

    /// <summary>Puts it into the library, where it can be played.</summary>
    public async Task<string?> Save(string user, string text)
    {
        var (json, id, problem) = Read(user, text);
        if (json is null) return problem;
        if (Check(json).Count(i => i.IsError) is var errors and > 0) return errors == 1 ? "There is a problem to fix first." : $"There are {errors} problems to fix first.";
        await library.Put(user, ArenaLoader.Parse(id, json.ToJsonString()).Set!, json);
        lock (_lock) store.DeleteDraft(user, id);
        live.LibraryChanged();
        return null;
    }

    public string? Discard(string user, string id)
    {
        if (!ArenaLoader.IsId(id)) return "It does not exist any more.";
        lock (_lock) store.DeleteDraft(user, id);
        live.LibraryChanged();
        return null;
    }

    private (JsonObject? Json, string Id, string? Problem) Read(string user, string text)
    {
        try
        {
            // The ID becomes a file name, so it is checked before anything else.
            if (JsonNode.Parse(text) is not JsonObject json || Text(json, "id") is not { Length: > 0 } id || !ArenaLoader.IsId(id))
                return (null, "", "This is not an arena set.");
            return store.Load(user).CanEdit(id) ? (json, id, null) : (null, "", "Built-in content cannot be changed.");
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { return (null, "", "This is not an arena set."); }
    }

    /// <summary>The same checks as in the game, and the rules of the built-in modes.</summary>
    private static IReadOnlyList<EditorIssue> Check(JsonObject json)
    {
        var (set, issues) = ArenaLoader.Parse("", json.ToJsonString());
        var found = issues.Select(i => new EditorIssue(i.IsError, i.Arena, i.Field, i.Message)).ToList();
        if (set is not null && Modes.FirstOrDefault(m => m.Id == set.Mode) is { } mode)
            foreach (var (arena, i) in set.Arenas.Select((a, i) => (a, i)))
                if (mode.Problem(arena) is { } problem) found.Add(new(true, arena.Id, $"arenas[{i}]", problem));
        return found;
    }

    private string FreeId(string user, string start)
    {
        start = start.Length > 58 ? start[..58] : start;
        var content = store.Load(user);
        var drafts = store.Drafts(user).Select(d => d.Id).ToHashSet();
        return Enumerable.Range(1, int.MaxValue).Select(n => n == 1 ? start : $"{start}-{n}")
            .First(id => content.BuiltIn(ContentKind.ArenaSet, id) is null && !drafts.Contains(id));
    }

    private static string Slug(string name)
    {
        var words = string.Concat(name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? "arenas" : string.Join('-', words);
    }

    private static string Text(JsonObject json, string name) => json[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";
}
