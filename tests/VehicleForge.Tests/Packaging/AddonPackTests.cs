using VehicleForge.Core.Ir;
using VehicleForge.Core.Packaging;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rage;
using Xunit;

namespace VehicleForge.Tests.Packaging;

/// <summary>
/// End-to-end addon test (milestone task 9): templates -> metas ->
/// MetaValidator -> content.xml/setup2.xml -> EnhancedAddonPacker -> the
/// dlc.rpf re-opens and the metas round-trip. Requires the local CodeWalker
/// reference (skips silently without it).
/// </summary>
public class AddonPackTests
{
    private static string RepoRoot => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private static string TemplatesDir => Path.Combine(RepoRoot, "data", "templates");

    private static bool TemplatesAvailable => Directory.Exists(TemplatesDir)
        && File.Exists(Path.Combine(TemplatesDir, "vehicles.meta"));

    [Fact]
    public void EndToEnd_MetasGenerateValidateAndPack()
    {
        if (!TemplatesAvailable)
        {
            return; // templates absent; skipping.
        }

        var report = new Report();

        // 1. Generate the metas for a synthetic 2-door add-on.
        var vehicle = new Vehicle { Name = "vf_addon_test", Kind = VehicleKind.Car };
        var generator = new VehicleMetaGenerator(TemplatesDir);
        var metas = generator.Generate(vehicle, "vf_addon_test", null, "car-2door", report);

        // 2. They validate (name references, placeholders, well-formedness).
        Assert.True(MetaValidator.Validate(metas, "vf_addon_test", report));

        // 3. Pack them with a minimal vehicle file into a dlc.rpf.
        var outDir = Path.Combine(Path.GetTempPath(), "vehicleforge-addon-pack-test");
        if (Directory.Exists(outDir))
        {
            Directory.Delete(outDir, recursive: true);
        }

        var metaBytes = metas.ToDictionary(
            kv => kv.Key,
            kv => System.Text.Encoding.UTF8.GetBytes(kv.Value),
            StringComparer.OrdinalIgnoreCase);
        var contentXml = System.Text.Encoding.UTF8.GetBytes(AddonTemplate.BuildContentXml("vf_addon_test", metaBytes.Keys));
        var setup2Xml = System.Text.Encoding.UTF8.GetBytes(AddonTemplate.BuildSetup2Xml("vf_addon_test"));

        var vehicleFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            // A stand-in "vehicle file": the packer stores bytes verbatim.
            ["vf_addon_test.yft"] = new byte[] { 1, 2, 3, 4 },
        };

        var packer = new EnhancedAddonPacker(metaBytes, contentXml, setup2Xml);
        var dlcPath = Path.Combine(outDir, "vf_addon_test", "dlc.rpf");
        var result = packer.Pack(dlcPath, "vf_addon_test", "vf_addon_test", vehicleFiles, report);

        // 4. The pack exists, lists every meta and the vehicle file + the
        //    mandatory empty mods.rpf, and the verification scan passed
        //    (a scan failure throws inside Pack).
        Assert.True(File.Exists(dlcPath));
        Assert.Contains("common\\data\\vehicles.meta", result.Contents);
        Assert.Contains("common\\data\\handling.meta", result.Contents);
        Assert.Contains(result.Contents, c => c.Contains("vehicles.rpf\\vf_addon_test.yft", StringComparison.Ordinal));
        Assert.Contains("x64\\levels\\gta5\\mods.rpf", result.Contents);
        Assert.False(report.HasErrors);

        // 5. INSTALL.txt has the exact paths and the removal steps (task 6/8).
        var guide = InstallGuide.Build("vf_addon_test", "vf_addon_test", @"D:\Games", result.Contents);
        Assert.Contains("onigiri\\dlcpacks\\vf_addon_test", guide);
        Assert.Contains("No stock vehicle is replaced", guide);

        Directory.Delete(outDir, recursive: true);
    }

    /// <summary>Collision-free guarantee (task 8): the pack layout never overlaps a stock path.</summary>
    [Fact]
    public void PackContents_NeverTouchStockPaths()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var report = new Report();
        var vehicle = new Vehicle { Name = "vf_addon_test", Kind = VehicleKind.Car };
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(vehicle, "vf_addon_test", null, "car-2door", report);

        var metaBytes = metas.ToDictionary(
            kv => kv.Key,
            kv => System.Text.Encoding.UTF8.GetBytes(kv.Value),
            StringComparer.OrdinalIgnoreCase);
        var contentXml = System.Text.Encoding.UTF8.GetBytes(AddonTemplate.BuildContentXml("vf_addon_test", metaBytes.Keys));

        // content.xml references only pack-internal paths (dlc_<pack>:/ device),
        // never an absolute or stock-relative path.
        var text = System.Text.Encoding.UTF8.GetString(contentXml);
        Assert.DoesNotContain("dlcpacks:/", text.Replace("dlcpacks:/vf_addon_test/", string.Empty, StringComparison.Ordinal));
        Assert.DoesNotContain("..", text);
        Assert.Contains("dlc_vf_addon_test:/common/data/vehicles.meta", text);

        // setup2.xml names the same device.
        var setup2 = AddonTemplate.BuildSetup2Xml("vf_addon_test");
        Assert.Contains("<deviceName>dlc_vf_addon_test</deviceName>", setup2);
    }
}
