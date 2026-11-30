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
    public void Bc1_HandlesNonMultipleOfFourSizes()
    {
        // 6x6: blocks round up to 2x2 blocks of 4x4 = 4 blocks.
        var pixels = GradientRgba(6, 6);
        var encoded = BcEncoder.EncodeBc1(pixels, 6, 6);
        Assert.Equal(2 * 2 * 8, encoded.Length);
    }
}
