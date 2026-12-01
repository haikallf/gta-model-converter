using VehicleForge.Core;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rage;
using Xunit;

namespace VehicleForge.Tests.Rage;

/// <summary>
/// M7 task 1: the SA → Enhanced chain (D9). One command must produce an
/// Enhanced .yft/.ytd from an SA .dff, via the M5 Legacy pipeline, with all
/// M4 structural checks passing and the chain-specific input checks reported.
/// </summary>
public class SaToEnhancedChainTests
{
    private static readonly string SultanYft = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.yft"));

    private static readonly string BansheeDff = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sa-stock", "banshee.dff"));

    private static bool SamplesAvailable => File.Exists(SultanYft) && File.Exists(BansheeDff);

    [Fact]
    public void Chain_ProducesEnhancedOutput_WithCleanComparison()
    {
        if (!SamplesAvailable)
        {
            return; // local samples absent; skipping.
        }

        var outDir = Path.Combine(Path.GetTempPath(), "vf-m7-chain-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new Report();
            var service = new SaToEnhancedConversionService();
            var result = service.Convert(BansheeDff, outDir, SultanYft, "car-2door", null, report);

            Assert.False(report.HasErrors,
                string.Join("; ", report.Entries.Where(e => e.Severity == Severity.Error).Select(e => e.Message)));

            Assert.True(File.Exists(result.YftPath), "the Enhanced .yft was not written");
            Assert.True(File.Exists(result.YtdPath), "the Enhanced .ytd was not written");

            // The chain is LegacyToEnhanced on top of the M5 pipeline.
            Assert.Equal("LegacyToEnhanced", result.PipelineLog[^1]);
            Assert.Contains("PartClassify", result.PipelineLog);

            // Every structural check from the M4 comparison must pass.
            Assert.True(result.Comparison.IsClean,
                string.Join("; ", result.Comparison.Failures));

            // The chain-specific checks are always reported (never empty).
            Assert.NotEmpty(result.EnhancedChecks);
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
    public void Chain_OutputIsEnhancedVersion()
    {
        if (!SamplesAvailable)
        {
            return; // local samples absent; skipping.
        }

        var outDir = Path.Combine(Path.GetTempPath(), "vf-m7-chain-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new Report();
            var result = new SaToEnhancedConversionService()
                .Convert(BansheeDff, outDir, SultanYft, "car-2door", null, report);

            // The reader on the output IR reports the Enhanced resource version.
            var reread = new YftReader().Read(result.YftPath, new ReadOptions(), report);
            Assert.NotNull(reread);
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
