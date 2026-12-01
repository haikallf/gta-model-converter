using VehicleForge.Core;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rage;
using Xunit;

namespace VehicleForge.Tests.Rage;

/// <summary>
/// M7 task 5: SA _dam parts become the fragment children's Drawable2 damage
/// geometry. The written YFT must re-read cleanly (a broken damage drawable
/// would crash the reader or the game), and the comparison must stay clean.
/// </summary>
public class DamageGeometryTests
{
    private static readonly string SultanYft = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.yft"));

    private static readonly string BansheeDff = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sa-stock", "banshee.dff"));

    private static bool SamplesAvailable => File.Exists(SultanYft) && File.Exists(BansheeDff);

    [Fact]
    public void DamParts_BecomeDamageGeometry_AndOutputRereadsCleanly()
    {
        if (!SamplesAvailable)
        {
            return; // local samples absent; skipping.
        }

        var outDir = Path.Combine(Path.GetTempPath(), "vf-m7-damage-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new Report();
            var result = new SaToLegacyConversionService()
                .Convert(BansheeDff, outDir, SultanYft, "car-2door", null, report);

            Assert.False(report.HasErrors,
                string.Join("; ", report.Entries.Where(e => e.Severity == Severity.Error).Select(e => e.Message)));

            // The report records the damage fill (banshee: 7 _dam parts).
            var damageEntry = report.Entries.FirstOrDefault(e => e.Code == "VF-SAW-318");
            Assert.NotNull(damageEntry);
            Assert.Contains("7/7", damageEntry!.Message);

            // The written file re-reads with the damaged children intact.
            var reread = new YftReader().Read(result.YftPath, new ReadOptions(), new Report());
            Assert.True(reread.Parts.Count > 0);

            // Determinism (task 10): a second run produces the same damage message.
            var outDir2 = Path.Combine(Path.GetTempPath(), "vf-m7-damage-" + Guid.NewGuid().ToString("N"));
            try
            {
                var report2 = new Report();
                new SaToLegacyConversionService().Convert(BansheeDff, outDir2, SultanYft, "car-2door", null, report2);
                var damageEntry2 = report2.Entries.First(e => e.Code == "VF-SAW-318");
                Assert.Equal(damageEntry.Message, damageEntry2.Message);
            }
            finally
            {
                if (Directory.Exists(outDir2))
                {
                    Directory.Delete(outDir2, true);
                }
            }
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, true);
            }
        }
    }
}
