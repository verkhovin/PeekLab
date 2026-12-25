namespace PeekLab.Domain;

/// <summary>A named group of settings.</summary>
/// <param name="Mode">The only mode it is for, or null when it works in every mode.</param>
public sealed record Preset(string Id, string Name, string? Mode, IReadOnlyDictionary<string, string> Settings)
{
    public bool IsFor(string mode) => Mode is null || Mode == mode;

    public static (IReadOnlyList<Preset> Presets, IReadOnlyList<ContentIssue> Issues) LoadFolder(string folder) =>
        ContentFolder.Load(folder, Parse, p => p.Id);

    /// <summary>Returns no preset when there is at least one error.</summary>
    public static (Preset? Preset, IReadOnlyList<ContentIssue> Issues) Parse(string file, string json) =>
        ContentNode.ReadFile(file, json, root =>
        {
            var mode = root.Has("mode") ? root.Id("mode") : null;
            if (root.Text("id") is RatingRules.Id or "none") root.Error("id", "is reserved");
            var preset = new Preset(root.Id("id"), root.Text("name"), mode, root.Settings("settings"));
            // The order of the two limits matters more than the defaults of a mode, which are not known here.
            if (Domain.Settings.Conflict(Domain.Settings.Resolve(new(), preset.Settings)) is { } conflict) root.Error("settings", conflict);
            return preset;
        });
}
