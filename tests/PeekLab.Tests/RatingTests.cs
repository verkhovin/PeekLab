using PeekLab.Domain;
using PeekLab.Modes.Clear;
using PeekLab.Modes.Hold;
using Xunit;

namespace PeekLab.Tests;

public class RatingTests
{
    private static readonly string Json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "content", "rating.json"));
    private static readonly RatingRules Rules = RatingRules.Parse("rating.json", Json).Rules!;
    private static readonly HoldMode Hold = new();

    private static (RatingBook Book, PlayerSettings Player) Rated()
    {
        var book = new RatingBook();
        book.Open(Rules, new Dictionary<string, ModeRating> { ["hold"] = new(1200, 50) });
        var player = new PlayerSettings(book);
        Assert.Null(player.Use("rating", [], Hold));
        return (book, player);
    }

    [Fact]
    public void Shipped_rules_are_valid() => Assert.Empty(RatingRules.Parse("rating.json", Json).Issues);

    [Theory]
    [InlineData("\"rating\": 1000", "\"rating\": 5", "levels")]
    [InlineData("\"start\": 1000", "\"start\": 99", "start")]
    [InlineData("\"reactionMs\": 450", "\"shotIntervalMs\": 450", "levels")]
    [InlineData("\"reactionMs\": 450", "\"headshotOnly\": true", "levels[3].settings")]
    [InlineData("\"targetWinShare\": 0.6", "\"targetWinShare\": 1", "targetWinShare")]
    [InlineData("\"levels\"", "\"other\"", "levels")]
    public void Bad_rules_are_refused(string from, string to, string field)
    {
        var (rules, issues) = RatingRules.Parse("rating.json", Json.Replace(from, to));
        Assert.Null(rules);
        Assert.Contains(issues, i => i.IsError && i.Field == field);
    }

    [Fact]
    public void Wins_and_losses_move_the_rating()
    {
        Assert.Equal((1040, 1), (Math.Round(Rules.After(Rules.New, true).Now.Value, 6), Rules.After(Rules.New, true).Now.Reps));
        Assert.Equal(-60, Rules.After(Rules.New, false).By, 6);
        Assert.Equal(8, Rules.After(new(1000, 20), true).By, 6);
        Assert.Equal(-12, Rules.After(new(1000, 20), false).By, 6);
        // Six wins and four losses cancel out.
        var rating = new ModeRating(1000, 100);
        for (var i = 0; i < 10; i++) rating = Rules.After(rating, i < 6).Now;
        Assert.Equal(1000, rating.Value, 6);
    }

    [Fact]
    public void The_rating_stays_within_the_levels()
    {
        Assert.Equal((200, 0), (Rules.After(new(200, 5), false).Now.Value, Rules.After(new(200, 5), false).By));
        Assert.Equal(1800, Rules.After(new(1799, 5), true).Now.Value);
    }

    [Fact]
    public void Levels_change_evenly()
    {
        Assert.Equal("1300", Rules.SettingsAt(0)["reactionMs"]);
        Assert.Equal("900", Rules.SettingsAt(600)["reactionMs"]);
        Assert.Equal("650", Rules.SettingsAt(1000)["reactionMs"]);
        Assert.Equal(("550", "1.7", "125"), (Rules.SettingsAt(1200)["reactionMs"], Rules.SettingsAt(1200)["aimErrorDeg"], Rules.SettingsAt(1200)["trackingDelayMs"]));
        Assert.Equal("320", Rules.SettingsAt(9999)["reactionMs"]);
        // A better player never gets an easier game. More bots at once, double peeks and side steps are harder, all other values are harder when lower.
        double At(int r, string name) => double.Parse(Rules.SettingsAt(r)[name], System.Globalization.CultureInfo.InvariantCulture);
        for (var r = 200; r < 1800; r += 10)
            foreach (var name in Rules.Levels[0].Values.Keys)
                Assert.True((At(r + 10, name) - At(r, name)) * (name is "maxActiveSwingers" or "doublePeekChance" or "dodgeChance" ? 1 : -1) >= 0, $"{name} at {r}");
    }

    [Theory]
    [InlineData(700)]
    [InlineData(1000)]
    [InlineData(1500)]
    public void A_player_ends_up_near_their_real_level_and_wins_six_of_ten(double skill)
    {
        // This pretended player wins 60% against bots of their own level, and more against weaker ones.
        var random = new SeededRandom(3);
        double Chance(double level) => 1 / (1 + Math.Pow(10, (level - skill) / 400) * 0.4 / 0.6);
        var (sum, wins) = (0.0, 0);
        const int runs = 200;
        for (var run = 0; run < runs; run++)
        {
            var rating = Rules.New;
            for (var rep = 0; rep < 400; rep++)
            {
                var won = random.Next() < Chance(rating.Value);
                rating = Rules.After(rating, won).Now;
                if (rep >= 200 && won) wins++;
            }
            sum += rating.Value;
        }
        Assert.InRange(sum / runs, skill - 40, skill + 40);
        Assert.InRange((double)wins / (runs * 200), 0.57, 0.63);
    }

    [Theory]
    [InlineData(700)]
    [InlineData(1500)]
    public void Twenty_reps_get_close_to_the_level(double skill)
    {
        var random = new SeededRandom(5);
        const int runs = 1000;
        var sum = 0.0;
        for (var run = 0; run < runs; run++)
        {
            var rating = Rules.New;
            for (var rep = 0; rep < 20; rep++)
                rating = Rules.After(rating, random.Next() < 1 / (1 + Math.Pow(10, (rating.Value - skill) / 400) * 0.4 / 0.6)).Now;
            sum += rating.Value;
        }
        Assert.InRange(sum / runs, skill - 120, skill + 120);
    }

    [Fact]
    public void Bots_follow_the_rating_of_the_mode()
    {
        var (book, player) = Rated();
        Assert.Equal((550, "rating"), (player.Resolve(Hold, null).ReactionMs, player.Difficulty));
        Assert.Equal(650, player.Resolve(new ClearMode(), null).ReactionMs);
        Assert.Equal(8, book.Record("hold", true).By, 6);
        Assert.Equal(1208, book.Of("hold").Value, 6);
        Assert.Equal(1000, book.Of("clear").Value);
        Assert.True(player.Resolve(Hold, null).ReactionMs < 550);
        // Hold still has its own number of bots.
        Assert.Equal(4, player.Resolve(Hold, null).BotCount);
    }

    [Fact]
    public void Only_fair_reps_count()
    {
        var (_, player) = Rated();
        Assert.True(player.Counts);
        player.Change("repeatCount", "0", Hold);
        Assert.True(player.Counts);
        player.Change("botCount", "1", Hold);
        Assert.False(player.Counts);
        player.Reset("botCount", Hold);
        Assert.True(player.Counts);
        player.Use(null, [], Hold);
        Assert.False(player.Counts || player.Rated);
    }

    [Fact]
    public void Choosing_the_rating_makes_reps_fair_again()
    {
        var (_, player) = Rated();
        player.Use(null, [], Hold);
        player.Change("reactionMs", "5", Hold);
        player.Change("shuffleArenas", "false", Hold);
        Assert.Null(player.Use("rating", [], Hold));
        Assert.True(player.Counts);
        Assert.Equal("shuffleArenas", Assert.Single(player.Changes).Key);
    }

    [Fact]
    public void There_is_no_rating_without_the_panel()
    {
        Assert.Contains("needs the control panel", new PlayerSettings(new RatingBook()).Use("rating", [], Hold));
        Assert.Null(Preset.Parse("p", """{ "formatVersion": 1, "id": "rating", "name": "x", "settings": {} }""").Preset);
    }
}
