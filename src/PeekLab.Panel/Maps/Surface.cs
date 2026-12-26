namespace PeekLab.Panel.Maps;

/// <summary>Where bots can walk, from the game's .nav file.</summary>
/// <param name="Corners">x, y, z, x, y, z, and so on.</param>
/// <param name="Shapes">Flat shapes with 3 or more corners, as positions in the list of corners.</param>
public sealed record Surface(float[] Corners, int[][] Shapes)
{
    private const uint Magic = 0xfeedface;
    private static readonly byte[] ExtraStart = "3VK"u8.ToArray(), ExtraEnd = [0x00, 0xdd, 0xee, 0xff];

    /// <summary>Checked with versions 35 and 36, which all maps had in December 2026.</summary>
    public static Surface Read(byte[] file)
    {
        using var reader = new BinaryReader(new MemoryStream(file));
        if (reader.ReadUInt32() != Magic) throw new InvalidDataException("This is not a walkable surface.");
        var version = reader.ReadUInt32();
        if (version is < 35 or > 36) throw new InvalidDataException($"The walkable surface has the unknown version {version}.");
        reader.BaseStream.Position = 16;
        // Newer files have a block with details here that we do not need.
        if (file.AsSpan(17, 3).SequenceEqual(ExtraStart))
            reader.BaseStream.Position = 16 + file.AsSpan(16).IndexOf(ExtraEnd) + ExtraEnd.Length;

        var corners = new float[Count(3 * sizeof(float)) * 3];
        for (var i = 0; i < corners.Length; i++) corners[i] = reader.ReadSingle();
        var shapes = new int[Count(1)][];
        for (var i = 0; i < shapes.Length; i++)
        {
            shapes[i] = new int[reader.ReadByte()];
            for (var j = 0; j < shapes[i].Length; j++)
            {
                shapes[i][j] = reader.ReadInt32();
                if (shapes[i][j] < 0 || shapes[i][j] >= corners.Length / 3) throw new InvalidDataException("The walkable surface is damaged.");
            }
            reader.ReadUInt32();
        }
        return new(corners, shapes);

        // A wrong number must not make us ask for all the memory.
        int Count(int size)
        {
            var count = reader.ReadUInt32();
            return count <= (file.Length - reader.BaseStream.Position) / size ? (int)count : throw new InvalidDataException("The walkable surface is damaged.");
        }
    }
}
