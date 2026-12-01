using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rw.Txd;
using Xunit;

namespace VehicleForge.Tests.Dff;

/// <summary>
/// TXD raster format detection (M5): stock SA dictionaries signal their packing in
/// ways the first implementation got wrong, which showed up as garbage textures
/// (dots in the tyre tread, blank rims).
/// </summary>
public class TxdFormatTests
{
    [Fact]
    public void CompressionFlagWithEmptyFourcc_MeansDxt1()
    {
        // wheels.txd (stock SA): DXT1 with an empty fourCC and compression=1.
        Assert.Equal(RwRasterFormat.Dxt1, DecodeTexture.RasterFormatOf(0x200, string.Empty, 16, compression: 1));
    }

    [Fact]
    public void FourccStillWins()
    {
        Assert.Equal(RwRasterFormat.Dxt5, DecodeTexture.RasterFormatOf(0, "DXT5", 16, compression: 1));
        Assert.Equal(RwRasterFormat.Dxt1, DecodeTexture.RasterFormatOf(0, "DXT1", 16));
    }

    [Fact]
    public void UncompressedFormatsUseTheRasterFormatBits()
    {
        Assert.Equal(RwRasterFormat.Rgba8888, DecodeTexture.RasterFormatOf(0x800, string.Empty, 32));
        Assert.Equal(RwRasterFormat.Rgba1555, DecodeTexture.RasterFormatOf(0x100, string.Empty, 16));
        Assert.Equal(RwRasterFormat.Rgba565, DecodeTexture.RasterFormatOf(0x200, string.Empty, 16));
        Assert.Equal(RwRasterFormat.Rgba4444, DecodeTexture.RasterFormatOf(0x400, string.Empty, 16));
    }

    [Fact]
    public void PalettisedFormatsUseTheRasterFormatMask()
    {
        Assert.Equal(RwRasterFormat.Palette8, DecodeTexture.RasterFormatOf(0x8100, string.Empty, 8));
        Assert.Equal(RwRasterFormat.Palette4, DecodeTexture.RasterFormatOf(0x8100, string.Empty, 4));
    }
}
