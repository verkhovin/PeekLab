using System.Text.Json.Nodes;
using PeekLab.Api;
using PeekLab.Domain;
using Xunit;

namespace PeekLab.Tests;

public class ArenaLoaderTests
{
    internal const string Valid = """
        {
          "formatVersion": 1, "id": "mirage-test", "name": "Test", "author": "me", "map": "de_mirage", "mode": "repeek",
          "arenas": [{
            "id": "one", "name": "One",
            "playerSpawns": [{ "pos": [1, 2, 3], "yaw": 90, "pitch": 5 }],
            "botSpots": [
              { "id": "a", "pos": [100.5, 200, -8], "yaw": 270, "stance": "crouch", "weight": 2, "always": true, "chance": 0.25, "jitterRadius": 8,
                "swing": { "directions": ["left"], "styles": ["wide", "jiggle"], "minDelayMs": 300, "maxDelayMs": 1500, "maxDistance": 96 } },
              { "id": "b", "pos": [0, 0, 0], "yaw": 0, "swing": null }
            ],
            "route": [{ "pos": [0, 0, 0], "radius": 50, "activates": ["a"] }],
            "overrides": { "reactionMs": 300, "playerWeapon": "awp", "headshotOnly": true }
          }]
        }
        """;

    [Fact]
    public void Reads_every_field()
    {
        var (set, issues) = ArenaLoader.Parse("f.json", Valid);
        Assert.Empty(issues);
        var arena = Assert.Single(set!.Arenas);
        Assert.Equal(("mirage-test", "Test", "me", "de_mirage", "repeek"), (set.Id, set.Name, set.Author, set.Map, set.Mode));
        Assert.Equal(new PlayerSpawn(new(1, 2, 3), 90, 5), arena.PlayerSpawns[0]);
        var a = arena.BotSpots[0];
        Assert.Equal((new Vec3(100.5f, 200, -8), 270f, Stance.Crouch, 0.25f, 8f), (a.Position, a.Yaw, a.Stance, a.Chance, a.JitterRadius));
        Assert.Equal([Side.Left], a.Swing!.Directions);
        Assert.Equal([SwingStyle.Wide, SwingStyle.Jiggle], a.Swing.Styles);
        Assert.Equal((300, 1500, 96f), (a.Swing.MinDelayMs, a.Swing.MaxDelayMs, a.Swing.MaxDistance));
        Assert.Null(arena.BotSpots[1].Swing);
        Assert.Equal(["a"], arena.Route[0].Activates);
        var s = Settings.Resolve(new(), arena.Overrides);
        Assert.Equal((300, "awp", true), (s.ReactionMs, s.PlayerWeapon, s.HeadshotOnly));
    }

    // Each case changes one value of the valid file. The path starts at the first arena, or at the root with a leading "/".
    [Theory]
    [InlineData("/formatVersion", "2", "formatVersion")]
    [InlineData("/formatVersion", null, "formatVersion")]
    [InlineData("/id", "\"Has Spaces\"", "id")]
    [InlineData("/map", null, "map")]
    [InlineData("/arenas", "[]", "arenas")]
    [InlineData("/arenas", "5", "arenas")]
    [InlineData("name", "\"\"", "arenas[0].name")]
    [InlineData("playerSpawns", "[]", "arenas[0].playerSpawns")]
    [InlineData("playerSpawns", null, "arenas[0].playerSpawns")]
    [InlineData("botSpots", "[]", "arenas[0].botSpots")]
    [InlineData("botSpots.0.id", "\"b\"", "arenas[0].botSpots")]
    [InlineData("botSpots.0.pos", "[1, 2]", "arenas[0].botSpots[0].pos")]
    [InlineData("botSpots.0.pos", "[1, 2, 99999]", "arenas[0].botSpots[0].pos")]
    [InlineData("botSpots.0.yaw", "\"north\"", "arenas[0].botSpots[0].yaw")]
    [InlineData("botSpots.0.chance", "0", "arenas[0].botSpots[0].chance")]
    [InlineData("botSpots.0.stance", "\"lying\"", "arenas[0].botSpots[0].stance")]
    [InlineData("botSpots.0.swing.minDelayMs", "2000", "arenas[0].botSpots[0].swing.minDelayMs")]
    [InlineData("botSpots.0.swing.directions", "[\"up\"]", "arenas[0].botSpots[0].swing.directions")]
    [InlineData("botSpots.0.swing.styles", "[\"moonwalk\"]", "arenas[0].botSpots[0].swing.styles")]
    [InlineData("botSpots.0.swing.styles", "[]", "arenas[0].botSpots[0].swing.styles")]
    [InlineData("botSpots.0.swing.afterDeathOf", "\"nobody\"", "arenas[0].botSpots[0].swing.afterDeathOf")]
    [InlineData("botSpots.0.swing.afterDeathOf", "\"a\"", "arenas[0].botSpots[0].swing.afterDeathOf")]
    [InlineData("route.0.activates", "[\"nobody\"]", "arenas[0].route[0].activates")]
    [InlineData("overrides.reactionMs", "-5", "arenas[0].overrides.reactionMs")]
    [InlineData("overrides.playerWeapon", "\"ak47; quit\"", "arenas[0].overrides.playerWeapon")]
    public void Rejects_a_bad_value_and_names_the_field(string path, string? value, string field)
    {
        var root = JsonNode.Parse(Valid)!;
        var steps = path.TrimStart('/').Split('.');
        var node = path[0] == '/' ? root : root["arenas"]![0]!;
        foreach (var step in steps[..^1]) node = int.TryParse(step, out var i) ? node[i]! : node[step]!;
        if (value is null) node.AsObject().Remove(steps[^1]);
        else node[steps[^1]] = JsonNode.Parse(value);

        var (set, issues) = ArenaLoader.Parse("bad.json", root.ToJsonString());
        Assert.Null(set);
        var error = issues.First(i => i.IsError);
        Assert.Equal(("bad.json", field), (error.File, error.Field));
        Assert.Equal(path[0] == '/' ? null : "one", error.Arena);
    }

    [Fact]
    public void Swing_without_styles_is_a_mix_and_a_trader_comes_to_fight()
    {
        IReadOnlyList<SwingStyle> Styles(string? leader)
        {
            var root = JsonNode.Parse(Valid)!;
            var swing = root["arenas"]![0]!["botSpots"]![0]!["swing"]!.AsObject();
            swing.Remove("styles");
            if (leader is not null) swing["afterDeathOf"] = leader;
            var (set, issues) = ArenaLoader.Parse("f.json", root.ToJsonString());
            Assert.True(set is not null, string.Join(", ", issues));
            return set.Arenas[0].BotSpots[0].Swing!.Styles;
        }
        Assert.Equal(SwingData.Mix, Styles(null));
        Assert.Equal(SwingData.TradeMix, Styles("b"));
    }

    [Fact]
    public void Rejects_duplicate_arena_ids()
    {
        var root = JsonNode.Parse(Valid)!;
        root["arenas"]!.AsArray().Add(root["arenas"]![0]!.DeepClone());
        var (set, issues) = ArenaLoader.Parse("f.json", root.ToJsonString());
        Assert.Null(set);
        var issue = Assert.Single(issues);
        Assert.Equal("arenas", issue.Field);
        Assert.Contains("'one'", issue.Message);
    }

    [Fact]
    public void Unknown_fields_only_warn()
    {
        var root = JsonNode.Parse(Valid)!;
        root["colour"] = "red";
        root["arenas"]![0]!["botSpots"]![0]!["hat"] = 1;
        root["arenas"]![0]!["overrides"]!["speed"] = 1;
        var (set, issues) = ArenaLoader.Parse("f.json", root.ToJsonString());
        Assert.NotNull(set);
        Assert.All(issues, i => Assert.False(i.IsError));
        Assert.Equal(["arenas[0].botSpots[0].hat", "arenas[0].overrides.speed", "colour"], issues.Select(i => i.Field).Order());
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ nope")]
    [InlineData("[]")]
    [InlineData("null")]
    public void Broken_json_is_an_error_not_a_crash(string json)
    {
        var (set, issues) = ArenaLoader.Parse("f.json", json);
        Assert.Null(set);
        Assert.Contains(issues, i => i.IsError);
    }

    [Fact]
    public void One_bad_file_does_not_stop_the_others()
    {
        var folder = Directory.CreateTempSubdirectory("peeklab-test").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "1-bad.json"), "{");
            File.WriteAllText(Path.Combine(folder, "2-good.json"), Valid);
            File.WriteAllText(Path.Combine(folder, "3-same-id.json"), Valid);
            var result = ArenaLoader.LoadFolder(folder);
            Assert.Single(result.Sets);
            Assert.Equal(["1-bad.json", "3-same-id.json"], result.Issues.Select(i => i.File));
        }
        finally { Directory.Delete(folder, true); }
        Assert.Single(ArenaLoader.LoadFolder(folder).Issues);
    }

    [Fact]
    public void Shipped_arenas_are_valid()
    {
        var result = ArenaLoader.LoadFolder(Path.Combine(AppContext.BaseDirectory, "content", "arenas"));
        Assert.Empty(result.Issues);
        Assert.Contains(result.Sets, s => s is { Map: "de_mirage", Mode: "repeek" } && s.Arenas[0].BotSpots.Count >= 5);
    }
}
