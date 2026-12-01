using VehicleForge.Formats.Rage;
using VehicleForge.Formats.Rw.Txd;
using Xunit;

namespace VehicleForge.Tests.Rage;

/// <summary>
/// BC encoder round-trip tests: encode with BcEncoder, decode with the RW
/// BcDecoder (M1, verified against real files), compare. Guardrail for the
/// YTD writing path (M5 task 5).
/// </summary>
public class BcEncoderTests
{
    private static byte[] GradientRgba(int width, int height, byte alpha = 255, bool alphaRamp = false)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                pixels[i] = (byte)(x * 255 / Math.Max(1, width - 1));
                pixels[i + 1] = (byte)(y * 255 / Math.Max(1, height - 1));
                pixels[i + 2] = (byte)(255 - x * 255 / Math.Max(1, width - 1));
                pixels[i + 3] = alphaRamp ? (byte)(x * 255 / Math.Max(1, width - 1)) : alpha;
            }
        }

        return pixels;
    }

    [Theory]
    [InlineData(8, 8)]
    [InlineData(16, 16)]
    [InlineData(64, 64)]
    public void Bc1_RoundTripsFlatColours(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 200;
            pixels[i + 1] = 100;
            pixels[i + 2] = 50;
            pixels[i + 3] = 255;
        }

        var encoded = BcEncoder.EncodeBc1(pixels, width, height);
        var decoded = BcDecoder.DecodeBc1(encoded, 0, width, height);

        Assert.Equal(width * height * 4, decoded.Length);
        for (var i = 0; i < decoded.Length; i += 4)
        {
            Assert.InRange(decoded[i], 180, 220);
            Assert.InRange(decoded[i + 1], 80, 120);
            Assert.InRange(decoded[i + 2], 30, 70);
            Assert.Equal(255, decoded[i + 3]);
        }
    }

    [Fact]
    public void Bc1_BlockSizeMatchesFormat()
    {
        var pixels = GradientRgba(64, 64);
        var encoded = BcEncoder.EncodeBc1(pixels, 64, 64);
        Assert.Equal(16 * 16 * 8, encoded.Length); // 8 bytes per 4x4 block
    }

    [Fact]
    public void Bc3_BlockSizeMatchesFormat()
    {
        var pixels = GradientRgba(64, 64, alphaRamp: true);
        var encoded = BcEncoder.EncodeBc3(pixels, 64, 64);
        Assert.Equal(16 * 16 * 16, encoded.Length); // 16 bytes per 4x4 block
    }

    [Fact]
    public void Bc3_PreservesAlphaEndpoints()
    {
        var pixels = GradientRgba(8, 8, alphaRamp: true);
        var encoded = BcEncoder.EncodeBc3(pixels, 8, 8);
        var decoded = BcDecoder.DecodeBc3(encoded, 0, 8, 8);

        // Endpoint columns: alpha 0 and alpha 255.
        Assert.InRange(decoded[3], 0, 16); // x=0
        Assert.InRange(decoded[(8 - 1) * 4 + 3], 239, 255); // x=max
    }

    [Fact]
    public void Bc3_RoundTripsMidRangeAlpha()
    {
        // Alpha values strictly between the block's extremes must decode close to the source
        // (the alpha0/alpha1 ordering selects the ramp mode: a wrong order scrambles them).
        var random = new Random(7);
        var pixels = new byte[32 * 32 * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 90;
            pixels[i + 1] = 120;
            pixels[i + 2] = 200;
            pixels[i + 3] = (byte)random.Next(20, 235);
        }

        var decoded = BcDecoder.DecodeBc3(BcEncoder.EncodeBc3(pixels, 32, 32), 0, 32, 32);
        long error = 0;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            error += Math.Abs(pixels[i] - decoded[i]);
        }

        Assert.True(error / (32 * 32) <= 20, $"mean alpha error {error / (32 * 32)}");
    }

    [Fact]
    public void Bc1_UpscaledDetailSurvives()
    {
        // 8x8 random colours, each pixel repeated as a 4x4 block: every block is flat, so the
        // round trip must be (nearly) lossless.
        var random = new Random(11);
        var small = new byte[8 * 8 * 3];
        random.NextBytes(small);
        var pixels = new byte[32 * 32 * 4];
        for (var y = 0; y < 32; y++)
        {
            for (var x = 0; x < 32; x++)
            {
                var s = ((y / 4) * 8 + x / 4) * 3;
                var d = (y * 32 + x) * 4;
                pixels[d] = small[s];
                pixels[d + 1] = small[s + 1];
                pixels[d + 2] = small[s + 2];
                pixels[d + 3] = 255;
            }
        }

        var decoded = BcDecoder.DecodeBc1(BcEncoder.EncodeBc1(pixels, 32, 32), 0, 32, 32);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            Assert.InRange(Math.Abs(pixels[i] - decoded[i]), 0, 9);
            Assert.InRange(Math.Abs(pixels[i + 1] - decoded[i + 1]), 0, 5);
            Assert.InRange(Math.Abs(pixels[i + 2] - decoded[i + 2]), 0, 9);
        }
    }

    [Theory]
    [InlineData(255, 0, 2, 218)] // 8-value ramp: (6*255 + 0) / 7
    [InlineData(255, 0, 7, 36)]  // (255 + 6*0) / 7
    [InlineData(0, 255, 2, 51)]  // 6-value ramp: (4*0 + 255) / 5
    [InlineData(0, 255, 6, 0)]
    [InlineData(0, 255, 7, 255)]
    public void Bc3Decoder_FollowsTheAlphaRampSpec(int alpha0, int alpha1, int index, int expected)
    {
        var block = new byte[16];
        block[0] = (byte)alpha0;
        block[1] = (byte)alpha1;
        var bits = 0UL;
        for (var i = 0; i < 16; i++)
        {
            bits |= (ulong)index << (i * 3);
        }

        for (var i = 0; i < 6; i++)
        {
            block[2 + i] = (byte)((bits >> (i * 8)) & 0xFF);
        }

        var decoded = BcDecoder.DecodeBc3(block, 0, 4, 4);
        Assert.Equal(expected, decoded[3]);
    }

    [Fact]
    public void Bc1_HandlesNonMultipleOfFourSizes()
    {
        // 6x6: blocks round up to 2x2 blocks of 4x4 = 4 blocks.
        var pixels = GradientRgba(6, 6);
        var encoded = BcEncoder.EncodeBc1(pixels, 6, 6);
        Assert.Equal(2 * 2 * 8, encoded.Length);
    }
}
