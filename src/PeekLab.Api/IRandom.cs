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
}
