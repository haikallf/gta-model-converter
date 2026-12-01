namespace VehicleForge.Formats.Rage;

/// <summary>
/// BC1 (DXT1) / BC3 (DXT5) block encoder for YTD output: per 4x4 block, 565 colour
/// endpoints picked along the block's principal axis and refined by least squares, nearest
/// palette index per pixel; BC3 alpha uses the 8-value ramp (alpha0 &gt; alpha1).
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
                EncodeColourBlock(rgba, width, height, bx, by, output, (by * blocksX + bx) * 8, allowTransparent: true);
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
                EncodeAlphaBlock(rgba, width, height, bx, by, output, offset);
                // BC3 colour blocks are always 4-colour: no transparent-black mode.
                EncodeColourBlock(rgba, width, height, bx, by, output, offset + 8, allowTransparent: false);
            }
        }

        return output;
    }

    private static void EncodeColourBlock(byte[] rgba, int width, int height, int bx, int by, byte[] output, int offset, bool allowTransparent)
    {
        Span<float> colours = stackalloc float[48];
        Span<bool> clear = stackalloc bool[16];
        var anyClear = false;
        var opaqueCount = 0;
        var mean = new float[3];
        for (var i = 0; i < 16; i++)
        {
            var sx = Math.Min(bx * 4 + (i % 4), width - 1);
            var sy = Math.Min(by * 4 + (i / 4), height - 1);
            var src = (sy * width + sx) * 4;
            colours[i * 3] = rgba[src];
            colours[i * 3 + 1] = rgba[src + 1];
            colours[i * 3 + 2] = rgba[src + 2];
            clear[i] = allowTransparent && rgba[src + 3] < 128;
            if (clear[i])
            {
                anyClear = true;
                continue;
            }

            opaqueCount++;
            mean[0] += rgba[src];
            mean[1] += rgba[src + 1];
            mean[2] += rgba[src + 2];
        }

        if (opaqueCount == 0)
        {
            // Fully transparent block: 3-colour mode, every index 3 (transparent black).
            WriteBlock(output, offset, 0, 1, 0xFFFFFFFFu);
            return;
        }

        for (var c = 0; c < 3; c++)
        {
            mean[c] /= opaqueCount;
        }

        // Principal axis of the opaque colours (power iteration on the 3x3 covariance).
        float cxx = 0, cxy = 0, cxz = 0, cyy = 0, cyz = 0, czz = 0;
        for (var i = 0; i < 16; i++)
        {
            if (clear[i])
            {
                continue;
            }

            var r = colours[i * 3] - mean[0];
            var g = colours[i * 3 + 1] - mean[1];
            var b = colours[i * 3 + 2] - mean[2];
            cxx += r * r; cxy += r * g; cxz += r * b;
            cyy += g * g; cyz += g * b; czz += b * b;
        }

        float ax = 0.57735f, ay = 0.57735f, az = 0.57735f;
        for (var iter = 0; iter < 8; iter++)
        {
            var nx = cxx * ax + cxy * ay + cxz * az;
            var ny = cxy * ax + cyy * ay + cyz * az;
            var nz = cxz * ax + cyz * ay + czz * az;
            var length = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (length < 1e-6f)
            {
                break;
            }

            (ax, ay, az) = (nx / length, ny / length, nz / length);
        }

        var minT = float.MaxValue;
        var maxT = float.MinValue;
        for (var i = 0; i < 16; i++)
        {
            if (clear[i])
            {
                continue;
            }

            var t = (colours[i * 3] - mean[0]) * ax + (colours[i * 3 + 1] - mean[1]) * ay + (colours[i * 3 + 2] - mean[2]) * az;
            minT = MathF.Min(minT, t);
            maxT = MathF.Max(maxT, t);
        }

        var lo = Clamp565(mean[0] + ax * minT, mean[1] + ay * minT, mean[2] + az * minT);
        var hi = Clamp565(mean[0] + ax * maxT, mean[1] + ay * maxT, mean[2] + az * maxT);

        // Refine: assign indices, then re-fit the endpoints by least squares; keep the best.
        var bestError = float.MaxValue;
        var bestC0 = hi;
        var bestC1 = lo;
        var bestIndices = 0u;
        for (var pass = 0; pass < 3; pass++)
        {
            var (c0, c1) = Order(hi, lo, anyClear);
            var (indices, error) = Assign(colours, clear, c0, c1);
            if (error < bestError)
            {
                (bestError, bestC0, bestC1, bestIndices) = (error, c0, c1, indices);
            }

            if (error <= 0f || !Refit(colours, clear, indices, anyClear, c0, c1, out var nlo, out var nhi))
            {
                break;
            }

            (lo, hi) = (nlo, nhi);
        }

        WriteBlock(output, offset, bestC0, bestC1, bestIndices);
    }

    /// <summary>Opaque blocks need c0 &gt; c1 (4-colour mode); blocks with transparent pixels need c0 &lt;= c1.</summary>
    private static (ushort C0, ushort C1) Order(ushort a, ushort b, bool threeColour)
    {
        if (threeColour)
        {
            return a <= b ? (a, b) : (b, a);
        }

        if (a == b)
        {
            // Equal endpoints would select the 3-colour mode; nudge one so the palette stays 4-colour.
            // The interpolated entries stay within a quantisation step of the true colour.
            return a < 0xFFFF ? ((ushort)(a + 1), a) : (a, (ushort)(a - 1));
        }

        return a > b ? (a, b) : (b, a);
    }

    private static ((int R, int G, int B)[] Palette, int Count) BuildPalette(ushort c0, ushort c1)
    {
        var p0 = From565(c0);
        var p1 = From565(c1);
        if (c0 > c1)
        {
            return ([p0, p1, ((2 * p0.R + p1.R) / 3, (2 * p0.G + p1.G) / 3, (2 * p0.B + p1.B) / 3),
                ((p0.R + 2 * p1.R) / 3, (p0.G + 2 * p1.G) / 3, (p0.B + 2 * p1.B) / 3)], 4);
        }

        return ([p0, p1, ((p0.R + p1.R) / 2, (p0.G + p1.G) / 2, (p0.B + p1.B) / 2), (0, 0, 0)], 3);
    }

    private static (uint Indices, float Error) Assign(ReadOnlySpan<float> colours, ReadOnlySpan<bool> clear, ushort c0, ushort c1)
    {
        var (palette, count) = BuildPalette(c0, c1);
        var indices = 0u;
        var error = 0f;
        for (var i = 0; i < 16; i++)
        {
            int best;
            if (clear[i])
            {
                best = 3;
            }
            else
            {
                best = 0;
                var bestDistance = float.MaxValue;
                for (var k = 0; k < count; k++)
                {
                    var dr = colours[i * 3] - palette[k].R;
                    var dg = colours[i * 3 + 1] - palette[k].G;
                    var db = colours[i * 3 + 2] - palette[k].B;
                    var d = dr * dr + dg * dg + db * db;
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = k;
                    }
                }

                error += bestDistance;
            }

            indices |= (uint)best << (i * 2);
        }

        return (indices, error);
    }

    /// <summary>Least-squares endpoints for the current index assignment (the classic 2x2 solve).</summary>
    private static bool Refit(ReadOnlySpan<float> colours, ReadOnlySpan<bool> clear, uint indices, bool threeColour, ushort c0, ushort c1, out ushort lo, out ushort hi)
    {
        lo = c1;
        hi = c0;
        // Weight of c0 for each index in the palette order used by Assign.
        Span<float> weight = threeColour ? stackalloc float[] { 1f, 0f, 0.5f, 0f } : stackalloc float[] { 1f, 0f, 2f / 3f, 1f / 3f };
        float aa = 0, bb = 0, ab = 0;
        float ar = 0, ag = 0, ab2 = 0, br = 0, bg = 0, bb2 = 0;
        for (var i = 0; i < 16; i++)
        {
            if (clear[i])
            {
                continue;
            }

            var idx = (int)((indices >> (i * 2)) & 3);
            var wa = weight[idx];
            var wb = 1f - wa;
            aa += wa * wa;
            bb += wb * wb;
            ab += wa * wb;
            ar += wa * colours[i * 3]; ag += wa * colours[i * 3 + 1]; ab2 += wa * colours[i * 3 + 2];
            br += wb * colours[i * 3]; bg += wb * colours[i * 3 + 1]; bb2 += wb * colours[i * 3 + 2];
        }

        var det = aa * bb - ab * ab;
        if (MathF.Abs(det) < 1e-6f)
        {
            return false;
        }

        // Normal equations [aa ab; ab bb] * [A; B] = [sumA; sumB], solved per channel.
        ushort Pack(float sa, float sb, float sc, float ta, float tb, float tc, bool first)
        {
            float V(float s, float t) => first ? (s * bb - t * ab) / det : (t * aa - s * ab) / det;
            return Clamp565(V(sa, ta), V(sb, tb), V(sc, tc));
        }

        hi = Pack(ar, ag, ab2, br, bg, bb2, true);
        lo = Pack(ar, ag, ab2, br, bg, bb2, false);
        return true;
    }

    private static void WriteBlock(byte[] output, int offset, ushort c0, ushort c1, uint indices)
    {
        output[offset] = (byte)(c0 & 0xFF);
        output[offset + 1] = (byte)(c0 >> 8);
        output[offset + 2] = (byte)(c1 & 0xFF);
        output[offset + 3] = (byte)(c1 >> 8);
        output[offset + 4] = (byte)(indices & 0xFF);
        output[offset + 5] = (byte)((indices >> 8) & 0xFF);
        output[offset + 6] = (byte)((indices >> 16) & 0xFF);
        output[offset + 7] = (byte)((indices >> 24) & 0xFF);
    }

    /// <summary>
    /// BC3 alpha block: alpha0 = max, alpha1 = min (alpha0 &gt; alpha1 selects the 8-value ramp
    /// alpha0, alpha1, then six steps from alpha0 towards alpha1). A flat block stores equal
    /// endpoints and index 0.
    /// </summary>
    private static void EncodeAlphaBlock(byte[] rgba, int width, int height, int bx, int by, byte[] output, int offset)
    {
        Span<byte> alpha = stackalloc byte[16];
        var minA = 255;
        var maxA = 0;
        for (var i = 0; i < 16; i++)
        {
            var sx = Math.Min(bx * 4 + (i % 4), width - 1);
            var sy = Math.Min(by * 4 + (i / 4), height - 1);
            alpha[i] = rgba[(sy * width + sx) * 4 + 3];
            minA = Math.Min(minA, alpha[i]);
            maxA = Math.Max(maxA, alpha[i]);
        }

        Span<int> ramp = stackalloc int[8];
        ramp[0] = maxA;
        ramp[1] = minA;
        if (maxA > minA)
        {
            for (var k = 1; k <= 6; k++)
            {
                ramp[k + 1] = ((7 - k) * maxA + k * minA + 3) / 7;
            }
        }
        else
        {
            for (var k = 2; k < 8; k++)
            {
                ramp[k] = maxA;
            }
        }

        output[offset] = (byte)maxA;
        output[offset + 1] = (byte)minA;

        // 3-bit indices, 16 values packed LSB first into 6 bytes.
        var packed = 0UL;
        for (var i = 0; i < 16; i++)
        {
            var best = 0;
            var bestDistance = int.MaxValue;
            for (var k = 0; k < 8; k++)
            {
                var d = Math.Abs(alpha[i] - ramp[k]);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = k;
                }
            }

            packed |= (ulong)best << (i * 3);
        }

        for (var i = 0; i < 6; i++)
        {
            output[offset + 2 + i] = (byte)((packed >> (i * 8)) & 0xFF);
        }
    }

    private static ushort Clamp565(float r, float g, float b)
    {
        static int Q(float v, int max) => Math.Clamp((int)MathF.Round(v / 255f * max), 0, max);
        return (ushort)((Q(r, 31) << 11) | (Q(g, 63) << 5) | Q(b, 31));
    }

    private static (int R, int G, int B) From565(ushort value)
    {
        var r = (value >> 11) & 0x1F;
        var g = (value >> 5) & 0x3F;
        var b = value & 0x1F;
        return ((r << 3) | (r >> 2), (g << 2) | (g >> 4), (b << 3) | (b >> 2));
    }
}