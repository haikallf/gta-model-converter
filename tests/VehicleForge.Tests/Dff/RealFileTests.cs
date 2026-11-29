using VehicleForge.Core;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Validation;
using VehicleForge.Formats.Rw.Dff;
using VehicleForge.Formats.Rw.Txd;
using Xunit;

namespace VehicleForge.Tests.Dff;

/// <summary>
/// Optional tests against the user's real SA vehicle sample.
/// Skipped when the file is absent, so CI never needs game assets.
/// Path comes from tests\local.settings.json (git-ignored) or the default sample location.
/// </summary>
public class RealFileTests
{
    private static string? FindLocalFile()
    {
        var candidates = new List<string>();
        var local = Path.Combine(AppContext.BaseDirectory, "local.settings.json");
        if (File.Exists(local))
        {
            // simple key scan, no JSON parser dependency needed here
            foreach (var line in File.ReadAllLines(local))
            {
                if (line.Contains("DffPath", StringComparison.OrdinalIgnoreCase))
                {
                    var value = line.Split(':', 2)[1].Trim().Trim('"', ',');
                    candidates.Add(value);
                }
            }
        }

        candidates.Add(@"E:\GTA Models\GTA SA\Reverb Acceleracers\Reverb Acceleracers.dff");
        return candidates.FirstOrDefault(File.Exists);
    }

    [Fact]
    public void RealDff_ParsesWithoutCrash()
    {
        var path = FindLocalFile();
        if (path is null)
        {
            return; // Real SA sample not present; skipping (no game assets in CI).
        }

        var report = new Report();
        var vehicle = new DffReader().Read(path, new ReadOptions(), report);

        Assert.NotEmpty(vehicle.Skeleton);
        Assert.NotEmpty(vehicle.Materials);

        IrValidator.Validate(vehicle, report);
        // Real files may warn; we assert no hard errors.
        Assert.False(report.HasErrors);
    }

    [Fact]
    public void RealTxd_DecodesSomeTextures()
    {
        var dff = FindLocalFile();
        var path = dff?.Replace(".dff", ".txd", StringComparison.OrdinalIgnoreCase);
        if (path is null || !File.Exists(path))
        {
            return; // Real SA sample not present; skipping.
        }

        var report = new Report();
        var textures = new TxdReader().Read(path, report);
        Assert.NotEmpty(textures);
        Assert.All(textures, t => Assert.Equal(t.Width * t.Height * 4, t.Pixels.Length));
    }
}
