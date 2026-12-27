namespace PeekLab.Api;

/// <summary>A point in map units.</summary>
public readonly record struct Vec3(float X, float Y, float Z)
{
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public float FlatLength => MathF.Sqrt(X * X + Y * Y);
}

public enum Stance { Stand, Crouch }

/// <summary>From the bot's own point of view.</summary>
public enum Side { Left, Right }

/// <summary>Wide: step out and fight. Jiggle: step out and straight back. Slide: step out, start to shoot, and crouch back into cover while shooting.</summary>
public enum SwingStyle { Wide, Jiggle, Slide }

public sealed record ArenaSet(
    string Id, string Name, string Author, string Map, string Mode, IReadOnlyList<ArenaDefinition> Arenas);

public sealed record ArenaDefinition(
    string Id, string Name,
    IReadOnlyList<PlayerSpawn> PlayerSpawns,
    IReadOnlyList<BotSpot> BotSpots,
    IReadOnlyList<RouteZone> Route,
    IReadOnlyDictionary<string, string> Overrides);

/// <summary>Position is the player origin, at the feet.</summary>
public sealed record PlayerSpawn(Vec3 Position, float Yaw, float Pitch);

/// <summary>A place where a bot can stand. Without swing data the bot is static.</summary>
/// <param name="Always">Plays in every rep, while others may be left out.</param>
public sealed record BotSpot(
    string Id, Vec3 Position, float Yaw, Stance Stance, SwingData? Swing, float Weight, float JitterRadius, bool Always = false);

/// <param name="AfterDeathOf">
/// The ID of another spot. This bot is its partner: it only plays together with that one, and swings when that one dies.
/// </param>
public sealed record SwingData(
    IReadOnlyList<Side> Directions, IReadOnlyList<SwingStyle> Styles,
    int MinDelayMs, int MaxDelayMs, float MaxDistance, string? AfterDeathOf = null);

public static class Partners
{
    /// <summary>The spots that a mode chooses from. Partners come along by themselves.</summary>
    public static IReadOnlyList<BotSpot> Leaders(this ArenaDefinition arena) => arena.BotSpots.Where(s => !s.IsPartner()).ToList();

    public static bool IsPartner(this BotSpot spot) => spot.Swing?.AfterDeathOf is not null;

    // Bots closer to each other than this are a crowd.
    private const float Crowd = 200;

    /// <summary>
    /// Most of the bots of an arena. The others are left out at random, first where many stand close together, and never one
    /// that always plays. A bot takes its partners with it, because they would wait forever.
    /// </summary>
    public static IReadOnlyList<BotSpot> MostOf(this IRandom random, ArenaDefinition arena, float share)
    {
        var left = arena.BotSpots.ToList();
        var most = Math.Clamp((int)MathF.Round(left.Count * share, MidpointRounding.AwayFromZero), 1, PeekLabApi.MaxBots);
        while (left.Count > most)
        {
            var options = left.Select(s => (Spot: s, All: Followers(s, left)))
                .Where(o => o.All.Count <= left.Count - most && !o.All.Any(s => s.Always)).ToList();
            // More bots that always play than the game can hold.
            if (options.Count == 0) return left.Count <= PeekLabApi.MaxBots ? left : left.OrderByDescending(s => s.Always && !s.IsPartner()).Take(most).ToList().Playable();
            var roll = random.Next() * options.Sum(o => Odds(o.Spot));
            var i = 0;
            while (i < options.Count - 1 && (roll -= Odds(options[i].Spot)) >= 0) i++;
            left.RemoveAll(options[i].All.Contains);
        }
        return left;

        double Odds(BotSpot spot)
        {
            var close = left.Count(s => s != spot && (s.Position - spot.Position) is var d && d.FlatLength < Crowd && MathF.Abs(d.Z) < Crowd / 2);
            return (1 + close) * (1 + close) / spot.Weight;
        }
    }

    private static List<BotSpot> Followers(BotSpot spot, List<BotSpot> all)
    {
        List<BotSpot> found = [spot];
        for (var i = 0; i < found.Count; i++) found.AddRange(all.Where(s => s.Swing?.AfterDeathOf == found[i].Id && !found.Contains(s)));
        return found;
    }

    /// <summary>Without partners whose leader is missing.</summary>
    private static List<BotSpot> Playable(this List<BotSpot> spots)
    {
        while (spots.RemoveAll(s => s.Swing?.AfterDeathOf is { } leader && spots.All(l => l.Id != leader)) > 0) { }
        return spots;
    }

    /// <summary>Adds the partners of the chosen spots, and the partners of those, up to the most bots in a rep.</summary>
    public static IReadOnlyList<BotSpot> WithPartners(this IEnumerable<BotSpot> chosen, ArenaDefinition arena)
    {
        var all = chosen.ToList();
        for (var i = 0; i < all.Count; i++)
            all.AddRange(arena.BotSpots.Where(s => s.Swing?.AfterDeathOf == all[i].Id && !all.Contains(s)).ToList());
        return all.Take(PeekLabApi.MaxBots).ToList();
    }
}

public sealed record RouteZone(Vec3 Position, float Radius, IReadOnlyList<string> Activates);
