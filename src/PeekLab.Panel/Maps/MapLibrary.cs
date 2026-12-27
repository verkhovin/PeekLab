using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PeekLab.Panel.Maps;

/// <param name="Min">The floor has all places from this height up to <paramref name="Max"/>.</param>
public sealed record MapFloor(string Name, double Min, double Max, bool HasPicture);

/// <param name="X">The place in the game of the top left corner of the pictures.</param>
/// <param name="Size">The width and height of the pictures in map units. Zero without pictures.</param>
public sealed record MapInfo(string Id, double X, double Y, double Size, IReadOnlyList<MapFloor> Floors, float[] Corners, int[][] Shapes);

/// <summary>
/// The maps for the arena editor, read from the CS2 server's own files. Valve's pictures only go to the page on this PC,
/// and are never saved or shared.
/// </summary>
public sealed partial class MapLibrary(PanelOptions options, IGameLauncher launcher, ILogger<MapLibrary> log)
{
    private sealed record Map(MapInfo Info, IReadOnlyList<byte[]?> Pictures);

    private readonly ConcurrentDictionary<string, Lazy<Map>> _maps = new();

    /// <summary>An update of CS2 can change the maps.</summary>
    public void Forget() => _maps.Clear();

    /// <summary>Returns no map and a sentence for the user when it cannot be read.</summary>
    public (MapInfo? Map, string? Problem) Find(string id)
    {
        var (map, problem) = Load(id);
        return (map?.Info, problem);
    }

    public byte[]? Picture(string id, int floor) =>
        Load(id).Map is { } map && floor >= 0 && floor < map.Pictures.Count ? map.Pictures[floor] : null;

    private (Map? Map, string? Problem) Load(string id)
    {
        // Only names of maps that are really there, so a request can never point to another file.
        if (!launcher.Maps.Contains(id)) return (null, $"The map {id} is not on this server.");
        try { return (_maps.GetOrAdd(id, _ => new(() => Read(id))).Value, null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            // The next request tries again.
            _maps.TryRemove(id, out _);
            log.LogError(e, "The map {Map} could not be read", id);
            return (null, $"The files of {id} could not be read. A CS2 update may have changed them.");
        }
    }

    private Map Read(string id)
    {
        var csgo = Path.Combine(options.ServerDir, "game", "csgo");
        var nav = $"maps/{id}.nav";
        if (!Vpk.Read(Path.Combine(csgo, "maps", $"{id}.vpk"), [nav]).TryGetValue(nav, out var walkable))
            throw new InvalidDataException($"{id} has no walkable surface.");
        var surface = Surface.Read(walkable);

        var main = Path.Combine(csgo, "pak01_dir.vpk");
        var about = $"resource/overviews/{id}.txt";
        var overview = Vpk.Read(main, [about]).TryGetValue(about, out var text) ? Overview(Encoding.UTF8.GetString(text)) : null;
        if (overview is not { } o) return new(new(id, 0, 0, 0, [new("", -100_000, 100_000, false)], surface.Corners, surface.Shapes), [null]);

        string File(string floor) => $"panorama/images/overheadmaps/{id}{(floor == "default" ? "" : $"_{floor}")}_radar_psd.vtex_c";
        var files = Vpk.Read(main, o.Floors.Select(f => File(f.Name)).ToList());
        var pictures = o.Floors.Select(f => files.TryGetValue(File(f.Name), out var file) ? Picture(id, file) : null).ToList();
        // The scale is for a picture of 1024 pixels, also when the file is larger.
        return new(new(id, o.X, o.Y, o.Scale * 1024, o.Floors.Select((f, i) => f with { Name = f.Name == "default" ? "" : f.Name, HasPicture = pictures[i] is not null }).ToList(),
            surface.Corners, surface.Shapes), pictures);
    }

    private byte[]? Picture(string id, byte[] file)
    {
        // Without a picture, the page draws the walkable surface.
        try
        {
            if (MapPicture.ToPng(file) is { } picture) return picture.Png;
            log.LogWarning("The picture of {Map} has an unknown format", id);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            log.LogWarning("The picture of {Map} could not be read: {Reason}", id, e.Message);
        }
        return null;
    }

    /// <summary>Reads the position and the floors out of Valve's text file. Returns null when something is missing.</summary>
    public static (double X, double Y, double Scale, IReadOnlyList<MapFloor> Floors)? Overview(string text)
    {
        text = Comment().Replace(text, "");
        if (Number("pos_x") is not { } x || Number("pos_y") is not { } y || Number("scale") is not ({ } scale and > 0)) return null;
        var floors = Floor().Matches(text).Select(m => new MapFloor(m.Groups[1].Value, Parse(m.Groups[3].Value), Parse(m.Groups[2].Value), false)).ToList();
        return (x, y, scale, floors.Count > 0 ? floors : [new("default", -100_000, 100_000, false)]);

        double? Number(string name) =>
            Regex.Match(text, $"\"{name}\"\\s+\"([-0-9.]+)\"") is { Success: true } m ? Parse(m.Groups[1].Value) : null;
        static double Parse(string number) => double.TryParse(number, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    [GeneratedRegex("//.*")]
    private static partial Regex Comment();
    [GeneratedRegex("""
        "([a-z0-9_]+)"\s*\{\s*"AltitudeMax"\s+"([-0-9.]+)"\s*"AltitudeMin"\s+"([-0-9.]+)"\s*\}
        """)]
    private static partial Regex Floor();
}
