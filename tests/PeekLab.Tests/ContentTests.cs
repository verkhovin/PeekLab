using System.Text.Json.Nodes;
using PeekLab.Api;
using PeekLab.Domain;
using PeekLab.Modes.Hold;
using PeekLab.Modes.Repeek;
using Xunit;

namespace PeekLab.Tests;

/// <summary>Presets, packs, the choice of arenas and the settings of a player.</summary>
public class ContentTests
{
    private const string Pistol = """{ "formatVersion": 1, "id": "pistol", "name": "Pistol", "mode": "repeek", "settings": { "playerWeapon": "usp_silencer", "reactionMs": 380 }, "fromTheFuture": 1 }""";
    private static string Content(string folder) => Path.Combine(AppContext.BaseDirectory, "content", folder);

    private static Pack Full()
    {
        var set = JsonNode.Parse(ArenaLoaderTests.Valid)!.AsObject();
        set["arenas"]![0]!["unknownField"] = "kept";
        return new("My pack", "me", [new(ArenaLoader.Parse("a", set.ToJsonString()).Set!, set)], [new(Preset.Parse("p", Pistol).Preset!, JsonNode.Parse(Pistol)!.AsObject())]);
    }

    [Fact]
    public void Reads_a_preset()
    {
        var (preset, issues) = Preset.Parse("p.json", Pistol);
        Assert.Equal("fromTheFuture", Assert.Single(issues).Field);
        Assert.Equal(("pistol", "Pistol", "repeek"), (preset!.Id, preset.Name, preset.Mode));
        Assert.Equal("380", preset.Settings["reactionMs"]);
    }

    [Theory]
    [InlineData("\"reactionMs\": 380", "\"reactionMs\": -1", "settings.reactionMs")]
    [InlineData("\"reactionMs\": 380", "\"swingMinMs\": 4000", "settings")]
    [InlineData("\"pistol\"", "\"../../evil\"", "id")]
    [InlineData("\"repeek\"", "\"..\"", "mode")]
    [InlineData("\"formatVersion\": 1", "\"formatVersion\": 9", "formatVersion")]
    public void Refuses_a_bad_preset(string from, string to, string field)
    {
        var (preset, issues) = Preset.Parse("p.json", Pistol.Replace(from, to));
        Assert.Null(preset);
        Assert.Contains(issues, i => i.IsError && i.Field == field);
    }

    [Fact]
    public void Shipped_presets_are_valid_and_normal_is_the_default()
    {
        var (presets, issues) = Preset.LoadFolder(Content("presets"));
        Assert.Empty(issues);
        Assert.Equal(["easy", "hard", "normal"], presets.Select(p => p.Id).Order());
        Assert.Equal(new ModeSettings(), Settings.Resolve(new(), presets.Single(p => p.Id == "normal").Settings));
    }

    [Fact]
    public void The_schema_knows_the_same_settings_and_limits()
    {
        var schema = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "schemas", "preset.schema.json")))!["$defs"]!["settings"]!["properties"]!.AsObject();
        Assert.Equal(Settings.All.Select(s => s.Name), schema.Select(p => p.Key));
        foreach (var setting in Settings.All)
        {
            var known = schema[setting.Name]!;
            if (setting.Kind == SettingKind.Weapon) Assert.Equal(Settings.Weapons, known["enum"]!.AsArray().Select(w => w!.GetValue<string>()));
            if (setting.Kind == SettingKind.Choice) Assert.Equal(setting.Options!.Select(o => o.Value), known["enum"]!.AsArray().Select(o => o!.GetValue<string>()));
            if (setting.Kind is SettingKind.Whole or SettingKind.Number)
                Assert.Equal((setting.Min, setting.Max), (known["minimum"]!.GetValue<double>(), known["maximum"]!.GetValue<double>()));
        }
    }

    [Fact]
    public void A_pack_that_is_written_and_read_is_the_same()
    {
        var before = Full();
        var (after, issues) = Pack.Parse("x", before.ToJson());
        Assert.DoesNotContain(issues, i => i.IsError);
        Assert.Equal(("My pack", "me"), (after!.Name, after.Author));
        Assert.Equal(before.ToJson(), after.ToJson());
        Assert.Contains("\"kept\"", after.ToJson());
    }

    [Fact]
    public void Single_files_can_be_imported_too()
    {
        Assert.Equal("mirage-test", Pack.Parse("x", ArenaLoaderTests.Valid).Pack!.Sets.Single().Item.Id);
        Assert.Equal("pistol", Pack.Parse("x", Pistol).Pack!.Presets.Single().Item.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{ \"id\": 1, \"id\": 2 }")]
    [InlineData("{ \"formatVersion\": 1, \"kind\": \"other\", \"presets\": [] }")]
    [InlineData("{ \"formatVersion\": 1, \"kind\": \"peeklab-pack\" }")]
    [InlineData("{ \"formatVersion\": 1, \"kind\": \"peeklab-pack\", \"arenaSets\": 5 }")]
    [InlineData("{ \"formatVersion\": 1, \"kind\": \"peeklab-pack\", \"arenaSets\": [5] }")]
    [InlineData("{ \"formatVersion\": 1, \"kind\": \"peeklab-pack\", \"presets\": [{}] }")]
    [InlineData("{ \"formatVersion\": 2, \"kind\": \"peeklab-pack\", \"presets\": [{}] }")]
    public void Damaged_packs_are_refused_with_a_reason(string text)
    {
        var (pack, issues) = Pack.Parse("x", text);
        Assert.Null(pack);
        Assert.Contains(issues, i => i.IsError);
    }

    [Fact]
    public void Every_cut_of_a_pack_is_refused()
    {
        var text = Full().ToJson().TrimEnd();
        for (var length = 0; length < text.Length; length += 7) Assert.Null(Pack.Parse("x", text[..length]).Pack);
    }

    [Fact]
    public void A_pack_with_the_same_id_twice_is_refused()
    {
        var pack = Full();
        Assert.Null(Pack.Parse("x", (pack with { Sets = [pack.Sets[0], pack.Sets[0]] }).ToJson()).Pack);
    }

    // ---- choosing arenas ----

    private static ArenaSet Set(string id, string mode = "repeek", string map = "de_mirage") => new(id, id, "", map, mode,
        [.. new[] { "one", "two" }.Select(a => new ArenaDefinition(a, a, [new(default, 0, 0)], [new("s", default, 0, Stance.Stand, null, 0)], [], new Dictionary<string, string>()))]);

    private static readonly ArenaSet[] Sets = [Set("a"), Set("b"), Set("h", "hold"), Set("other", map: "de_nuke")];

    [Fact]
    public void Chooses_arenas()
    {
        var mode = new RepeekMode();
        Assert.Equal("a", ArenaChoice.Make(Sets, "de_mirage", mode, []).Choice!.Set.Id);
        Assert.Equal(["two"], ArenaChoice.Make(Sets, "de_mirage", mode, [new("b", "two")]).Choice!.Set.Arenas.Select(a => a.Id));
        var mixed = ArenaChoice.Make(Sets, "de_mirage", mode, [new("a", "one"), new("b", "one"), new("b", "one")]).Choice!;
        Assert.Equal(["a/one", "b/one"], mixed.Set.Arenas.Select(a => a.Id));
        Assert.Equal([new("a", "one", "one"), new("b", "one", "one")], mixed.Origins);
    }

    [Fact]
    public void Explains_why_arenas_cannot_be_chosen()
    {
        string Problem(IPracticeMode mode, string map, params ArenaRef[] wanted)
        {
            var (choice, problem) = ArenaChoice.Make(Sets, map, mode, wanted);
            Assert.Null(choice);
            return problem!;
        }
        Assert.Contains("no arenas for Hold on de_nuke", Problem(new HoldMode(), "de_nuke"));
        Assert.Contains("no arena set 'zzz'", Problem(new RepeekMode(), "de_mirage", new ArenaRef("zzz")));
        Assert.Contains("is for the mode 'hold'", Problem(new RepeekMode(), "de_mirage", new ArenaRef("h")));
        Assert.Contains("no arena 'three'", Problem(new RepeekMode(), "de_mirage", new ArenaRef("a", "three")));
        Assert.Contains("None of these arenas works", Problem(new HoldMode(), "de_mirage", new ArenaRef("h")));
    }

    // ---- settings of a player ----

    [Fact]
    public void Player_settings_use_the_right_order()
    {
        var (mode, player) = (new RepeekMode(), new PlayerSettings());
        var pistol = Preset.Parse("p", Pistol).Preset!;
        var arena = Set("a").Arenas[0] with { Overrides = new Dictionary<string, string> { ["reactionMs"] = "300" } };
        Assert.Null(player.Use("pistol", [pistol], mode));
        Assert.Equal((380, "usp_silencer"), (player.Resolve(mode, null).ReactionMs, player.Resolve(mode, null).PlayerWeapon));
        Assert.Equal(300, player.Resolve(mode, arena).ReactionMs);
        Assert.Null(player.Change("REACTIONMS", "200", mode));
        Assert.Equal(200, player.Resolve(mode, arena).ReactionMs);
        Assert.Null(player.Reset("reactionMs", mode));
        Assert.Equal(300, player.Resolve(mode, arena).ReactionMs);
        // A preset for one mode does nothing in another.
        Assert.Equal("ak47", player.Resolve(new HoldMode(), null).PlayerWeapon);
        Assert.NotNull(new PlayerSettings().Use("pistol", [pistol], new HoldMode()));
        Assert.NotNull(player.Use("zzz", [pistol], mode));
        Assert.Equal("pistol", player.Preset!.Id);
        Assert.Null(player.Use(null, [pistol], mode));
        Assert.Null(player.Preset);
    }

    [Fact]
    public void Choosing_a_preset_undoes_changes_to_what_it_sets()
    {
        var (mode, player) = (new RepeekMode(), new PlayerSettings());
        player.Change("reactionMs", "111", mode);
        player.Change("botCount", "2", mode);
        Assert.Null(player.Use("pistol", [Preset.Parse("p", Pistol).Preset!], mode));
        Assert.Equal((380, 2), (player.Resolve(mode, null).ReactionMs, player.Resolve(mode, null).BotCount));
    }

    [Theory]
    [InlineData("nothing", "1")]
    [InlineData("reactionMs", "fast")]
    [InlineData("swingMinMs", "4000")]
    [InlineData("playerWeapon", "ak47; quit")]
    public void A_refused_change_changes_nothing(string name, string value)
    {
        var player = new PlayerSettings();
        Assert.NotNull(player.Change(name, value, new HoldMode()));
        Assert.Empty(player.Changes);
        player.Put(name, value);
        Assert.NotNull(player.Check(new HoldMode()));
    }
}
