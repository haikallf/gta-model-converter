using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace VehicleForge.Preview;

/// <summary>
/// Minimal PNG encoder for RGBA8 pixels: no filtering, no interlace.
/// Just enough to attach decoded textures to glTF materials without an image dependency.
/// </summary>
public static class PngEncoder
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] EncodeRgba(int width, int height, byte[] rgba)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        if (rgba.Length != width * height * 4)
        {
            throw new ArgumentException($"Pixel buffer must be {width * height * 4} bytes for {width}x{height} RGBA8.", nameof(rgba));
        }

        using var ms = new MemoryStream();
        WriteChunk(ms, "IHDR", MakeIhdr(width, height));
        WriteChunk(ms, "IDAT", Deflate(MakeRawRows(width, height, rgba)));
        WriteChunk(ms, "IEND", []);

        var png = new byte[8 + ms.Length];
        png[0] = 0x89; png[1] = 0x50; png[2] = 0x4E; png[3] = 0x47;
        png[4] = 0x0D; png[5] = 0x0A; png[6] = 0x1A; png[7] = 0x0A;
        ms.ToArray().CopyTo(png, 8);
        return png;
    }

    private static byte[] MakeIhdr(int width, int height)
    {
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 8), height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // colour type: RGBA
        ihdr[10] = 0; // compression: deflate
        ihdr[11] = 0; // filter: adaptive
        ihdr[12] = 0; // interlace: none
        return ihdr;
    }

    private static byte[] MakeRawRows(int width, int height, byte[] rgba)
    {
        // Each row prefixed with filter byte 0 (none).
        var raw = new byte[height * (1 + width * 4)];
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * (1 + width * 4);
            raw[rowStart] = 0;
            Array.Copy(rgba, y * width * 4, raw, rowStart + 1, width * 4);
        }

        return raw;
    }

    private static byte[] Deflate(byte[] raw)
    {
        using var compressed = new MemoryStream();
        using (var deflate = new DeflateStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(raw);
        }

        return compressed.ToArray();
    }

    private static void WriteChunk(MemoryStream ms, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        ms.Write(length);

        var typeBytes = Encoding.ASCII.GetBytes(type);
        ms.Write(typeBytes);
        ms.Write(data);

        var crcBytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, Crc32(typeBytes, data));
        ms.Write(crcBytes);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (var n = 0; n < 256; n++)
        {
            var c = (uint)n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    private static uint Crc32(byte[] type, byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var b in type.Concat(data))
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFFFFFF;
    }
}
