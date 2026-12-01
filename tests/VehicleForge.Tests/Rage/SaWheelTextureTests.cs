using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rw.Txd;
using Xunit;

namespace VehicleForge.Tests.Rage;

/// <summary>
/// Checks the SA wheel textures that the V conversion depends on: the tyre
/// (vehicletyres128) and the rim (banshee92wheel32). They come from the shared
/// models\generic\wheels.txd, whose rasters are DXT1 with an empty fourCC.
/// </summary>
public class SaWheelTextureTests
{
    private static string WheelsTxd => Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sa-stock", "wheels.txd"));

    [Fact]
    public void SharedDictionaries_DecodeTheTyreAndRimTextures()
    {
        // The tyre (vehicletyres128) lives in vehicle.txd, the model's own rim
        // texture (banshee92wheel32) in the vehicle's .txd; wheels.txd holds the
        // generic V-style wheel sets (wheel_rim64, tyre64a).
        var vehicleTxd = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sa-stock", "vehicle.txd"));
        var bansheeTxd = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sa-stock", "banshee.txd"));
        var wheelsTxd = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sa-stock", "wheels.txd"));

        if (!File.Exists(vehicleTxd))
        {
            return; // local samples absent; skipping.
        }

        var report = new Report();
        var reader = new TxdReader();

        var vehicleTextures = reader.Read(vehicleTxd, report);
        var tyre = vehicleTextures.FirstOrDefault(t => t.Name.Equals("vehicletyres128", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(tyre);
        Assert.True(tyre!.Width > 0 && tyre.Height > 0);
        Assert.True(AverageBrightness(tyre) > 20, $"vehicletyres128 decodes nearly black ({AverageBrightness(tyre):F1})");

        if (File.Exists(bansheeTxd))
        {
            var bansheeTextures = reader.Read(bansheeTxd, report);
            var rim = bansheeTextures.FirstOrDefault(t => t.Name.Equals("banshee92wheel32", StringComparison.OrdinalIgnoreCase));
            Assert.NotNull(rim);
            Assert.True(rim!.Width > 0 && rim.Height > 0);
            Assert.True(AverageBrightness(rim) > 20, $"banshee92wheel32 decodes nearly black ({AverageBrightness(rim):F1})");
        }

        if (File.Exists(wheelsTxd))
        {
            var wheelTextures = reader.Read(wheelsTxd, report);
            Assert.NotEmpty(wheelTextures);
        }

        Assert.DoesNotContain(report.Entries, e => e.Code == "VF-TXD-200");
    }

    [Fact]
    public void VehicleTxd_DecodesTheSharedCarTextures()
    {
        var vehicleTxd = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sa-stock", "vehicle.txd"));
        if (!File.Exists(vehicleTxd))
        {
            return;
        }

        var report = new Report();
        var textures = new TxdReader().Read(vehicleTxd, report);
        Assert.DoesNotContain(report.Entries, e => e.Code == "VF-TXD-200");
        Assert.NotEmpty(textures);
    }

    private static double AverageBrightness(Texture texture)
    {
        double sum = 0;
        var count = 0;
        for (var i = 0; i + 3 < texture.Pixels.Length; i += 4)
        {
            sum += (texture.Pixels[i] + texture.Pixels[i + 1] + texture.Pixels[i + 2]) / 3.0;
            count++;
        }

        return count == 0 ? 0 : sum / count;
    }
}

