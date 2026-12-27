using System.Text.Json.Nodes;
using PeekLab.Api;
using PeekLab.Domain;

namespace PeekLab.Panel;

public enum ContentKind { ArenaSet, Preset }

/// <param name="BuiltIn">Shipped with PeekLab, so it cannot be deleted or replaced by an import.</param>
/// <param name="CanEdit">Whether the editor may change it. Built-in arenas only with <see cref="PanelOptions.EditBuiltIn"/>.</param>
public sealed record Stored<T>(T Item, JsonObject Json, bool BuiltIn, bool CanEdit);

public sealed record Library(IReadOnlyList<Stored<ArenaSet>> Sets, IReadOnlyList<Stored<Preset>> Presets, IReadOnlyList<ContentIssue> Issues)
{
    /// <summary>Whether an ID is taken, and if so whether by built-in content.</summary>
    public bool? BuiltIn(ContentKind kind, string id) => kind == ContentKind.ArenaSet
        ? Sets.FirstOrDefault(s => s.Item.Id == id)?.BuiltIn
        : Presets.FirstOrDefault(p => p.Item.Id == id)?.BuiltIn;

    /// <summary>Whether the editor may store an arena set with this ID. A free ID is fine.</summary>
    public bool CanEdit(string id) => Sets.FirstOrDefault(s => s.Item.Id == id)?.CanEdit ?? true;
}

/// <summary>Where arenas and presets are kept. Files now, maybe a database later.</summary>
public interface IContentStore
{
    Library Load(string user);
    void Save(string user, ArenaSet set, JsonObject json);
    void Save(string user, Preset preset, JsonObject json);
    /// <summary>Returns false when the user has no such item.</summary>
    bool Delete(string user, ContentKind kind, string id);

    /// <summary>Unfinished arena sets of the editor. The ID is the one of the file, whatever the JSON says.</summary>
    IReadOnlyList<(string Id, JsonObject Json)> Drafts(string user);
    void SaveDraft(string user, string id, JsonObject json);
    void DeleteDraft(string user, string id);
}

/// <summary>Files of the one local user. File names come only from checked IDs, never from a request.</summary>
public sealed class FileContentStore(PanelOptions options) : IContentStore
{
    private string BuiltInArenas => Path.Combine(options.ContentDir, "arenas");
    private string Arenas => Path.Combine(options.DataDir, "arenas");
    private string Presets => Path.Combine(options.DataDir, "presets");
    private string DraftFolder => Path.Combine(options.DataDir, "drafts");

    public Library Load(string user)
    {
        var issues = new List<ContentIssue>();
        return new(
            Read(BuiltInArenas, Arenas, ArenaLoader.Parse, s => s.Id, issues).Select(s => s.Stored with { CanEdit = !s.Stored.BuiltIn || options.EditBuiltIn }).ToList(),
            Read(Path.Combine(options.ContentDir, "presets"), Presets, Preset.Parse, p => p.Id, issues).Select(p => p.Stored).ToList(), issues);
    }

    public void Save(string user, ArenaSet set, JsonObject json)
    {
        var builtIn = options.EditBuiltIn ? PathOf(BuiltInArenas, ArenaLoader.Parse, s => s.Id, set.Id) : null;
        // These files are in Git, so only real changes should show up there.
        if (builtIn is not null) json = KeepNumbers(json, JsonNode.Parse(File.ReadAllText(builtIn)))!.AsObject();
        Write(Path.Combine(builtIn is null ? Arenas : BuiltInArenas, set.Map, set.Mode, $"{set.Id}.json"), json, builtIn ?? PathOf(Arenas, ArenaLoader.Parse, s => s.Id, set.Id));
    }

    public void Save(string user, Preset preset, JsonObject json) =>
        Write(Path.Combine(Presets, $"{preset.Id}.json"), json, PathOf(Presets, Preset.Parse, p => p.Id, preset.Id));

    public bool Delete(string user, ContentKind kind, string id)
    {
        var path = kind == ContentKind.ArenaSet ? PathOf(Arenas, ArenaLoader.Parse, s => s.Id, id) : PathOf(Presets, Preset.Parse, p => p.Id, id);
        if (path is null) return false;
        File.Delete(path);
        return true;
    }

    public IReadOnlyList<(string Id, JsonObject Json)> Drafts(string user)
    {
        var drafts = new List<(string, JsonObject)>();
        if (!Directory.Exists(DraftFolder)) return drafts;
        foreach (var path in Directory.EnumerateFiles(DraftFolder, "*.json").Order(StringComparer.Ordinal))
        {
            // A damaged draft stays on the disk, but cannot be opened.
            try { if (ArenaLoader.IsId(Path.GetFileNameWithoutExtension(path)) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject json) drafts.Add((Path.GetFileNameWithoutExtension(path), json)); }
            catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException) { }
        }
        return drafts;
    }

    public void SaveDraft(string user, string id, JsonObject json) => Write(Path.Combine(DraftFolder, $"{id}.json"), json, null);

    public void DeleteDraft(string user, string id)
    {
        var path = Path.Combine(DraftFolder, $"{id}.json");
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>A browser writes 12.0 as 12. This returns a copy that writes equal numbers the way the old file did.</summary>
    private static JsonNode? KeepNumbers(JsonNode? now, JsonNode? old)
    {
        switch (now, old)
        {
            case (JsonObject a, JsonObject b):
                return new JsonObject(a.Select(p => KeyValuePair.Create(p.Key, KeepNumbers(p.Value, b[p.Key]))));
            case (JsonArray a, JsonArray b):
                // Arenas and bots can move in their list, so they are found by ID.
                return new JsonArray(a.Select((item, i) => KeepNumbers(item,
                    Id(item) is { } id ? b.FirstOrDefault(o => Id(o) == id) : i < b.Count ? b[i] : null)).ToArray());
            case (JsonValue a, JsonValue b) when a.TryGetValue<double>(out var x) && b.TryGetValue<double>(out var y) && x == y:
                return b.DeepClone();
            default:
                return now?.DeepClone();
        }

        static string? Id(JsonNode? node) => node is JsonObject o && o["id"] is JsonValue v && v.TryGetValue<string>(out var id) ? id : null;
    }

    /// <summary>The user may have put the file there under any name.</summary>
    private static string? PathOf<T>(string folder, Func<string, string, (T?, IReadOnlyList<ContentIssue>)> parse, Func<T, string> id, string wanted) where T : class =>
        ReadFolder(folder, false, parse, []).FirstOrDefault(f => id(f.Stored.Item) == wanted).Path;

    private static void Write(string path, JsonObject json, string? old)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // A crash in the middle must not leave half a file.
        File.WriteAllText(path + ".tmp", Pack.Write(json));
        File.Move(path + ".tmp", path, overwrite: true);
        if (old is not null && !Path.GetFullPath(old).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) File.Delete(old);
    }

    private static List<(Stored<T> Stored, string Path)> Read<T>(string builtIn, string own,
        Func<string, string, (T?, IReadOnlyList<ContentIssue>)> parse, Func<T, string> id, List<ContentIssue> issues) where T : class
    {
        var all = new List<(Stored<T> Stored, string Path)>();
        foreach (var found in ReadFolder(builtIn, true, parse, issues).Concat(ReadFolder(own, false, parse, issues)))
        {
            if (all.Any(a => id(a.Stored.Item) == id(found.Stored.Item)))
                issues.Add(new(true, Path.GetFileName(found.Path), null, "id", $"another file already uses '{id(found.Stored.Item)}'"));
            else all.Add(found);
        }
        return all;
    }

    private static List<(Stored<T> Stored, string Path)> ReadFolder<T>(string folder, bool builtIn,
        Func<string, string, (T?, IReadOnlyList<ContentIssue>)> parse, List<ContentIssue> issues) where T : class
    {
        var all = new List<(Stored<T>, string)>();
        if (!Directory.Exists(folder)) return all;
        foreach (var path in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var file = Path.GetRelativePath(folder, path);
            try
            {
                var text = File.ReadAllText(path);
                var (item, found) = parse(file, text);
                issues.AddRange(found);
                if (item is not null) all.Add((new(item, JsonNode.Parse(text)!.AsObject(), builtIn, !builtIn), path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { issues.Add(new(true, file, null, "file", e.Message)); }
        }
        return all;
    }
}
