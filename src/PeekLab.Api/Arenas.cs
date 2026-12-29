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

public enum SwingStyle
{
    /// <summary>Step out, stop and fight.</summary>
    Wide,
    /// <summary>Step out, shoot a few bullets and hide again.</summary>
    Jiggle,
    /// <summary>Step out, run straight back, and crouch at speed, while shooting.</summary>
    Slide,
    /// <summary>Show up for a moment without a shot, and come out for real right after it.</summary>
    Shoulder,
    /// <summary>Step out and keep changing sides between the bursts, in and out of cover.</summary>
    Strafe,
    /// <summary>Run on into the open, then stop and fight.</summary>
    Run,
    /// <summary>Step out and crouch while stopping.</summary>
    Crouch,
}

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
/// <param name="Chance">How often the bot plays. 1 is always.</param>
public sealed record BotSpot(
    string Id, Vec3 Position, float Yaw, Stance Stance, SwingData? Swing, float JitterRadius, float Chance = 1);

/// <param name="AfterDeathOf">
/// The ID of another spot. This bot is its partner: it only plays when that one does, and swings when that one dies.
/// </param>
public sealed record SwingData(
    IReadOnlyList<Side> Directions, IReadOnlyList<SwingStyle> Styles,
    int MinDelayMs, int MaxDelayMs, float MaxDistance, string? AfterDeathOf = null)
{
    /// <summary>What a bot does when the arena names no styles: everything. The bot leaves out what does not fit its corner.</summary>
    public static readonly IReadOnlyList<SwingStyle> Mix = Enum.GetValues<SwingStyle>();
    /// <summary>The same for a bot that trades a kill. It comes to fight, and not to look.</summary>
    public static readonly IReadOnlyList<SwingStyle> TradeMix = Mix.Where(s => s is not (SwingStyle.Jiggle or SwingStyle.Shoulder)).ToList();
}

public static class Partners
{
    /// <summary>The spots that a mode chooses from. Partners come along by themselves.</summary>
    public static IReadOnlyList<BotSpot> Leaders(this ArenaDefinition arena) => arena.BotSpots.Where(s => !s.IsPartner()).ToList();

    public static bool IsPartner(this BotSpot spot) => spot.Swing?.AfterDeathOf is not null;

    /// <summary>
    /// Who plays in a rep, the same in every mode. Each bot has its own chance, which the arena decides, and nobody else is
    /// left out. Only when more are ready than <see cref="ModeSettings.BotCount"/>, some of them are picked at random, first
    /// those that did not play in the last rep. Partners come on top of that number.
    /// </summary>
    /// <param name="usable">The bots that the mode can use. Null means all.</param>
    public static IReadOnlyList<BotSpot> WhoPlays(this RepRequest request, Func<BotSpot, bool>? usable = null)
    {
        var (random, most) = (request.Random, request.Settings.BotCount);
        var all = request.Arena.Leaders().Where(s => usable is null || usable(s)).ToList();
        var ready = all.Where(s => random.Next() < s.Chance).ToList();
        if (most > 0 && all.Count > most)
        {
            var fresh = all.Where(s => !request.PreviousSpots.Contains(s.Id)).ToList();
            // Somebody new is always there, so that one bot never plays twice in a row.
            if (fresh.Count > 0 && !ready.Any(fresh.Contains)) ready.Add(random.PickByChance(fresh));
            ready = ready.Select(s => (Spot: s, Old: !fresh.Contains(s), Order: random.Next())).OrderBy(s => s.Old).ThenBy(s => s.Order)
                .Take(most).Select(s => s.Spot).ToList();
        }
        // A rep without a bot makes no sense.
        if (ready.Count == 0 && all.Count > 0) ready.Add(random.PickByChance(all));
        return ready.WithPartners(request.Arena, random);
    }

    /// <summary>The same arena, but every bot always plays.</summary>
    public static ArenaDefinition Everybody(ArenaDefinition arena) => arena with { BotSpots = arena.BotSpots.Select(s => s with { Chance = 1 }).ToList() };

    private static BotSpot PickByChance(this IRandom random, List<BotSpot> spots)
    {
        var left = random.Next() * spots.Sum(s => s.Chance);
        var i = 0;
        while (i < spots.Count - 1 && (left -= spots[i].Chance) >= 0) i++;
        return spots[i];
    }

    /// <summary>Adds the partners of the chosen spots, and the partners of those, up to the most bots in a rep.</summary>
    private static IReadOnlyList<BotSpot> WithPartners(this List<BotSpot> chosen, ArenaDefinition arena, IRandom random)
    {
        // Without an order, an arena that is too big would always lose the same ones.
        var all = chosen.Count <= PeekLabApi.MaxBots ? chosen : chosen.OrderBy(_ => random.Next()).ToList();
        for (var i = 0; i < all.Count; i++)
            all.AddRange(arena.BotSpots.Where(s => s.Swing?.AfterDeathOf == all[i].Id && !all.Contains(s) && random.Next() < s.Chance).ToList());
        return all.Take(PeekLabApi.MaxBots).ToList();
    }
}

public sealed record RouteZone(Vec3 Position, float Radius, IReadOnlyList<string> Activates);
