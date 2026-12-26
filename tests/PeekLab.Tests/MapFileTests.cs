using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using PeekLab.Panel.Maps;
using Xunit;

namespace PeekLab.Tests;

/// <summary>Small files in the formats of the game, made here. Valve's own files are not part of the project.</summary>
public class MapFileTests
{
    private const string NukeOverview = """
        // a comment "scale" "99"
        "de_nuke"
        {
            "pos_x" "-3453" // upper left
            "pos_y" "2887"
            "scale" "7"
            "verticalsections"
            {
                "default" // the main picture
                {
                    "AltitudeMax" "10000"
                    "AltitudeMin" "-495"
                }
                "lower"
                {
                    "AltitudeMax" "-495"
                    "AltitudeMin" "-10000"
                }
            }
        }
        """;

    /// <summary>One archive in the format of the game. Files with an odd index keep their first two bytes in the list.</summary>
    private static byte[] MakeVpk(params (string Folder, string Name, string Extension, byte[] Data)[] files)
    {
        using var tree = new MemoryStream();
        using var data = new MemoryStream();
        void Text(string text) { tree.Write(Encoding.UTF8.GetBytes(text)); tree.WriteByte(0); }
        foreach (var (file, i) in files.Select((f, i) => (f, i)))
        {
            var small = i % 2 == 1 ? 2 : 0;
            Text(file.Extension); Text(file.Folder); Text(file.Name);
            var entry = new byte[18];
            BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(4), (ushort)small);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(6), 0x7fff);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8), (uint)data.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(12), (uint)(file.Data.Length - small));
            tree.Write(entry);
            tree.Write(file.Data.AsSpan(0, small));
            data.Write(file.Data.AsSpan(small));
            Text(""); Text("");
        }
        Text("");
        var head = new byte[28];
        BinaryPrimitives.WriteUInt32LittleEndian(head, 0x55aa1234);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(8), (uint)tree.Length);
        return [.. head, .. tree.ToArray(), .. data.ToArray()];
    }

    private static byte[] MakeSurface(uint version, bool extra, uint? corners = null)
    {
        using var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write(0xfeedfaceu); w.Write(version); w.Write(1u); w.Write(1u);
        if (extra) { w.Write((byte)5); w.Write("3VK"u8); w.Write(new byte[30]); w.Write([0x00, 0xdd, 0xee, 0xff]); }
        w.Write(corners ?? 4u);
        foreach (var f in new float[] { 0, 0, 1, 100, 0, 2, 100, 100, 3, 0, 100, 4 }) w.Write(f);
        w.Write(1u); w.Write((byte)4);
        for (var i = 0; i < 4; i++) w.Write(i);
        w.Write(0xffffffffu);
        w.Write(new byte[64]);
        return file.ToArray();
    }

    /// <summary>A picture file with its data as one packed block.</summary>
    private static byte[] MakePicture(int width, int height, byte format, byte[] packed, byte levels = 1)
    {
        var file = new byte[140];
        void U32(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
        U32(0, file.Length); U32(8, 8); U32(12, 1);
        "DATA"u8.CopyTo(file.AsSpan(16)); U32(20, 40);
        const int start = 60;
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(start + 20), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(start + 22), (ushort)height);
        (file[start + 26], file[start + 27]) = (format, levels);
        U32(start + 32, 8); U32(start + 36, 1); U32(start + 40, 4);
        return [.. file, .. packed];
    }

    internal static void WriteMap(string csgo, string map)
    {
        Directory.CreateDirectory(Path.Combine(csgo, "maps"));
        File.WriteAllBytes(Path.Combine(csgo, "maps", $"{map}.vpk"), MakeVpk(("x", "first", "txt", [1, 2, 3]), ("maps", map, "nav", MakeSurface(36, true))));
        File.WriteAllBytes(Path.Combine(csgo, "pak01_dir.vpk"), MakeVpk(
            ("resource/overviews", map, "txt", Encoding.UTF8.GetBytes(NukeOverview)),
            ("panorama/images/overheadmaps", $"{map}_radar_psd", "vtex_c", MakePicture(2, 1, 28, [0x80, 3, 2, 1, 255, 6, 5, 4, 128]))));
    }

    /// <summary>The pixels of a PNG as made by us, without its row filters.</summary>
    private static byte[] Pixels(byte[] png)
    {
        Assert.Equal([137, 80, 78, 71], png[..4]);
        var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(33));
        using var zip = new ZLibStream(new MemoryStream(png, 41, length), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zip.CopyTo(raw);
        var (width, height) = (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        Assert.Equal((width * 4 + 1) * height, raw.Length);
        return raw.ToArray().Chunk(width * 4 + 1).SelectMany(row => row.Skip(1)).ToArray();
    }

    [Fact]
    public void Files_are_found_in_archives()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, MakeVpk(("a/b", "one", "txt", [1, 2, 3]), ("c", "two", "bin", [4, 5, 6, 7])));
            var found = Vpk.Read(path, ["a/b/one.txt", "c/two.bin", "c/three.bin"]);
            Assert.Equal(2, found.Count);
            Assert.Equal([1, 2, 3], found["a/b/one.txt"]);
            Assert.Equal([4, 5, 6, 7], found["c/two.bin"]);
            File.WriteAllBytes(path, new byte[40]);
            Assert.Throws<InvalidDataException>(() => Vpk.Read(path, ["x"]));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Pictures_become_png()
    {
        var picture = MapPicture.ToPng(MakePicture(2, 1, 28, [0x80, 3, 2, 1, 255, 6, 5, 4, 128]))!.Value;
        Assert.Equal((2, 1), (picture.Width, picture.Height));
        Assert.Equal([1, 2, 3, 255, 4, 5, 6, 128], Pixels(picture.Png));
        Assert.Null(MapPicture.ToPng(MakePicture(2, 1, 7, [0])));
        Assert.Null(MapPicture.ToPng(MakePicture(2, 1, 28, [0], levels: 3)));
    }

    [Fact]
    public void Packed_data_can_repeat_itself()
    {
        // "ab", then 8 bytes copied from 2 back, then "c".
        Assert.Equal("ababababab" + "c", Encoding.ASCII.GetString(MapPicture.Lz4([0x24, (byte)'a', (byte)'b', 2, 0, 0x10, (byte)'c'], 11)));
        Assert.Throws<InvalidDataException>(() => MapPicture.Lz4([0x14, 1, 9, 0, 0x10, 1], 10));
        Assert.Throws<InvalidDataException>(() => MapPicture.Lz4([0x10, 1], 10));
    }

    [Fact]
    public void Compressed_colours_are_mixed()
    {
        // Red and blue. The first four pixels use each of the four colours, and alpha 255, 0, and two mixes.
        var bits = 0UL | 1UL << 3 | 2UL << 6 | 7UL << 9;
        byte[] block = [255, 0, .. BitConverter.GetBytes(bits)[..6], 0x00, 0xf8, 0x1f, 0x00, 0b11_10_01_00, 0, 0, 0];
        var pixels = MapPicture.FromDxt5(block, 4, 4);
        Assert.Equal([255, 0, 0, 255, 0, 0, 255, 0, 170, 0, 85, 218, 85, 0, 170, 36], pixels[..16]);
    }

    [Theory]
    [InlineData(35, false)]
    [InlineData(36, true)]
    public void Walkable_surfaces_are_read(uint version, bool extra)
    {
        var surface = Surface.Read(MakeSurface(version, extra));
        Assert.Equal((12, 100f, 4f), (surface.Corners.Length, surface.Corners[3], surface.Corners[11]));
        Assert.Equal([0, 1, 2, 3], surface.Shapes.Single());
    }

    [Fact]
    public void Strange_surfaces_are_refused()
    {
        Assert.Throws<InvalidDataException>(() => Surface.Read(MakeSurface(40, false)));
        Assert.Throws<InvalidDataException>(() => Surface.Read(MakeSurface(35, false, corners: 4_000_000_000)));
        Assert.Throws<InvalidDataException>(() => Surface.Read(new byte[50]));
    }

    [Fact]
    public void Overviews_have_a_place_and_floors()
    {
        var (x, y, scale, floors) = MapLibrary.Overview(NukeOverview)!.Value;
        Assert.Equal((-3453, 2887, 7), (x, y, scale));
        Assert.Equal([new("default", -495, 10000, false), new("lower", -10000, -495, false)], floors);
        Assert.Equal("default", MapLibrary.Overview("\"pos_x\" \"1\" \"pos_y\" \"2\" \"scale\" \"4.5\"")!.Value.Floors.Single().Name);
        Assert.Null(MapLibrary.Overview("nothing"));
    }
}
