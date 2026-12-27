namespace PeekLab.Api;

/// <summary>The only source of randomness, so that a logged seed can reproduce a rep.</summary>
public interface IRandom
{
    /// <summary>At least 0 and below 1.</summary>
    double Next();
}

public static class RandomExtensions
{
    /// <summary>A value between min and max. Returns min when max is lower.</summary>
    public static double Range(this IRandom random, double min, double max) =>
        min + random.Next() * Math.Max(0, max - min);

    public static T Pick<T>(this IRandom random, IReadOnlyList<T> items) =>
        items[Math.Min((int)(random.Next() * items.Count), items.Count - 1)];

    /// <summary>
    /// Picks different spots by weight, after those that always play. Spots in <paramref name="avoid"/> are only used when there are too few others.
    /// </summary>
    public static IReadOnlyList<BotSpot> PickSpots(
        this IRandom random, IReadOnlyList<BotSpot> spots, int count, IReadOnlyCollection<string> avoid)
    {
        var fresh = spots.Where(s => !avoid.Contains(s.Id)).ToList();
        var used = spots.Where(s => avoid.Contains(s.Id)).ToList();
        var picked = spots.Where(s => s.Always).Take(count).ToList();
        fresh.RemoveAll(picked.Contains);
        used.RemoveAll(picked.Contains);
        while (picked.Count < count && fresh.Count + used.Count > 0)
        {
            var pool = fresh.Count > 0 ? fresh : used;
            var left = random.Next() * pool.Sum(s => s.Weight);
            var index = 0;
            while (index < pool.Count - 1 && (left -= pool[index].Weight) >= 0) index++;
            picked.Add(pool[index]);
            pool.RemoveAt(index);
        }
        return picked;
    }
}
