using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>One JSON object that knows where it is, so that every message can name the field.</summary>
internal sealed partial class ContentNode(JsonElement json, string path, string file, string? arena, List<ContentIssue> issues)
{
    private readonly HashSet<string> _known = [];

    public ContentNode InArena(string id)
    {
        var node = new ContentNode(json, path, file, id, issues);
        node._known.UnionWith(_known);
        return node;
    }

    public string File => file;

    public bool Has(string name) => json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null;

    public void Add(IEnumerable<ContentIssue> more) => issues.AddRange(more);

    public void Error(string field, string message) => issues.Add(new(true, file, arena, path + field, message));

    public void Warn(string field, string message) => issues.Add(new(false, file, arena, path + field, message));

    /// <summary>For a field of older files that means nothing any more.</summary>
    public void Ignore(string name) => Get(name, false);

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
        if (id != "" && !IdPattern().IsMatch(id)) Error(name, $"'{id}' may only use a-z, 0-9, - and _, up to 64 characters");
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

    public IReadOnlyList<T> Many<T>(string name, IReadOnlyList<T>? fallback = null) where T : struct, Enum
    {
        if (Get(name, fallback is null) is not { } value) return fallback ?? [];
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

    public ContentNode? Child(string name)
    {
        if (Get(name, false) is not { } value) return null;
        if (value.ValueKind == JsonValueKind.Object) return new(value, $"{path}{name}.", file, arena, issues);
        Error(name, "must be an object or null");
        return null;
    }

    public IReadOnlyList<ContentNode> List(string name, bool required)
    {
        if (Get(name, required) is not { } value) return [];
        if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.Object))
            Error(name, "must be a list of objects");
        else if (required && value.GetArrayLength() == 0)
            Error(name, "needs at least one entry");
        else
            return value.EnumerateArray().Select((v, i) => new ContentNode(v, $"{path}{name}[{i}].", file, arena, issues)).ToList();
        return [];
    }

    public IReadOnlyDictionary<string, string> Settings(string name)
    {
        var result = new Dictionary<string, string>();
        if (Child(name) is not { } child || Get(name, false) is not { } value) return result;
        foreach (var property in value.EnumerateObject())
        {
            var text = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : property.Value.GetRawText();
            if (Domain.Settings.All.FirstOrDefault(s => s.Name == property.Name) is not { } setting)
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

    /// <summary>Reads a whole file. Returns nothing when there is at least one error.</summary>
    public static (T? Item, IReadOnlyList<ContentIssue> Issues) ReadFile<T>(string file, string json, Func<ContentNode, T> read) where T : class
    {
        var issues = new List<ContentIssue>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = new ContentNode(doc.RootElement, "", file, null, issues);
            // Lets editors such as VS Code find our JSON Schema.
            root._known.Add("$schema");
            var version = root.Int("formatVersion", null, int.MinValue, int.MaxValue);
            if (issues.Count > 0) return (null, issues);
            if (version != FormatVersion)
            {
                root.Error("formatVersion", $"is {version}, but this version of PeekLab reads {FormatVersion}");
                return (null, issues);
            }
            var item = read(root);
            root.WarnAboutUnknownFields();
            return (issues.Any(i => i.IsError) ? null : item, issues);
        }
        catch (JsonException e)
        {
            issues.Add(new(true, file, null, "file", $"is not valid JSON: {e.Message}"));
            return (null, issues);
        }
    }

    public const int FormatVersion = 1;

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,63}$")]
    private static partial Regex IdPattern();

    public static bool IsId(string id) => IdPattern().IsMatch(id);
}
