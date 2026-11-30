namespace VehicleForge.Formats.Rage;

/// <summary>
/// Minimal BC1 (DXT1) / BC3 (DXT5) block encoder for YTD output. Quality is
/// "good enough for MVP": 4x4 blocks, per-block 565 colour endpoints with
/// interpolation, BC3 alpha endpoints with 6-value ramp.
/// </summary>
public static class BcEncoder
{
    public static byte[] EncodeBc1(byte[] rgba, int width, int height)
    {
        var blocksX = Math.Max(1, (width + 3) / 4);
        var blocksY = Math.Max(1, (height + 3) / 4);
        var output = new byte[blocksX * blocksY * 8];

        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                EncodeBc1Block(rgba, width, height, bx, by, output, (by * blocksX + bx) * 8);
            }
        }

        return output;
    }

    public static byte[] EncodeBc3(byte[] rgba, int width, int height)
    {
        var blocksX = Math.Max(1, (width + 3) / 4);
        var blocksY = Math.Max(1, (height + 3) / 4);
        var output = new byte[blocksX * blocksY * 16];

        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                var offset = (by * blocksX + bx) * 16;
                EncodeBc3Alpha(rgba, width, height, bx, by, output, offset);
                EncodeBc1Block(rgba, width, height, bx, by, output, offset + 8);
            }
        }

        return output;
    }

    private static void EncodeBc1Block(byte[] rgba, int width, int height, int bx, int by, byte[] output, int offset)
    {
        // Gather the block's colours.
        Span<byte> block = stackalloc byte[48];
        var hasAlpha = false;
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var sx = Math.Min(bx * 4 + x, width - 1);
                var sy = Math.Min(by * 4 + y, height - 1);
                var src = (sy * width + sx) * 4;
                var dst = (y * 4 + x) * 3;
                block[dst] = rgba[src];
                block[dst + 1] = rgba[src + 1];
                block[dst + 2] = rgba[src + 2];
                if (rgba[src + 3] < 128)
                {
                    hasAlpha = true;
                }
            }
        }

        // Endpoints: min/max along the luminance axis (a cheap 2-means).
        var (c0, c1) = MinMaxEndpoints(block);

        // BC1 transparent-black trick: when the block has transparent pixels,
        // c0 <= c1 means index 3 is "transparent black"; swap if needed.
        if (hasAlpha && c0 > c1)
        {
            (c1, c0) = (c0, c1);
        }
        else if (!hasAlpha && c0 < c1)
        {
            (c0, c1) = (c1, c0); // opaque blocks want c0 > c1 (4-colour mode)
        }

        output[offset] = (byte)(c0 & 0xFF);
        output[offset + 1] = (byte)(c0 >> 8);
        output[offset + 2] = (byte)(c1 & 0xFF);
        output[offset + 3] = (byte)(c1 >> 8);

        // Palette (4 colours, standard interpolation).
        Span<(byte R, byte G, byte B)> palette = stackalloc (byte, byte, byte)[4];
        palette[0] = From565(c0);
        palette[1] = From565(c1);
        palette[2] = c0 > c1
            ? Lerp(palette[0], palette[1], 1f / 3f)
            : Lerp(palette[0], palette[1], 0.5f);
        palette[3] = c0 > c1
            ? Lerp(palette[0], palette[1], 2f / 3f)
            : (R: (byte)0, G: (byte)0, B: (byte)0); // transparent black in 3-colour mode

        // Indices.
        var indices = 0u;
        for (var i = 0; i < 16; i++)
        {
            var alpha = GetBlockAlpha(rgba, width, height, bx, by, i);
            var idx = alpha < 128 ? 3 : Nearest(palette, block[i * 3], block[i * 3 + 1], block[i * 3 + 2], c0 > c1);
            indices |= (uint)idx << (i * 2);
        }

        output[offset + 4] = (byte)(indices & 0xFF);
        output[offset + 5] = (byte)((indices >> 8) & 0xFF);
        output[offset + 6] = (byte)((indices >> 16) & 0xFF);
        output[offset + 7] = (byte)((indices >> 24) & 0xFF);
    }

    private static int GetBlockAlpha(byte[] rgba, int width, int height, int bx, int by, int i)
    {
        var x = Math.Min(bx * 4 + (i % 4), width - 1);
        var y = Math.Min(by * 4 + (i / 4), height - 1);
        return rgba[(y * width + x) * 4 + 3];
    }

    private static (ushort Max, ushort Min) MinMaxEndpoints(ReadOnlySpan<byte> block)
    {
        var minL = int.MaxValue;
        var maxL = int.MinValue;
        var minR = 0;
        var minG = 0;
        var minB = 0;
        var maxR = 0;
        var maxG = 0;
        var maxB = 0;
        for (var i = 0; i < 16; i++)
        {
            var r = block[i * 3];
            var g = block[i * 3 + 1];
            var b = block[i * 3 + 2];
            var l = r * 30 + g * 59 + b * 11;
            if (l < minL)
            {
                (minL, minR, minG, minB) = (l, (int)r, (int)g, (int)b);
            }

            if (l > maxL)
            {
                (maxL, maxR, maxG, maxB) = (l, (int)r, (int)g, (int)b);
            }
        }

        return (To565((byte)maxR, (byte)maxG, (byte)maxB), To565((byte)minR, (byte)minG, (byte)minB));
    }

    private static int Nearest(ReadOnlySpan<(byte R, byte G, byte B)> palette, byte r, byte g, byte b, bool fourColour)
    {
        var best = 0;
        var bestDistance = int.MaxValue;
        for (var i = 0; i < (fourColour ? 4 : 3); i++)
        {
            var dr = r - (int)palette[i].R;
            var dg = g - (int)palette[i].G;
            var db = b - (int)palette[i].B;
            var d = dr * dr + dg * dg + db * db;
            if (d < bestDistance)
            {
                bestDistance = d;
                best = i;
            }
        }

        return best;
    }

    private static void EncodeBc3Alpha(byte[] rgba, int width, int height, int bx, int by, byte[] output, int offset)
    {
        var minA = 255;
        var maxA = 0;
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var sx = Math.Min(bx * 4 + x, width - 1);
                var sy = Math.Min(by * 4 + y, height - 1);
                var a = rgba[(sy * width + sx) * 4 + 3];
                minA = Math.Min(minA, a);
                maxA = Math.Max(maxA, a);
            }
        }

        // Alpha endpoints; the ramp is 6 interpolated + 2 endpoint values.
        Span<byte> ramp = stackalloc byte[8];
        if (maxA > minA)
        {
            for (var i = 0; i < 8; i++)
            {
                ramp[i] = (byte)(minA + ((maxA - minA) * i) / 7);
            }
        }
        else
        {
            for (var i = 0; i < 8; i++)
            {
                ramp[i] = (byte)minA;
            }
        }

        output[offset] = ramp[0];
        output[offset + 1] = ramp[7];

        // 3-bit indices, LSB first per byte, 16 values in 6 bytes.
        var indices = new ulong();
        for (var i = 0; i < 16; i++)
        {
            var a = GetBlockAlpha(rgba, width, height, bx, by, i);
            var idx = NearestRamp(ramp, a);
            indices |= (ulong)idx << (i * 3);
        }

        for (var i = 0; i < 6; i++)
        {
            output[offset + 2 + i] = (byte)((indices >> (i * 8)) & 0xFF);
        }
    }

    private static int NearestRamp(ReadOnlySpan<byte> ramp, int alpha)
    {
        var best = 0;
        var bestDistance = int.MaxValue;
        for (var i = 0; i < 8; i++)
        {
            var d = Math.Abs(alpha - ramp[i]);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = i;
            }
        }

        return best;
    }

    private static ushort To565(byte r, byte g, byte b) =>
        (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));

    private static (byte R, byte G, byte B) From565(ushort value) =>
        ((byte)(((value >> 11) & 0x1F) * 255 / 31), (byte)(((value >> 5) & 0x3F) * 255 / 63), (byte)((value & 0x1F) * 255 / 31));

    private static (byte R, byte G, byte B) Lerp((byte R, byte G, byte B) a, (byte R, byte G, byte B) b, float t) =>
        ((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
