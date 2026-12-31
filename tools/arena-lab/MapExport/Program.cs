// Writes a map's collision triangles, walkable surface and radar picture. Only reads the server folder.
// Arguments: <map> <output folder> [server folder]
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PeekLab.Panel;
using PeekLab.Panel.Maps;
using ValveResourceFormat;
using ValveResourceFormat.ResourceTypes;

if (args.Length < 2) { Console.Error.WriteLine("Usage: MapExport <map> <out folder> [server folder]"); return 1; }
var (map, output) = (args[0], args[1]);
var folders = new HomeFolders(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
var server = args.Length > 2 ? args[2] : folders.FindServer(Path.Combine(folders.Data, "server-folder.txt"));
var csgo = Path.Combine(server, "game", "csgo");
Directory.CreateDirectory(output);

var physicsName = $"maps/{map}/world_physics.vmdl_c";
var navName = $"maps/{map}.nav";
var files = Vpk.Read(Path.Combine(csgo, "maps", $"{map}.vpk"), [physicsName, navName]);
using var resource = new Resource();
resource.Read(new MemoryStream(files[physicsName]));
var physics = ((Model)resource.DataBlock!).GetEmbeddedPhys()!;

var triangles = new List<Vector3>();
var attributes = new List<ushort>();
// Which hull a triangle belongs to, or -1 for a mesh. Hulls are solid, so a point can be inside one.
var hulls = new List<int>();
var hullCount = 0;
void Add(Vector3 a, Vector3 b, Vector3 c, int attribute, int hull = -1)
{
    triangles.AddRange([a, b, c]);
    attributes.Add((ushort)attribute);
    hulls.Add(hull);
}
foreach (var part in physics.Parts)
{
    // Mirage has neither. Say so if another map does, because they are left out.
    if (part.Shape.Spheres.Length + part.Shape.Capsules.Length > 0)
        Console.WriteLine($"Skipped {part.Shape.Spheres.Length} spheres and {part.Shape.Capsules.Length} capsules");
    foreach (var mesh in part.Shape.Meshes)
    {
        var corners = mesh.Shape.GetVertices();
        foreach (var t in mesh.Shape.GetTriangles()) Add(corners[t.X], corners[t.Y], corners[t.Z], mesh.CollisionAttributeIndex);
    }
    foreach (var hull in part.Shape.Hulls)
    {
        var corners = hull.Shape.GetVertexPositions();
        var edges = hull.Shape.GetEdges();
        foreach (var face in hull.Shape.GetFaces())
        {
            // Walk around the face and cut it into a fan of triangles.
            var first = edges[face.Edge].Origin;
            for (int e = edges[face.Edge].Next; edges[e].Next != face.Edge; e = edges[e].Next)
                Add(corners[first], corners[edges[e].Origin], corners[edges[edges[e].Next].Origin], hull.CollisionAttributeIndex, hullCount);
        }
        hullCount++;
    }
}
File.WriteAllBytes(Path.Combine(output, $"{map}.tri"), MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(triangles)).ToArray());
File.WriteAllBytes(Path.Combine(output, $"{map}.attr"), MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(attributes)).ToArray());

File.WriteAllBytes(Path.Combine(output, $"{map}.hull"), MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(hulls)).ToArray());

var surface = Surface.Read(files[navName]);

// The radar picture. The scale in Valve's text file is for 1024 pixels.
object? radar = null;
var main = Path.Combine(csgo, "pak01_dir.vpk");
var about = $"resource/overviews/{map}.txt";
if (Vpk.Read(main, [about]).TryGetValue(about, out var text))
{
    var overview = Regex.Replace(Encoding.UTF8.GetString(text), "//.*", "");
    double Number(string name) => double.Parse(Regex.Match(overview, $"\"{name}\"\\s+\"([-0-9.]+)\"").Groups[1].Value, CultureInfo.InvariantCulture);
    var floors = Regex.Matches(overview, "\"([a-z0-9_]+)\"\\s*\\{\\s*\"AltitudeMax\"\\s+\"([-0-9.]+)\"\\s*\"AltitudeMin\"\\s+\"([-0-9.]+)\"\\s*\\}")
        .Select(m => (Name: m.Groups[1].Value, Max: double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), Min: double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture))).ToList();
    if (floors.Count == 0) floors.Add(("default", 100_000, -100_000));
    var pictures = new List<object>();
    foreach (var floor in floors)
    {
        var suffix = floor.Name == "default" ? "" : $"_{floor.Name}";
        var name = $"panorama/images/overheadmaps/{map}{suffix}_radar_psd.vtex_c";
        if (!Vpk.Read(main, [name]).TryGetValue(name, out var file) || MapPicture.ToPng(file) is not { } png) continue;
        File.WriteAllBytes(Path.Combine(output, $"{map}{suffix}.png"), png.Png);
        pictures.Add(new { file = $"{map}{suffix}.png", pixels = png.Width, minZ = floor.Min, maxZ = floor.Max });
    }
    radar = new { x = Number("pos_x"), y = Number("pos_y"), size = Number("scale") * 1024, floors = pictures };
}

var described = physics.CollisionAttributes.Select(a =>
{
    string[] Strings(string key) => a.ContainsKey(key) ? a[key].AsArraySpan().ToArray().Select(v => (string)v).ToArray() : [];
    return new
    {
        group = (string)a["m_CollisionGroupString"],
        interactAs = Strings("m_InteractAsStrings"),
        interactWith = Strings("m_InteractWithStrings"),
        interactExclude = Strings("m_InteractExcludeStrings"),
    };
});
File.WriteAllText(Path.Combine(output, $"{map}.json"), JsonSerializer.Serialize(new
{
    map,
    triangles = attributes.Count,
    attributes = described,
    radar,
    nav = new { corners = surface.Corners, shapes = surface.Shapes },
}));
Console.WriteLine($"{map}: {attributes.Count} triangles, {surface.Shapes.Length} walkable shapes, radar {(radar is null ? "missing" : "written")}");
return 0;
