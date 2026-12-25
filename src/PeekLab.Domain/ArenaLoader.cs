using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>A problem in a content file. Warnings do not stop the file from loading.</summary>
public sealed record ContentIssue(bool IsError, string File, string? Arena, string Field, string Message)
{
    public override string ToString() =>
        $"{(IsError ? "Error" : "Warning")} in {File}{(Arena is null ? "" : $", arena '{Arena}'")}, {Field}: {Message}";
}

public sealed record ArenaLoadResult(IReadOnlyList<ArenaSet> Sets, IReadOnlyList<ContentIssue> Issues);

public static partial class ArenaLoader
{
    public const int FormatVersion = 1;

    /// <summary>Loads every arena set below a folder. A bad file is reported and skipped.</summary>
    public static ArenaLoadResult LoadFolder(string folder)
    {
        var sets = new List<ArenaSet>();
        var issues = new List<ContentIssue>();
        if (!Directory.Exists(folder)) return new(sets, [new(true, folder, null, "folder", "does not exist")]);
        foreach (var path in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var file = Path.GetRelativePath(folder, path);
            try
            {
                var (set, found) = Parse(file, File.ReadAllText(path));
                issues.AddRange(found);
                if (set is null) continue;
                if (sets.Any(s => s.Id == set.Id)) issues.Add(new(true, file, null, "id", $"another file already uses '{set.Id}'"));
                else sets.Add(set);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                issues.Add(new(true, file, null, "file", e.Message));
            }
        }
        return new(sets, issues);
    }

    /// <summary>Returns no set when there is at least one error.</summary>
    public static (ArenaSet? Set, IReadOnlyList<ContentIssue> Issues) Parse(string file, string json)
    {
        var issues = new List<ContentIssue>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = new Node(doc.RootElement, "", file, null, issues);
            var version = root.Int("formatVersion", null, int.MinValue, int.MaxValue);
            if (issues.Count > 0) return (null, issues);
            if (version != FormatVersion)
            {
                root.Error("formatVersion", $"is {version}, but this version of PeekLab reads {FormatVersion}");
                return (null, issues);
            }
            var set = new ArenaSet(root.Id("id"), root.Text("name"), root.Text("author", ""), root.Id("map"), root.Id("mode"),
                root.List("arenas", required: true).Select(ReadArena).ToList());
            root.Unique("arenas", set.Arenas.Select(a => a.Id));
            root.WarnAboutUnknownFields();
            return (issues.Any(i => i.IsError) ? null : set, issues);
        }
        catch (JsonException e)
        {
            issues.Add(new(true, file, null, "file", $"is not valid JSON: {e.Message}"));
            return (null, issues);
        }
    }

    private static ArenaDefinition ReadArena(Node node)
    {
        var id = node.Id("id");
        node = node.InArena(id);
        var spawns = node.List("playerSpawns", required: true)
            .Select(n => n.Done(new PlayerSpawn(n.Point("pos"), n.Float("yaw", null, -360, 360), n.Float("pitch", 0, -89, 89)))).ToList();
        var spots = node.List("botSpots", required: true).Select(ReadSpot).ToList();
        node.Unique("botSpots", spots.Select(s => s.Id));
        var route = node.List("route", required: false).Select(n =>
        {
            var zone = new RouteZone(n.Point("pos"), n.Float("radius", null, 1, 10000), n.Texts("activates", required: false));
            foreach (var missing in zone.Activates.Where(a => spots.All(s => s.Id != a))) n.Error("activates", $"there is no bot spot '{missing}'");
            return n.Done(zone);
        }).ToList();
        return node.Done(new ArenaDefinition(id, node.Text("name"), spawns, spots, route, node.Overrides("overrides")));
    }

    private static BotSpot ReadSpot(Node node) => node.Done(new BotSpot(
        node.Id("id"), node.Point("pos"), node.Float("yaw", null, -360, 360),
        node.OneOf("stance", Stance.Stand), node.Child("swing") is { } swing ? ReadSwing(swing) : null,
        node.Float("weight", 1, 0.001f, 1000), node.Float("jitterRadius", 0, 0, 128)));

    private static SwingData ReadSwing(Node node)
    {
        var swing = new SwingData(node.Many<Side>("directions"), node.Many<SwingStyle>("styles"),
            node.Int("minDelayMs", null, 0, 60000), node.Int("maxDelayMs", null, 0, 60000), node.Float("maxDistance", null, 1, 1000));
        if (swing.MinDelayMs > swing.MaxDelayMs) node.Error("minDelayMs", $"{swing.MinDelayMs} is above maxDelayMs, {swing.MaxDelayMs}");
        return node.Done(swing);
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]*$")]
    private static partial Regex IdPattern();

    /// <summary>One JSON object that knows where it is, so that every message can name the field.</summary>
    private sealed class Node(JsonElement json, string path, string file, string? arena, List<ContentIssue> issues)
    {
        private readonly HashSet<string> _known = [];

        public Node InArena(string id)
        {
            var node = new Node(json, path, file, id, issues);
            node._known.UnionWith(_known);
            return node;
        }

        public void Error(string field, string message) => issues.Add(new(true, file, arena, path + field, message));

        public T Done<T>(T value)
        {
            WarnAboutUnknownFields();
            return value;
        }

        public void WarnAboutUnknownFields()
        {
            if (json.ValueKind != JsonValueKind.Object) return;
            foreach (var property in json.EnumerateObject().Where(p => !_known.Contains(p.Name)))
                issues.Add(new(false, file, arena, path + property.Name, "is not a known field and is ignored"));
        }

        public string Text(string name, string? fallback = null)
        {
            if (Get(name, fallback is null) is not { } value) return fallback ?? "";
            if (value.ValueKind == JsonValueKind.String && (fallback is not null || !string.IsNullOrWhiteSpace(value.GetString()))) return value.GetString()!;
            Error(name, "must be text");
            return "";
        }

        public string Id(string name)
        {
            var id = Text(name);
            if (id != "" && !IdPattern().IsMatch(id)) Error(name, $"'{id}' may only use a-z, 0-9, - and _");
            return id;
        }

        public float Float(string name, float? fallback, float min, float max)
        {
            if (Get(name, fallback is null) is not { } value) return fallback ?? 0;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var number) && number >= min && number <= max) return number;
            Error(name, $"must be a number from {Show(min)} to {Show(max)}");
            return 0;
        }

        public int Int(string name, int? fallback, int min, int max)
        {
            if (Get(name, fallback is null) is not { } value) return fallback ?? 0;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= min && number <= max) return number;
            Error(name, min == int.MinValue ? "must be a whole number" : $"must be a whole number from {min} to {max}");
            return 0;
        }

        public Vec3 Point(string name)
        {
            if (Get(name, true) is not { } value) return default;
            if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 3
                && value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var f) && MathF.Abs(f) <= 32768))
                return new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle());
            Error(name, "must be three numbers: [x, y, z]");
            return default;
        }

        public T OneOf<T>(string name, T fallback) where T : struct, Enum =>
            Get(name, false) is { } value ? Read<T>(name, value) ?? fallback : fallback;

        public IReadOnlyList<T> Many<T>(string name) where T : struct, Enum
        {
            if (Get(name, true) is not { } value) return [];
            if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0)
                return value.EnumerateArray().Select(v => Read<T>(name, v)).OfType<T>().Distinct().ToList();
            Error(name, "must be a list with at least one entry");
            return [];
        }

        public IReadOnlyList<string> Texts(string name, bool required)
        {
            if (Get(name, required) is not { } value) return [];
            if (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String))
                return value.EnumerateArray().Select(v => v.GetString()!).ToList();
            Error(name, "must be a list of texts");
            return [];
        }

        public Node? Child(string name)
        {
            if (Get(name, false) is not { } value) return null;
            if (value.ValueKind == JsonValueKind.Object) return new(value, $"{path}{name}.", file, arena, issues);
            Error(name, "must be an object or null");
            return null;
        }

        public IReadOnlyList<Node> List(string name, bool required)
        {
            if (Get(name, required) is not { } value) return [];
            if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.Object))
                Error(name, "must be a list of objects");
            else if (required && value.GetArrayLength() == 0)
                Error(name, "needs at least one entry");
            else
                return value.EnumerateArray().Select((v, i) => new Node(v, $"{path}{name}[{i}].", file, arena, issues)).ToList();
            return [];
        }

        public IReadOnlyDictionary<string, string> Overrides(string name)
        {
            var result = new Dictionary<string, string>();
            if (Child(name) is not { } child || Get(name, false) is not { } value) return result;
            foreach (var property in value.EnumerateObject())
            {
                var text = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : property.Value.GetRawText();
                if (Settings.All.FirstOrDefault(s => s.Name == property.Name) is not { } setting)
                    issues.Add(new(false, file, arena, $"{path}{name}.{property.Name}", "is not a known setting and is ignored"));
                else if (setting.Write(new ModeSettings(), text) is null)
                    child.Error(property.Name, $"must be {setting.Allowed}");
                else result[property.Name] = text;
            }
            return result;
        }

        public void Unique(string name, IEnumerable<string> ids)
        {
            foreach (var id in ids.Where(i => i != "").GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key)) Error(name, $"the ID '{id}' is used more than once");
        }

        private T? Read<T>(string name, JsonElement value) where T : struct, Enum
        {
            var names = Enum.GetNames<T>().Select(n => n.ToLowerInvariant()).ToList();
            if (value.ValueKind == JsonValueKind.String && names.Contains(value.GetString()!)) return Enum.Parse<T>(value.GetString()!, true);
            Error(name, $"must be one of: {string.Join(", ", names)}");
            return null;
        }

        private JsonElement? Get(string name, bool required)
        {
            _known.Add(name);
            if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null) return value;
            if (required) Error(name, "is missing");
            return null;
        }

        private static string Show(float v) => v.ToString(CultureInfo.InvariantCulture);
    }
}
