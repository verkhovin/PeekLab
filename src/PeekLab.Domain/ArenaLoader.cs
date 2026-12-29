using System.Text.Json;
using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>A problem in a content file. Warnings do not stop the file from loading.</summary>
public sealed record ContentIssue(bool IsError, string File, string? Arena, string Field, string Message)
{
    public override string ToString() =>
        $"{(IsError ? "Error" : "Warning")} in {File}{(Arena is null ? "" : $", arena '{Arena}'")}, {Field}: {Message}";
}

public sealed record ArenaLoadResult(IReadOnlyList<ArenaSet> Sets, IReadOnlyList<ContentIssue> Issues);

public static class ArenaLoader
{
    /// <summary>Whether a text can be an ID. IDs are also file names.</summary>
    public static bool IsId(string text) => ContentNode.IsId(text);

    /// <summary>Loads every arena set below a folder. A bad file is reported and skipped.</summary>
    public static ArenaLoadResult LoadFolder(string folder)
    {
        var (sets, issues) = ContentFolder.Load(folder, Parse, s => s.Id);
        return new(sets, issues);
    }

    /// <summary>Returns no set when there is at least one error.</summary>
    public static (ArenaSet? Set, IReadOnlyList<ContentIssue> Issues) Parse(string file, string json)
    {
        return ContentNode.ReadFile(file, json, root =>
        {
            var set = new ArenaSet(root.Id("id"), root.Text("name"), root.Text("author", ""), root.Id("map"), root.Id("mode"),
                root.List("arenas", required: true).Select(ReadArena).ToList());
            root.Unique("arenas", set.Arenas.Select(a => a.Id));
            return set;
        });
    }

    private static ArenaDefinition ReadArena(ContentNode node)
    {
        var id = node.Id("id");
        node = node.InArena(id);
        var spawns = node.List("playerSpawns", required: true)
            .Select(n => n.Done(new PlayerSpawn(n.Point("pos"), n.Float("yaw", null, -360, 360), n.Float("pitch", 0, -89, 89)))).ToList();
        var spots = node.List("botSpots", required: true).Select(ReadSpot).ToList();
        node.Unique("botSpots", spots.Select(s => s.Id));
        if (spots.Count > PeekLabApi.MaxBots) node.Warn("botSpots", $"has {spots.Count} bots, but one rep can have at most {PeekLabApi.MaxBots}");
        for (var i = 0; i < spots.Count; i++)
        {
            if (spots[i].Swing?.AfterDeathOf is not { } leader) continue;
            var field = $"botSpots[{i}].swing.afterDeathOf";
            if (spots.All(s => s.Id != leader)) node.Error(field, $"there is no bot spot '{leader}'");
            else if (NeverStarts(spots, spots[i])) node.Error(field, "bots cannot wait for each other in a circle");
        }
        var route = node.List("route", required: false).Select(n =>
        {
            var zone = new RouteZone(n.Point("pos"), n.Float("radius", null, 1, 10000), n.Texts("activates", required: false));
            foreach (var missing in zone.Activates.Where(a => spots.All(s => s.Id != a))) n.Error("activates", $"there is no bot spot '{missing}'");
            return n.Done(zone);
        }).ToList();
        return node.Done(new ArenaDefinition(id, node.Text("name"), spawns, spots, route, node.Settings("overrides")));
    }

    private static bool NeverStarts(IReadOnlyList<BotSpot> spots, BotSpot? spot)
    {
        for (var steps = 0; steps <= spots.Count; steps++)
        {
            if (spot?.Swing?.AfterDeathOf is not { } leader) return false;
            spot = spots.FirstOrDefault(s => s.Id == leader);
        }
        return true;
    }

    private static BotSpot ReadSpot(ContentNode node)
    {
        // Until December 2026, these two decided together with a setting who plays.
        node.Ignore("weight");
        node.Ignore("always");
        return node.Done(new BotSpot(
            node.Id("id"), node.Point("pos"), node.Float("yaw", null, -360, 360),
            node.OneOf("stance", Stance.Stand), node.Child("swing") is { } swing ? ReadSwing(swing) : null,
            node.Float("jitterRadius", 0, 0, 128), node.Float("chance", 1, 0.01f, 1)));
    }

    private static SwingData ReadSwing(ContentNode node)
    {
        var leader = node.Text("afterDeathOf", "") is { Length: > 0 } id ? id : null;
        var swing = new SwingData(node.Many<Side>("directions"), node.Many("styles", leader is null ? SwingData.Mix : SwingData.TradeMix),
            node.Int("minDelayMs", null, 0, 60000), node.Int("maxDelayMs", null, 0, 60000), node.Float("maxDistance", null, 1, 1000), leader);
        if (swing.MinDelayMs > swing.MaxDelayMs) node.Error("minDelayMs", $"{swing.MinDelayMs} is above maxDelayMs, {swing.MaxDelayMs}");
        return node.Done(swing);
    }
}
