using System.Buffers.Binary;
using System.IO.Compression;

namespace PeekLab.Panel.Maps;

/// <summary>Turns a picture of the game (.vtex_c) into a PNG. Only the two kinds that map pictures use.</summary>
public static class MapPicture
{
    private const byte Dxt5 = 2, Bgra = 28;
    private const uint PackedSizes = 4;

    /// <summary>Returns null when the picture has a kind that we do not know.</summary>
    public static (byte[] Png, int Width, int Height)? ToPng(byte[] file)
    {
        var start = Block(file, "DATA");
        var (width, height, format, levels) = (U16(file, start + 20), U16(file, start + 22), file[start + 26], file[start + 27]);
        // Smaller versions of the picture would come first.
        if (format is not (Dxt5 or Bgra) || levels != 1 || width is 0 or > 8192 || height is 0 or > 8192) return null;

        var data = file.AsSpan((int)U32(file, 0));
        var size = format == Bgra ? width * height * 4 : (width + 3) / 4 * ((height + 3) / 4) * 16;
        var pixels = data.Length == size ? data.ToArray() : IsPacked(file, start) ? Lz4(data, size) : throw new InvalidDataException("The picture has a wrong size.");
        var rgba = format == Bgra ? SwapRedAndBlue(pixels) : FromDxt5(pixels, width, height);
        return (Png(rgba, width, height), width, height);
    }

    private static int Block(byte[] file, string name)
    {
        var at = 8 + (int)U32(file, 8);
        for (var left = U32(file, 12); left > 0; left--, at += 12)
            if (file.AsSpan(at, 4).SequenceEqual(System.Text.Encoding.ASCII.GetBytes(name))) return at + 4 + (int)U32(file, at + 4);
        throw new InvalidDataException($"The picture has no {name}.");
    }

    private static bool IsPacked(byte[] file, int start)
    {
        var at = start + 32 + (int)U32(file, start + 32);
        for (var left = U32(file, start + 36); left > 0; left--, at += 12)
            if (U32(file, at) == PackedSizes) return true;
        return false;
    }

    /// <summary>Unpacks one LZ4 block.</summary>
    public static byte[] Lz4(ReadOnlySpan<byte> from, int size)
    {
        var to = new byte[size];
        var (at, done) = (0, 0);
        while (true)
        {
            var token = from[at++];
            var plain = Length(token >> 4, from, ref at);
            from.Slice(at, plain).CopyTo(to.AsSpan(done));
            (at, done) = (at + plain, done + plain);
            // The last part has no copy.
            if (at >= from.Length) break;
            var back = U16(from, at);
            at += 2;
            var copy = Length(token & 15, from, ref at) + 4;
            if (back == 0 || back > done || done + copy > size) throw new InvalidDataException("The picture is damaged.");
            // It may copy what it has just written, so this goes byte by byte.
            for (var i = 0; i < copy; i++, done++) to[done] = to[done - back];
        }
        return done == size ? to : throw new InvalidDataException("The picture is damaged.");

        static int Length(int start, ReadOnlySpan<byte> from, ref int at)
        {
            if (start < 15) return start;
            byte more;
            do { more = from[at++]; start += more; } while (more == 255);
            return start;
        }
    }

    private static byte[] SwapRedAndBlue(byte[] pixels)
    {
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        return pixels;
    }

    /// <summary>Each block of 4x4 pixels has two alpha values and two colours, and every pixel is a mix of them.</summary>
    public static byte[] FromDxt5(byte[] blocks, int width, int height)
    {
        var to = new byte[width * height * 4];
        Span<byte> alpha = stackalloc byte[8], colour = stackalloc byte[12];
        var at = 0;
        for (var top = 0; top < height; top += 4)
            for (var left = 0; left < width; left += 4, at += 16)
            {
                var block = blocks.AsSpan(at, 16);
                (alpha[0], alpha[1]) = (block[0], block[1]);
                var many = alpha[0] > alpha[1];
                for (var i = 1; i < 7; i++)
                    alpha[i + 1] = many ? (byte)(((7 - i) * alpha[0] + i * alpha[1]) / 7)
                        : i < 5 ? (byte)(((5 - i) * alpha[0] + i * alpha[1]) / 5) : i == 5 ? (byte)0 : (byte)255;
                var alphaBits = BinaryPrimitives.ReadUInt64LittleEndian(block) >> 16;

                for (var c = 0; c < 2; c++)
                {
                    var packed = U16(block, 8 + c * 2);
                    (colour[c * 3], colour[c * 3 + 1], colour[c * 3 + 2]) =
                        ((byte)((packed >> 11) * 255 / 31), (byte)((packed >> 5 & 63) * 255 / 63), (byte)((packed & 31) * 255 / 31));
                }
                for (var i = 0; i < 3; i++)
                    (colour[6 + i], colour[9 + i]) = ((byte)((2 * colour[i] + colour[3 + i]) / 3), (byte)((colour[i] + 2 * colour[3 + i]) / 3));
                var colourBits = BinaryPrimitives.ReadUInt32LittleEndian(block[12..]);

                for (var i = 0; i < 16; i++)
                {
                    var (x, y) = (left + i % 4, top + i / 4);
                    if (x >= width || y >= height) continue;
                    var pixel = to.AsSpan((y * width + x) * 4, 4);
                    colour.Slice((int)(colourBits >> i * 2 & 3) * 3, 3).CopyTo(pixel);
                    pixel[3] = alpha[(int)(alphaBits >> i * 3 & 7)];
                }
            }
        return to;
    }

    private static byte[] Png(byte[] rgba, int width, int height)
    {
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            for (var y = 0; y < height; y++)
            {
                // No filter for this row.
                zip.WriteByte(0);
                zip.Write(rgba, y * width * 4, width * 4);
            }
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9]) = (8, 6);

        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk("IHDR", head);
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", []);
        return png.ToArray();

        void Chunk(string name, byte[] data)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            png.Write(number);
            byte[] body = [.. System.Text.Encoding.ASCII.GetBytes(name), .. data];
            png.Write(body);
            BinaryPrimitives.WriteUInt32BigEndian(number, Crc(body));
            png.Write(number);
        }
    }

    private static uint Crc(byte[] data)
    {
        var crc = ~0u;
        foreach (var b in data)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? 0xedb88320 ^ crc >> 1 : crc >> 1;
        }
        return ~crc;
    }

    private static ushort U16(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..]);
    private static uint U32(byte[] bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
}
