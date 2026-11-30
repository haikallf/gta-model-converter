using VehicleForge.Core;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rage;
using Xunit;

namespace VehicleForge.Tests.Rage;

/// <summary>
/// Tests for the Legacy -> Enhanced conversion (M4). They use the stock
/// sultan.yft from the M0 spike when it is present, and skip otherwise.
/// </summary>
public class EnhancedConversionTests
{
    private static readonly string SultanYft = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.yft"));

    private static readonly string SultanYtd = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.ytd"));

    private static bool Available => File.Exists(SultanYft) && EnhancedConverter.IsAvailable;

    [Fact]
    public void ConverterIsAvailable_WithGen9CapableBuild()
    {
        if (!File.Exists(SultanYft))
        {
            return; // local sample absent; skipping.
        }

        // The conversion needs a CodeWalker build with Gen9 support.
        Assert.True(EnhancedConverter.IsAvailable,
            "the local CodeWalker build must have Gen9 support for the Enhanced conversion");
    }

    [Fact]
    public void ConvertsLegacyToEnhanced_WithMatchingStructure()
    {
        if (!Available)
        {
            return; // local sample or Gen9 build absent; skipping.
        }

        var report = new Report();
        var outDir = Path.Combine(Path.GetTempPath(), "vehicleforge-enh-test");
        if (Directory.Exists(outDir))
        {
            Directory.Delete(outDir, recursive: true);
        }

        var result = new EnhancedConversionService().Convert(SultanYft, outDir, report);

        Assert.True(File.Exists(result.YftPath));
        Assert.Equal(171, result.EnhancedYftVersion);
        Assert.True(result.Comparison.IsClean,
            "structure differences: " + string.Join("; ", result.Comparison.Failures));

        // The converted file must be an RSC7 resource in the Enhanced version.
        var bytes = File.ReadAllBytes(result.YftPath);
        Assert.Equal("RSC7", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal(171, BitConverter.ToInt32(bytes, 4));

        // The converted YTD (when present) must be version 5.
        if (result.YtdPath is not null)
        {
            var ytdBytes = File.ReadAllBytes(result.YtdPath);
            Assert.Equal("RSC7", System.Text.Encoding.ASCII.GetString(ytdBytes, 0, 4));
            Assert.Equal(5, BitConverter.ToInt32(ytdBytes, 4));
        }

        Directory.Delete(outDir, recursive: true);
    }

    [Fact]
    public void ConvertedVehicle_ReadsBackIntoIr()
    {
        if (!Available)
        {
            return;
        }

        var report = new Report();
        var outDir = Path.Combine(Path.GetTempPath(), "vehicleforge-enh-test2");
        if (Directory.Exists(outDir))
        {
            Directory.Delete(outDir, recursive: true);
        }

        var result = new EnhancedConversionService().Convert(SultanYft, outDir, report);

        var vehicle = new YftReader().Read(result.YftPath, new ReadOptions(), report);
        Assert.Equal(80, vehicle.Skeleton.Count);
        Assert.True(vehicle.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count)) > 10000);

        // The IR must remember that this is an Enhanced file.
        var extras = Assert.IsType<RageExtras>(vehicle.Extras["rage"]);
        Assert.True(extras.IsEnhanced);
        Assert.Equal(171, extras.ResourceVersion);

        Directory.Delete(outDir, recursive: true);
    }

    [Fact]
    public void ShaderRemapTable_CoversTheStockVehicleShaders()
    {
        if (!File.Exists(SultanYft))
        {
            return;
        }

        var report = new Report();
        var table = ShaderRemapTable.Load(report);

        // Every shader of the stock sultan must have an Enhanced mapping,
        // otherwise the conversion drops it silently.
        var vehicle = new YftReader().Read(SultanYft, new ReadOptions(), report);
        var shaders = vehicle.Materials
            .Select(m => m.Name.Split('#')[0])
            .Where(n => !n.StartsWith("shader_", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var unmapped = table.FindUnmapped(shaders);
        Assert.Empty(unmapped);
    }
}

public class AddonTemplateTests
{
    [Fact]
    public void ContentXml_ReferencesEveryMetaAndBothRpfs()
    {
        var metas = new[] { "vehicles.meta", "handling.meta", "carcols.meta", "contentunlocks.meta" };
        var xml = AddonTemplate.BuildContentXml("vf_test", metas);

        Assert.Contains("dlc_vf_test:/common/data/vehicles.meta", xml, StringComparison.Ordinal);
        Assert.Contains("dlc_vf_test:/common/data/handling.meta", xml, StringComparison.Ordinal);
        Assert.Contains("dlc_vf_test:/%PLATFORM%/levels/gta5/vehicles.rpf", xml, StringComparison.Ordinal);
        Assert.Contains("dlc_vf_test:/%PLATFORM%/levels/gta5/mods.rpf", xml, StringComparison.Ordinal);
        Assert.Contains("vf_test_AUTOGEN", xml, StringComparison.Ordinal);
        Assert.Contains("vf_test_UNLOCKS_AUTOGEN", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void Setup2Xml_HasTheStartupChangeSetGroup()
    {
        var xml = AddonTemplate.BuildSetup2Xml("vf_test");

        Assert.Contains("<deviceName>dlc_vf_test</deviceName>", xml, StringComparison.Ordinal);
        Assert.Contains("<nameHash>vf_test</nameHash>", xml, StringComparison.Ordinal);
        Assert.Contains("GROUP_STARTUP", xml, StringComparison.Ordinal);
        Assert.Contains("vf_test_AUTOGEN", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void DlcListRegistration_AddsTheItemAndKeepsABackup()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"vf-dlclist-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var listPath = Path.Combine(dir, "dlclist.xml");
        File.WriteAllText(listPath, "<SMandatoryPacksData><Paths>\n  <Item>dlcpacks:/other/</Item>\n</Paths></SMandatoryPacksData>");

        try
        {
            var report = new Report();
            var added = EnhancedAddonPacker.RegisterInDlcList(listPath, "vf_test", report);

            Assert.True(added);
            var text = File.ReadAllText(listPath);
            Assert.Contains("<Item>dlcpacks:/vf_test/</Item>", text, StringComparison.Ordinal);
            Assert.Contains("<Item>dlcpacks:/other/</Item>", text, StringComparison.Ordinal);
            Assert.True(File.Exists(listPath + ".bak"), "the original list must be backed up");

            // Registering twice must not duplicate the entry.
            var second = EnhancedAddonPacker.RegisterInDlcList(listPath, "vf_test", report);
            Assert.False(second);
            Assert.Single(
                File.ReadAllLines(listPath).Where(l => l.Contains("dlcpacks:/vf_test/", StringComparison.Ordinal)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
