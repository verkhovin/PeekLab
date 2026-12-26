using System.Buffers.Binary;
using System.Text;

namespace PeekLab.Panel.Maps;

/// <summary>Reads files out of Valve's .vpk archives. The game keeps its maps and pictures in them.</summary>
public static class Vpk
{
    private const uint Magic = 0x55aa1234;
    // The data is in the same file as the list of names, not in a numbered part next to it.
    private const ushort SameFile = 0x7fff;

    /// <summary>Returns the files that were found. The list of names is read only once, because it can be long.</summary>
    /// <param name="archive">A single archive, or the "_dir.vpk" of one in parts.</param>
    public static IReadOnlyDictionary<string, byte[]> Read(string archive, IReadOnlyCollection<string> names)
    {
        var found = new Dictionary<string, byte[]>();
        using var file = Open(archive);
        var head = new byte[28];
        file.ReadExactly(head.AsSpan(0, 12));
        var version = U32(head, 4);
        if (U32(head, 0) != Magic || version is not (1 or 2)) throw new InvalidDataException($"{Path.GetFileName(archive)} is not a known archive.");
        var headSize = version == 2 ? 28 : 12;
        var tree = new byte[U32(head, 8)];
        file.Position = headSize;
        file.ReadExactly(tree);

        var at = 0;
        while (Text() is { Length: > 0 } extension)
            while (Text() is { Length: > 0 } folder)
                while (Text() is { Length: > 0 } name)
                {
                    var (small, part, offset, length) = (BinaryPrimitives.ReadUInt16LittleEndian(tree.AsSpan(at + 4)),
                        BinaryPrimitives.ReadUInt16LittleEndian(tree.AsSpan(at + 6)), U32(tree, at + 8), U32(tree, at + 12));
                    at += 18;
                    var path = $"{folder}/{name}.{extension}";
                    if (names.Contains(path))
                    {
                        // The first bytes can be in the list itself.
                        var data = new byte[small + length];
                        tree.AsSpan(at, small).CopyTo(data);
                        if (length > 0)
                        {
                            using var other = part == SameFile ? null : Open(archive.Replace("_dir.vpk", $"_{part:D3}.vpk"));
                            var source = other ?? file;
                            source.Position = (other is null ? headSize + tree.Length : 0) + offset;
                            source.ReadExactly(data.AsSpan(small));
                        }
                        found[path] = data;
                    }
                    at += small;
                }
        return found;

        string Text()
        {
            var end = Array.IndexOf(tree, (byte)0, at);
            if (end < 0) throw new InvalidDataException("The archive ends too early.");
            var text = Encoding.UTF8.GetString(tree, at, end - at);
            at = end + 1;
            return text;
        }
    }

    // The game or its server may have the file open.
    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static uint U32(byte[] bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
}
