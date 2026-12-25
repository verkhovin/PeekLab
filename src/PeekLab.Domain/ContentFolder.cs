namespace PeekLab.Domain;

internal static class ContentFolder
{
    /// <summary>Loads every JSON file below a folder. A bad file is reported and skipped.</summary>
    public static (List<T> Items, List<ContentIssue> Issues) Load<T>(
        string folder, Func<string, string, (T? Item, IReadOnlyList<ContentIssue> Issues)> parse, Func<T, string> id) where T : class
    {
        var items = new List<T>();
        var issues = new List<ContentIssue>();
        if (!Directory.Exists(folder)) return (items, [new(true, folder, null, "folder", "does not exist")]);
        foreach (var path in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var file = Path.GetRelativePath(folder, path);
            try
            {
                var (item, found) = parse(file, File.ReadAllText(path));
                issues.AddRange(found);
                if (item is null) continue;
                if (items.Any(i => id(i) == id(item))) issues.Add(new(true, file, null, "id", $"another file already uses '{id(item)}'"));
                else items.Add(item);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                issues.Add(new(true, file, null, "file", e.Message));
            }
        }
        return (items, issues);
    }
}
