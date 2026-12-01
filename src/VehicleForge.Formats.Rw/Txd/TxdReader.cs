using System.Buffers.Binary;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rw.Chunks;
using VehicleForge.Formats.Rw.Dff;

namespace VehicleForge.Formats.Rw.Txd;

/// <summary>
/// Reads a RenderWare .txd (texture dictionary) into IR textures, decoded to RGBA8.
/// Supports: palettised (P8/P4), DXT1/2/3/5, 1555, 565, 4444, 8888.
/// </summary>
public sealed class TxdReader
{
    public List<Texture> Read(string path, Report report)
    {
        var data = File.ReadAllBytes(path);
        var root = ChunkParser.Parse(data);
        if (root.Id != ChunkIds.TextureDictionary)
        {
            throw new InvalidDataException($"'{path}' is not a texture dictionary (root {root.TypeName}).");
        }

        var textures = new List<Texture>();
        foreach (var native in root.Children.Where(c => c.Id == ChunkIds.TextureNative))
        {
            var texture = ReadTextureNative(native, path, report);
            if (texture is not null)
            {
                textures.Add(texture);
            }
        }

        // Alpha-name pairing: a texture "foo" with a sibling "foo_a" merges alpha into "foo".
        PairAlphaTextures(textures, report);
        return textures;
    }

    private static Texture? ReadTextureNative(ChunkParser.ParsedChunk native, string path, Report report)
    {
        var structChunk = native.Children.FirstOrDefault(c => c.Id == ChunkIds.Struct);
        if (structChunk is null || structChunk.Content.Length < 0x58)
        {
            report.Error("VF-TXD-101", "TextureNative has no valid struct.", path);
            return null;
        }

        // SA PC TextureNative struct (verified against a real SA TXD):
        // 0x00 filter u32, 0x04 addressing u32, 0x08 name[32], 0x28 maskName[32],
        // 0x48 rasterFormat u32 (e.g. 0x8200), 0x4C fourCC[4] ("DXT1"/"DXT3"/"DXT5" or 0),
        // 0x50 width u16, 0x52 height u16, 0x54 depth u8, 0x55 mips u8,
        // 0x56 rasterType u8, 0x57 compression u8, then palette (if palettised), then pixels.
        var raster = structChunk.Content;

        var name = ReadFixedString(raster, 0x08, 32);
        var maskName = ReadFixedString(raster, 0x28, 32);
        var rasterFormat = BinaryPrimitives.ReadUInt32LittleEndian(raster.AsSpan(0x48, 4));
        var fourCC = System.Text.Encoding.ASCII.GetString(raster, 0x4C, 4);
        // Only printable ASCII counts as a fourCC; stock SA rasters use these bytes
        // for other flags.
        if (!fourCC.All(c => c is >= ' ' and <= '~'))
        {
            fourCC = string.Empty;
        }
        var width = BinaryPrimitives.ReadUInt16LittleEndian(raster.AsSpan(0x50, 2));
        var height = BinaryPrimitives.ReadUInt16LittleEndian(raster.AsSpan(0x52, 2));
        var depth = raster[0x54];
        var mips = raster[0x55];
        var compression = raster[0x57];
        var pixelOffset = 0x58;

        var format = DecodeTexture.RasterFormatOf(rasterFormat, fourCC, depth, compression);
        if (format is null)
        {
            report.Error("VF-TXD-103", $"Could not decode raster for texture '{name}' (rasterFormat 0x{rasterFormat:X}, fourCC '{fourCC}', depth {depth}).", path);
            return null;
        }

        // Palettised rasters carry the palette (1024 or 128 bytes) at 0x58, then a u32 data
        // size, then the indices; the decoder receives the palette offset. Other formats
        // have the u32 data size at 0x58 and the top-level mip data at 0x5C.
        if (format is not (RwRasterFormat.Palette8 or RwRasterFormat.Palette4))
        {
            pixelOffset += 4;
        }
        var pixels = DecodeTexture.Decode(format.Value, raster, pixelOffset, width, height, report, name);
        if (pixels is null)
        {
            return null;
        }

        var texture = new Texture
        {
            Name = name,
            Width = width,
            Height = height,
            Format = TextureFormat.Rgba8,
            Pixels = pixels,
            Source = new SourceInfo(path, name),
        };

        if (maskName.Length > 0 && !string.Equals(maskName, name, StringComparison.OrdinalIgnoreCase))
        {
            report.Info("VF-TXD-110", $"Texture '{name}' has separate alpha mask '{maskName}'.", path);
        }

        if (mips > 1)
        {
            // Only the top-level mip is decoded; the rest are skipped (mip chain tail).
            report.Info("VF-TXD-111", $"Texture '{name}' has {mips} mip levels; decoded the top level only.", name);
        }

        return texture;
    }

    private static string ReadFixedString(byte[] data, int offset, int length) =>
        DffReader.ReadNullTerminatedString(data[offset..(offset + length)]);

    /// <summary>Merges "name" + "name_a" alpha pairs into single RGBA textures.</summary>
    private static void PairAlphaTextures(List<Texture> textures, Report report)
    {
        // Duplicate names exist in some SA TXDs (e.g. the same texture listed twice).
        var byName = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);
        foreach (var texture in textures)
        {
            if (!byName.TryAdd(texture.Name, texture))
            {
                report.Warn("VF-TXD-121", $"Duplicate texture name '{texture.Name}' in the dictionary; keeping the first.", texture.Name);
            }
        }

        var alphaTextures = textures.Where(t => t.Name.EndsWith("_a", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var alpha in alphaTextures)
        {
            var baseName = alpha.Name[..^2];
            if (byName.TryGetValue(baseName, out var target) &&
                target.Width == alpha.Width && target.Height == alpha.Height)
            {
                for (var i = 0; i < target.Pixels.Length; i += 4)
                {
                    // Alpha mask stores grayscale; take red channel as alpha.
                    target.Pixels[i + 3] = alpha.Pixels[i];
                }

                textures.Remove(alpha);
                report.Info("VF-TXD-120", $"Merged alpha texture '{alpha.Name}' into '{baseName}'.");
            }
        }
    }
}

/// <summary>Raster format flags in the TextureNative header.</summary>
public enum RwRasterFormat
{
    Rgba1555,
    Rgba565,
    Rgba4444,
    Rgba8888,
    Palette8,
    Palette4,
    Dxt1,
    Dxt2,
    Dxt3,
    Dxt4,
    Dxt5,
}

public static class DecodeTexture
{
    /// <summary>
    /// Maps the SA raster header to a decode format (verified against stock and modded
    /// TXDs):
    /// - fourCC "DXT1"/"DXT3"/"DXT5" → compressed (some SA tools export DXT)
    /// - depth 32 → uncompressed RGBA8888 (stock SA vehicle TXDs)
    /// - depth 16 → RGB565
    /// - rasterFormat 0x8100 → palettised (8 or 4 bit)
    /// </summary>
    public static RwRasterFormat? RasterFormatOf(uint rasterFormat, string fourCC, int depth, int compression = 0)
    {
        if (fourCC is "DXT1" or "DXT2" or "DXT3" or "DXT4" or "DXT5")
        {
            return fourCC switch
            {
                "DXT1" => RwRasterFormat.Dxt1,
                "DXT2" => RwRasterFormat.Dxt2,
                "DXT3" => RwRasterFormat.Dxt3,
                "DXT4" => RwRasterFormat.Dxt4,
                _ => RwRasterFormat.Dxt5,
            };
        }

        // Palettised rasters are flagged in the rasterFormat (0x8100 = palette +
        // the format bits) and carry depth 8 or 4. The mask must keep the whole
        // 0x8100 pattern: masking with 0x0F00 would drop the 0x8000 bit.
        if ((rasterFormat & 0xFF00) == 0x8100)
        {
            return depth switch
            {
                8 => RwRasterFormat.Palette8,
                4 => RwRasterFormat.Palette4,
                _ => null,
            };
        }

        // Some SA TXDs signal DXT with compression=1 and an EMPTY fourCC (wheels.txd
        // does): the compressed data is 64x64 -> 2048 bytes = DXT1.
        if (compression == 1 && (depth == 16 || depth == 0))
        {
            return RwRasterFormat.Dxt1;
        }

        if (depth == 32)
        {
            return RwRasterFormat.Rgba8888;
        }

        if (depth == 16)
        {
            // The rasterFormat flag bits name the packing (RW raster flags):
            // 0x1/0x100 = 1555, 0x2/0x200 = 565, 0x4/0x400 = 4444, 0x8 = 8888.
            return (rasterFormat & 0xF00) switch
            {
                0x100 => RwRasterFormat.Rgba1555,
                0x200 => RwRasterFormat.Rgba565,
                0x400 => RwRasterFormat.Rgba4444,
                _ => RwRasterFormat.Rgba565, // depth 16 with no packing flag: the common default
            };
        }

        return null;
    }

    public static byte[]? Decode(RwRasterFormat format, byte[] data, int offset, int width, int height, Report report, string name)
    {
        try
        {
            return format switch
            {
                RwRasterFormat.Rgba8888 => Decode8888(data, offset, width, height),
                RwRasterFormat.Rgba565 => Decode565(data, offset, width, height),
                RwRasterFormat.Rgba1555 => Decode1555(data, offset, width, height),
                RwRasterFormat.Rgba4444 => Decode4444(data, offset, width, height),
                RwRasterFormat.Dxt1 => BcDecoder.DecodeBc1(data, offset, width, height),
                RwRasterFormat.Dxt3 => BcDecoder.DecodeBc2(data, offset, width, height),
                RwRasterFormat.Dxt5 => BcDecoder.DecodeBc3(data, offset, width, height),
                RwRasterFormat.Dxt2 => BcDecoder.DecodeBc2(data, offset, width, height),
                RwRasterFormat.Dxt4 => BcDecoder.DecodeBc3(data, offset, width, height),
                RwRasterFormat.Palette8 => DecodePalette(data, offset, width, height, 8),
                RwRasterFormat.Palette4 => DecodePalette(data, offset, width, height, 4),
                _ => null,
            };
        }
        catch (Exception ex)
        {
            report.Error("VF-TXD-200", $"Failed to decode texture '{name}' ({format}): {ex.Message}", name);
            return null;
        }
    }

    // ---- uncompressed decoders ----

    private static byte[] Decode8888(byte[] data, int offset, int width, int height)
    {
        var result = new byte[width * height * 4];
        var src = data.AsSpan(offset, width * height * 4);
        for (var i = 0; i < width * height; i++)
        {
            // RW stores RGBA in BGRA order on little-endian.
            result[i * 4 + 0] = src[i * 4 + 2];
            result[i * 4 + 1] = src[i * 4 + 1];
            result[i * 4 + 2] = src[i * 4 + 0];
            result[i * 4 + 3] = src[i * 4 + 3];
        }

        return result;
    }

    private static byte[] Decode565(byte[] data, int offset, int width, int height)
    {
        var result = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var value = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + i * 2, 2));
            var r = (byte)((value >> 11) & 0x1F);
            var g = (byte)((value >> 5) & 0x3F);
            var b = (byte)(value & 0x1F);
            result[i * 4 + 0] = (byte)(r * 255 / 31);
            result[i * 4 + 1] = (byte)(g * 255 / 63);
            result[i * 4 + 2] = (byte)(b * 255 / 31);
            result[i * 4 + 3] = 255;
        }

        return result;
    }

    private static byte[] Decode1555(byte[] data, int offset, int width, int height)
    {
        var result = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var value = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + i * 2, 2));
            var a = (byte)((value >> 15) & 1);
            var r = (byte)((value >> 10) & 0x1F);
            var g = (byte)((value >> 5) & 0x3F);
            var b = (byte)(value & 0x1F);
            result[i * 4 + 0] = (byte)(r * 255 / 31);
            result[i * 4 + 1] = (byte)(g * 255 / 63);
            result[i * 4 + 2] = (byte)(b * 255 / 31);
            result[i * 4 + 3] = (byte)(a * 255);
        }

        return result;
    }

    private static byte[] Decode4444(byte[] data, int offset, int width, int height)
    {
        var result = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var value = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + i * 2, 2));
            result[i * 4 + 0] = (byte)(((value >> 8) & 0xF) * 17);
            result[i * 4 + 1] = (byte)(((value >> 4) & 0xF) * 17);
            result[i * 4 + 2] = (byte)((value & 0xF) * 17);
            result[i * 4 + 3] = (byte)(((value >> 12) & 0xF) * 17);
        }

        return result;
    }

    private static byte[] DecodePalette(byte[] data, int offset, int width, int height, int bits)
    {
        // Header: rasterFormat u32, depth u16, levels u16, w u16, h u16, then palette (256*4 bytes),
        // then indices. Palette entries are BGRA.
        var paletteOffset = offset;
        var paletteBytes = bits == 8 ? 1024 : 128;
        var palette = data.AsSpan(paletteOffset, paletteBytes);
        var indexOffset = paletteOffset + paletteBytes + 4; // +4: u32 data size before the indices
        var result = new byte[width * height * 4];
        var pixelsPerByte = 8 / bits;
        for (var i = 0; i < width * height; i++)
        {
            int index;
            if (bits == 8)
            {
                index = data[indexOffset + i];
            }
            else
            {
                var byteIndex = indexOffset + (i / pixelsPerByte);
                var shift = (i % pixelsPerByte) * bits;
                index = (data[byteIndex] >> shift) & ((1 << bits) - 1);
            }

            result[i * 4 + 0] = palette[index * 4 + 2];
            result[i * 4 + 1] = palette[index * 4 + 1];
            result[i * 4 + 2] = palette[index * 4 + 0];
            result[i * 4 + 3] = palette[index * 4 + 3];
        }

        return result;
    }
}

/// <summary>Minimal DXT (BC1/2/3) decoder. Decodes to RGBA8 top-down rows.</summary>
public static class BcDecoder
{
    public static byte[] DecodeBc1(byte[] data, int offset, int width, int height) =>
        Decode(data, offset, width, height, explicitAlpha: false);

    public static byte[] DecodeBc2(byte[] data, int offset, int width, int height) =>
        Decode(data, offset, width, height, explicitAlpha: true);

    public static byte[] DecodeBc3(byte[] data, int offset, int width, int height) =>
        Decode(data, offset, width, height, explicitAlpha: false, interpolateAlpha: true);

    private static byte[] Decode(byte[] data, int offset, int width, int height, bool explicitAlpha, bool interpolateAlpha = false)
    {
        var blockBytes = explicitAlpha || interpolateAlpha ? 16 : 8;
        var blocksX = (width + 3) / 4;
        var blocksY = (height + 3) / 4;
        var result = new byte[width * height * 4];

        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                var blockOffset = offset + (by * blocksX + bx) * blockBytes;
                if (blockOffset + blockBytes > data.Length)
                {
                    return result; // truncated
                }

                var block = data.AsSpan(blockOffset, blockBytes);
                byte[] alpha = new byte[16];
                Array.Fill(alpha, (byte)255);
                var colorOffset = 0;

                if (explicitAlpha)
                {
                    for (var i = 0; i < 16; i++)
                    {
                        var nibble = (byte)((block[i / 2] >> ((i % 2) * 4)) & 0xF);
                        alpha[i] = (byte)(nibble * 17);
                    }

                    colorOffset = 8;
                }
                else if (interpolateAlpha)
                {
                    alpha = DecodeBc3Alpha(block[0..8]);
                    colorOffset = 8;
                }

                // Colour part: two 565 endpoints + 16 2-bit indices (little-endian u32).
                var c0 = BinaryPrimitives.ReadUInt16LittleEndian(block[colorOffset..(colorOffset + 2)]);
                var c1 = BinaryPrimitives.ReadUInt16LittleEndian(block[(colorOffset + 2)..(colorOffset + 4)]);
                var indices = BinaryPrimitives.ReadUInt32LittleEndian(block[(colorOffset + 4)..(colorOffset + 8)]);

                // BC2/BC3 colour blocks are always 4-colour; only BC1 uses c0 <= c1 for 1-bit alpha.
                var palette = Bc1Palette(c0, c1, !explicitAlpha && !interpolateAlpha, out var transparent1);

                for (var py = 0; py < 4; py++)
                {
                    for (var px = 0; px < 4; px++)
                    {
                        var x = bx * 4 + px;
                        var y = by * 4 + py;
                        if (x >= width || y >= height) continue;

                        var pixelIndex = py * 4 + px;
                        var code = (indices >> (pixelIndex * 2)) & 3;
                        var dest = (y * width + x) * 4;

                        if (transparent1 && code == 3)
                        {
                            result[dest + 3] = 0;
                        }
                        else
                        {
                            var (r, g, b) = palette[code];
                            result[dest + 0] = r;
                            result[dest + 1] = g;
                            result[dest + 2] = b;
                            result[dest + 3] = alpha.Length == 0 ? (byte)255 : alpha[pixelIndex];
                        }
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Reads a 48-bit little-endian value from a span of at least 6 bytes.</summary>
    private static ulong ReadUInt48LittleEndian(ReadOnlySpan<byte> source)
    {
        ulong value = 0;
        for (var i = 0; i < 6; i++)
        {
            value |= (ulong)source[i] << (8 * i);
        }

        return value;
    }

    private static byte[] DecodeBc3Alpha(ReadOnlySpan<byte> block)
    {
        var a0 = block[0];
        var a1 = block[1];
        var result = new byte[16];
        var alphas = new byte[8];
        alphas[0] = a0;
        alphas[1] = a1;
        // alphas[0] and [1] are the endpoints; the interpolated values start at index 2.
        if (a0 > a1)
        {
            for (var i = 1; i <= 6; i++)
            {
                alphas[i + 1] = (byte)(((7 - i) * a0 + i * a1) / 7);
            }
        }
        else
        {
            for (var i = 1; i <= 4; i++)
            {
                alphas[i + 1] = (byte)(((5 - i) * a0 + i * a1) / 5);
            }

            alphas[6] = 0;
            alphas[7] = 255;
        }

        var bits = ReadUInt48LittleEndian(block[2..8]);
        for (var i = 0; i < 16; i++)
        {
            result[i] = alphas[(int)((bits >> (i * 3)) & 7)];
        }

        return result;
    }

    private static (byte R, byte G, byte B)[] Bc1Palette(ushort c0, ushort c1, bool allowTransparent, out bool transparent1)
    {
        static (byte, byte, byte) Rgb(ushort value)
        {
            var r = (byte)((value >> 11) & 0x1F);
            var g = (byte)((value >> 5) & 0x3F);
            var b = (byte)(value & 0x1F);
            return ((byte)(r * 255 / 31), (byte)(g * 255 / 63), (byte)(b * 255 / 31));
        }

        var p0 = Rgb(c0);
        var p1 = Rgb(c1);
        transparent1 = allowTransparent && c0 <= c1;
        if (transparent1)
        {
            // 3-colour mode: index 3 = transparent black.
            return
            [
                p0, p1,
                ((byte)((p0.Item1 + p1.Item1) / 2), (byte)((p0.Item2 + p1.Item2) / 2), (byte)((p0.Item3 + p1.Item3) / 2)),
                (0, 0, 0),
            ];
        }

        return
        [
            p0, p1,
            ((byte)((2 * p0.Item1 + p1.Item1) / 3), (byte)((2 * p0.Item2 + p1.Item2) / 3), (byte)((2 * p0.Item3 + p1.Item3) / 3)),
            ((byte)((p0.Item1 + 2 * p1.Item1) / 3), (byte)((p0.Item2 + 2 * p1.Item2) / 3), (byte)((p0.Item3 + 2 * p1.Item3) / 3)),
        ];
    }
}

