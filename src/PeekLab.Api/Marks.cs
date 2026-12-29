namespace PeekLab.Api;

/// <summary>Something that a mode shows in the world, mostly on the ground. The core draws all of them in the same style.</summary>
public abstract record Mark;

/// <summary>A route: a line from place to place, with a tip at its end.</summary>
public sealed record PathMark(IReadOnlyList<Vec3> Places) : Mark;

/// <summary>The edge of an area to stay in. It follows the floor, also down a low ledge, and stops at walls and deep drops.</summary>
public sealed record AreaMark(Vec3 Centre, float Radius) : Mark;
