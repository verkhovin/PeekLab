using PeekLab.Api;

namespace PeekLab.Domain;

/// <summary>.NET keeps the sequence of a seeded Random stable, so a seed gives the same rep later.</summary>
public sealed class SeededRandom(int seed) : IRandom
{
    private readonly Random _random = new(seed);
    public double Next() => _random.NextDouble();
    public int NextSeed() => 1 + (int)(Next() * (int.MaxValue - 1));
}
