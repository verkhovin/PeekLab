using System.Text.Json;
using System.Text.Json.Nodes;
using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>An arena set or preset together with its JSON, which can have fields that this version does not know.</summary>
public sealed record PackItem<T>(T Item, JsonObject Json);

/// <summary>One file with arena sets and presets, for sharing. It holds only data.</summary>
public sealed record Pack(string Name, string Author, IReadOnlyList<PackItem<ArenaSet>> Sets, IReadOnlyList<PackItem<Preset>> Presets)
{
    public const string Kind = "peeklab-pack", Extension = ".peeklab.json";
    private static readonly JsonSerializerOptions Readable = new()
    {
        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Write(JsonNode json) => json.ToJsonString(Readable) + "\n";

    public string ToJson() => Write(new JsonObject
    {
        ["formatVersion"] = ContentNode.FormatVersion,
        ["kind"] = Kind,
        ["name"] = Name,
        ["author"] = Author,
        ["arenaSets"] = new JsonArray(Sets.Select(s => s.Json.DeepClone()).ToArray()),
        ["presets"] = new JsonArray(Presets.Select(p => p.Json.DeepClone()).ToArray()),
    });

    /// <summary>
    /// Reads a pack, or a single arena set or preset file. A bad part makes the whole file bad, because half a pack is confusing.
    /// </summary>
    public static (Pack? Pack, IReadOnlyList<ContentIssue> Issues) Parse(string file, string text)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(text) as JsonObject; }
        // A key that is used twice is an ArgumentException, and only shows up when the object is read.
        catch (JsonException e) { return Bad($"is not valid JSON: {e.Message}"); }
        try
        {
            if (root is null) return Bad("must be a JSON object");
            if (root.ContainsKey("arenas")) return One(ArenaLoader.Parse(file, text), set => new(set.Name, set.Author, [new(set, root)], []));
            if (root.ContainsKey("settings")) return One(Preset.Parse(file, text), preset => new(preset.Name, "", [], [new(preset, root)]));
            if (!root.ContainsKey("kind")) return Bad("is not a PeekLab pack, arena set or preset");

            var (pack, issues) = ContentNode.ReadFile(file, text, node =>
            {
                if (node.Text("kind") is not Kind and not "") node.Error("kind", $"must be {Kind}");
                var sets = Items(node, "arenaSets", root, ArenaLoader.Parse);
                var presets = Items(node, "presets", root, Preset.Parse);
                node.Unique("arenaSets", sets.Select(s => s.Item.Id));
                node.Unique("presets", presets.Select(p => p.Item.Id));
                if (root["arenaSets"] is not JsonArray { Count: > 0 } && root["presets"] is not JsonArray { Count: > 0 }) node.Error("arenaSets", "is empty, and there are no presets either");
                return new Pack(node.Text("name", ""), node.Text("author", ""), sets, presets);
            });
            return (pack, issues);
        }
        catch (ArgumentException e) { return Bad($"is not valid JSON: {e.Message}"); }

        (Pack?, IReadOnlyList<ContentIssue>) Bad(string message) => (null, [new(true, file, null, "file", message)]);

        static (Pack?, IReadOnlyList<ContentIssue>) One<T>((T? Item, IReadOnlyList<ContentIssue> Issues) read, Func<T, Pack> pack) where T : class =>
            (read.Item is null ? null : pack(read.Item), read.Issues);
    }

    private static List<PackItem<T>> Items<T>(ContentNode node, string name, JsonObject root,
        Func<string, string, (T?, IReadOnlyList<ContentIssue>)> parse) where T : class
    {
        var items = new List<PackItem<T>>();
        // List() reports it when the field is not a list of objects.
        if (node.List(name, required: false).Count == 0) return items;
        foreach (var (json, i) in root[name]!.AsArray().Select((j, i) => ((JsonObject)j!, i)))
        {
            var (item, issues) = parse($"{node.File}, {name}[{i}]", json.ToJsonString());
            node.Add(issues);
            if (item is not null) items.Add(new(item, json));
        }
        return items;
    }
}
