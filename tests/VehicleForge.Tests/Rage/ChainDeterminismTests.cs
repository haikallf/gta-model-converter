using VehicleForge.Core;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rage;
using Xunit;

namespace VehicleForge.Tests.Rage;

/// <summary>
/// M7 task 10: determinism of the full chain. The same SA input must produce
/// the same output every run (byte-identical .yft), or game-test results are
/// not reproducible.
/// </summary>
public class ChainDeterminismTests
{
    private static readonly string SultanYft = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.yft"));

    private static readonly string BansheeDff = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sa-stock", "banshee.dff"));

    private static bool SamplesAvailable => File.Exists(SultanYft) && File.Exists(BansheeDff);

    [Fact]
    public void SameInput_ProducesIdenticalYft()
    {
        if (!SamplesAvailable)
        {
            return; // local samples absent; skipping.
        }

        var outA = Path.Combine(Path.GetTempPath(), "vf-m7-det-" + Guid.NewGuid().ToString("N"));
        var outB = Path.Combine(Path.GetTempPath(), "vf-m7-det-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new SaToLegacyConversionService();
            var a = service.Convert(BansheeDff, outA, SultanYft, "car-2door", null, new Report());
            var b = service.Convert(BansheeDff, outB, SultanYft, "car-2door", null, new Report());

            var bytesA = File.ReadAllBytes(a.YftPath);
            var bytesB = File.ReadAllBytes(b.YftPath);
            Assert.Equal(bytesA.Length, bytesB.Length);
            Assert.Equal(bytesA, bytesB);

            if (a.YtdPath is not null && b.YtdPath is not null)
            {
                Assert.Equal(File.ReadAllBytes(a.YtdPath), File.ReadAllBytes(b.YtdPath));
            }
        }
        finally
        {
            if (Directory.Exists(outA))
            {
                Directory.Delete(outA, true);
            }

            if (Directory.Exists(outB))
            {
                Directory.Delete(outB, true);
            }
        }
    }
}
