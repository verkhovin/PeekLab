using System.Text.Json.Nodes;
using PeekLab.Domain;

namespace PeekLab.Panel;

public enum ImportAction { Add, Replace, KeepBoth, Skip }

/// <param name="Taken">Whether the user already has this ID: null, "user" or "builtIn".</param>
public sealed record ImportItem(ContentKind Kind, string Id, string Name, string? Map, string? Mode, int Arenas, string? Taken);
/// <param name="Items">What is inside. Empty when the file is refused.</param>
/// <param name="MissingModes">Modes that the server does not have, so these arenas cannot be played yet.</param>
public sealed record ImportCheck(string Name, string Author, IReadOnlyList<ImportItem> Items, IReadOnlyList<string> MissingModes, IReadOnlyList<ContentIssue> Issues);
public sealed record ImportChoice(ContentKind Kind, string Id, ImportAction Action);
public sealed record ContentRef(ContentKind Kind, string Id);

/// <summary>Import, export, copy and delete. Each method returns what to tell the user when it did not work.</summary>
public sealed class LibraryService(IContentStore store, PluginLink link, LiveFeed live)
{
    private readonly Lock _lock = new();

    public Library Load(string user) => store.Load(user);

    public PluginContent ForPlugin(string user)
    {
        var library = store.Load(user);
        return new(library.Sets.Select(s => s.Json.ToJsonString()).ToList(), library.Presets.Select(p => p.Json.ToJsonString()).ToList());
    }

    public ImportCheck Check(string user, string file, string text)
    {
        var (pack, issues) = Pack.Parse(file, text);
        if (pack is null) return new("", "", [], [], issues);
        var library = store.Load(user);
        var items = pack.Sets.Select(s => new ImportItem(ContentKind.ArenaSet, s.Item.Id, s.Item.Name, s.Item.Map, s.Item.Mode, s.Item.Arenas.Count, Taken(ContentKind.ArenaSet, s.Item.Id)))
            .Concat(pack.Presets.Select(p => new ImportItem(ContentKind.Preset, p.Item.Id, p.Item.Name, null, p.Item.Mode, 0, Taken(ContentKind.Preset, p.Item.Id)))).ToList();
        var known = link.State?.Modes.Select(m => m.Id).ToHashSet();
        var missing = known is null ? [] : items.Select(i => i.Mode).OfType<string>().Distinct().Where(m => !known.Contains(m)).ToList();
        return new(pack.Name, pack.Author, items, missing, issues);

        string? Taken(ContentKind kind, string id) => library.BuiltIn(kind, id) switch { null => null, true => "builtIn", false => "user" };
    }

    public async Task<string?> Import(string user, string file, string text, IReadOnlyList<ImportChoice> choices)
    {
        if (Pack.Parse(file, text).Pack is not { } pack) return "This file has errors.";
        lock (_lock)
        {
            // All choices are checked first, so that a refused import changes nothing.
            var library = store.Load(user);
            foreach (var (kind, id, action) in choices)
            {
                var taken = library.BuiltIn(kind, id);
                if (action == ImportAction.Replace && taken == true) return $"'{id}' is built in and cannot be replaced.";
                if (action == ImportAction.Add && taken is not null) return $"'{id}' exists already. Choose what to do with it.";
            }
            foreach (var set in pack.Sets)
                if (NewId(ContentKind.ArenaSet, set.Item.Id) is { } id)
                    store.Save(user, set.Item with { Id = id }, WithId(set.Json, id, null));
            foreach (var preset in pack.Presets)
                if (NewId(ContentKind.Preset, preset.Item.Id) is { } id)
                    store.Save(user, preset.Item with { Id = id }, WithId(preset.Json, id, null));

            string? NewId(ContentKind kind, string id) => choices.FirstOrDefault(c => c.Kind == kind && c.Id == id)?.Action switch
            {
                ImportAction.Add or ImportAction.Replace => id,
                ImportAction.KeepBoth => FreeId(library, kind, id),
                _ => null,
            };
        }
        await Changed();
        return null;
    }

    public (string? File, string? Text) Export(string user, IReadOnlyList<ContentRef> items, string name, string author)
    {
        var library = store.Load(user);
        var sets = library.Sets.Where(s => items.Contains(new(ContentKind.ArenaSet, s.Item.Id))).Select(s => new PackItem<Api.ArenaSet>(s.Item, s.Json)).ToList();
        var presets = library.Presets.Where(p => items.Contains(new(ContentKind.Preset, p.Item.Id))).Select(p => new PackItem<Preset>(p.Item, p.Json)).ToList();
        if (sets.Count + presets.Count == 0) return default;
        if (name.Trim() == "") name = sets.Count > 0 ? sets[0].Item.Name : presets[0].Item.Name;
        var file = string.Concat(name.Trim().ToLowerInvariant().Select(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '-')).Trim('-');
        while (file.Contains("--")) file = file.Replace("--", "-");
        if (file == "") file = "arenas";
        return ($"{(file.Length > 60 ? file[..60].TrimEnd('-') : file)}{Pack.Extension}", new Pack(name.Trim(), author.Trim(), sets, presets).ToJson());
    }

    public async Task<string?> Copy(string user, ContentRef item)
    {
        lock (_lock)
        {
            var library = store.Load(user);
            var id = FreeId(library, item.Kind, item.Id);
            if (item.Kind == ContentKind.ArenaSet)
            {
                if (library.Sets.FirstOrDefault(s => s.Item.Id == item.Id) is not { } set) return "It does not exist any more.";
                store.Save(user, set.Item with { Id = id }, WithId(set.Json, id, $"{set.Item.Name} (copy)"));
            }
            else
            {
                if (library.Presets.FirstOrDefault(p => p.Item.Id == item.Id) is not { } preset) return "It does not exist any more.";
                store.Save(user, preset.Item with { Id = id }, WithId(preset.Json, id, $"{preset.Item.Name} (copy)"));
            }
        }
        await Changed();
        return null;
    }

    public async Task<string?> Delete(string user, ContentRef item)
    {
        lock (_lock)
        {
            if (store.Load(user).BuiltIn(item.Kind, item.Id) == true) return "Built-in content cannot be deleted.";
            if (!store.Delete(user, item.Kind, item.Id)) return "It does not exist any more.";
            if (item.Kind == ContentKind.ArenaSet) store.DeleteDraft(user, item.Id);
        }
        await Changed();
        return null;
    }

    /// <summary>Adds or replaces a set of the user. The caller has checked it.</summary>
    public async Task Put(string user, Api.ArenaSet set, JsonObject json)
    {
        lock (_lock) store.Save(user, set, json);
        await Changed();
    }

    private async Task Changed()
    {
        await link.SendContent();
        live.LibraryChanged();
    }

    private static string FreeId(Library library, ContentKind kind, string id)
    {
        // IDs have at most 64 characters.
        var start = id.Length > 58 ? id[..58] : id;
        for (var n = 2; ; n++)
            if (library.BuiltIn(kind, $"{start}-{n}") is null) return $"{start}-{n}";
    }

    private static JsonObject WithId(JsonObject json, string id, string? name)
    {
        var copy = json.DeepClone().AsObject();
        copy["id"] = id;
        if (name is not null) copy["name"] = name;
        return copy;
    }
}
