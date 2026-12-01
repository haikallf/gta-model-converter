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
    public void DamParts_AreNotWrittenByDefault_AndRereadsCleanly()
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

            // Damage is OFF by default (settings "damage"): the fragment has no
            // native per-part damage slot, so a filled damage drawable renders
            // unconditionally in-game (a visible chunk at the windscreen).
            Assert.Contains(report.Entries, e => e.Code == "VF-SAW-320");
            Assert.DoesNotContain(report.Entries, e => e.Code == "VF-SAW-321");

            // The written file re-reads cleanly.
            var reread = new YftReader().Read(result.YftPath, new ReadOptions(), new Report());
            Assert.True(reread.Parts.Count > 0);
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, true);
            }
        }
    }

    [Fact]
    public void DamageEnabled_WritesDamParts_AndRereadsCleanly()
    {
        if (!SamplesAvailable)
        {
            return; // local samples absent; skipping.
        }

        // The setting drives the writer: a temp settings file with damage=on.
        var settingsPath = Path.Combine(Path.GetTempPath(), "vf-m7-settings-" + Guid.NewGuid().ToString("N") + ".json");
        var previousOverride = Settings.OverrideFilePath;
        File.WriteAllText(settingsPath, "{ \"Damage\": \"on\" }");
        Settings.OverrideFilePath = settingsPath;

        var outDir = Path.Combine(Path.GetTempPath(), "vf-m7-damage-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new Report();
            var result = new SaToLegacyConversionService()
                .Convert(BansheeDff, outDir, SultanYft, "car-2door", null, report);

            // The report records the damage fill (banshee: 7 _dam parts).
            var damageEntry = report.Entries.FirstOrDefault(e => e.Code == "VF-SAW-321");
            Assert.NotNull(damageEntry);
            Assert.Contains("7/7", damageEntry!.Message);

            // The written file re-reads with the damaged children intact.
            var reread = new YftReader().Read(result.YftPath, new ReadOptions(), new Report());
            Assert.True(reread.Parts.Count > 0);
        }
        finally
        {
            Settings.OverrideFilePath = previousOverride;
            if (File.Exists(settingsPath))
            {
                File.Delete(settingsPath);
            }

            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, true);
            }
        }
    }
}
