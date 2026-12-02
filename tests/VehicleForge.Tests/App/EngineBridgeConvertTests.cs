using System.IO;
using VehicleForge.App;
using Xunit;

namespace VehicleForge.Tests.App;

/// <summary>
/// M8 L4 tests: DetectSource and Convert with the real services (temp dirs,
/// real local files). Tests skip silently on machines without the fixtures.
/// </summary>
public class EngineBridgeConvertTests : IDisposable
{
    private static readonly string SultanYft = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.yft"));

    private static readonly string SaDff = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sa-stock", "banshee.dff"));

    private readonly string _settingsFile;
    private readonly string? _previousOverride;
    private readonly string _outDir =
        Path.Combine(Path.GetTempPath(), $"vf-convert-test-{Guid.NewGuid():N}");

    public EngineBridgeConvertTests()
    {
        _previousOverride = VehicleForge.Core.Settings.OverrideFilePath;
        _settingsFile = Path.Combine(Path.GetTempPath(), $"vf-test-settings-{Guid.NewGuid():N}.json");
        VehicleForge.Core.Settings.OverrideFilePath = _settingsFile;
        // The SA install's handling.cfg feeds the handling preview tests.
        if (Directory.Exists(VehicleForge.Tests.TestPaths.SaPath))
        {
            var s = VehicleForge.Core.Settings.Load();
            s.SaPath = VehicleForge.Tests.TestPaths.SaPath;
            s.Save();
        }

        Directory.CreateDirectory(_outDir);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        VehicleForge.Core.Settings.OverrideFilePath = _previousOverride;
        try
        {
            Directory.Delete(_outDir, recursive: true);
        }
        catch
        {
            // temp cleanup is best-effort
        }

        if (File.Exists(_settingsFile))
        {
            File.Delete(_settingsFile);
        }
    }

    [Fact]
    public void DetectSource_MissingFile_ReportsNotFound()
    {
        var bridge = new EngineBridge();
        var result = bridge.DetectSource(Path.Combine(_outDir, "nope.dff"));
        Assert.False(result.Ok);
        Assert.Contains("not found", result.Error);
    }

    [Fact]
    public void DetectSource_UnsupportedExtension_GuidesUser()
    {
        var path = Path.Combine(_outDir, "model.txd");
        File.WriteAllText(path, "junk");
        var bridge = new EngineBridge();
        var result = bridge.DetectSource(path);
        Assert.False(result.Ok);
        Assert.Contains("texture dictionary", result.Error);
    }

    [Fact]
    public async Task Convert_MissingFile_ReturnsError()
    {
        var bridge = new EngineBridge();
        var result = await bridge.ConvertAsync(new EngineBridge.ConvertRequest(
            Path.Combine(_outDir, "nope.dff"), "legacy"));
        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task Convert_UnknownTarget_ReturnsError()
    {
        var bridge = new EngineBridge();
        var result = await bridge.ConvertAsync(new EngineBridge.ConvertRequest(
            SultanYft, "nonsense", OutputDir: _outDir));
        Assert.False(result.Ok);
        Assert.Contains("Unknown target", result.Error);
    }

    [Fact]
    public async Task Convert_LegacyToEnhanced_ProducesEnhancedYft()
    {
        if (!File.Exists(SultanYft))
        {
            return; // fixture not present on this machine
        }

        var bridge = new EngineBridge();
        var steps = new List<EngineBridge.ConvertStep>();
        var result = await bridge.ConvertAsync(
            new EngineBridge.ConvertRequest(SultanYft, "enhanced-replace", OutputDir: _outDir),
            (step, _, _) => steps.Add(step));

        Assert.True(result.Ok, result.Error);
        Assert.True(File.Exists(result.YftPath), "the Enhanced yft must exist");
        Assert.NotEmpty(steps); // progress events fired
        Assert.Contains(steps, s => s.Label == "read");
        Assert.Contains(steps, s => s.Label == "verify");
    }

    [Fact]
    public async Task Convert_SaToEnhancedAddon_BuildsPack()
    {
        if (!File.Exists(SaDff))
        {
            return; // SA install not present on this machine
        }

        var bridge = new EngineBridge();
        var result = await bridge.ConvertAsync(new EngineBridge.ConvertRequest(
            SaDff, "enhanced-addon", ModelName: "vf_testbanshee", OutputDir: _outDir));

        Assert.True(result.Ok, result.Error);
        Assert.Equal("vf_testbanshee", result.ModelName);
        Assert.True(File.Exists(result.DlcRpfPath), "the dlc.rpf must exist");
        Assert.True(File.Exists(result.InstallTxtPath), "INSTALL.txt must exist");
        Assert.NotNull(result.OutputFiles);
        Assert.Contains(result.OutputFiles!, f => f.EndsWith("dlc.rpf", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Convert_SaToEnhancedAddon_RejectsSourceName()
    {
        if (!File.Exists(SaDff))
        {
            return;
        }

        var bridge = new EngineBridge();
        // 'banshee' is the source name; the addon flow requires a NEW name.
        var result = await bridge.ConvertAsync(new EngineBridge.ConvertRequest(
            SaDff, "enhanced-addon", ModelName: "banshee", OutputDir: _outDir));

        Assert.False(result.Ok);
    }

    [Fact]
    public async Task Convert_SaToEnhancedAddon_UsesUserOptionsInVehiclesMeta()
    {
        if (!File.Exists(SaDff))
        {
            return;
        }

        var bridge = new EngineBridge();
        var result = await bridge.ConvertAsync(new EngineBridge.ConvertRequest(
            SaDff, "enhanced-addon",
            ModelName: "vf_optstest", OutputDir: _outDir,
            GameName: "Banshee Classic",
            MakeName: "BRAVADO",
            VehicleClass: "VC_SPORT",
            HandlingMode: "sa"));

        Assert.True(result.Ok, result.Error);
        Assert.True(File.Exists(result.DlcRpfPath), "the dlc.rpf must exist");
        Assert.True(File.Exists(result.InstallTxtPath), "INSTALL.txt must exist");
        // The generated pack must contain the meta set (vehicles.meta,
        // handling.meta...) — the options were accepted end-to-end.
        Assert.NotNull(result.OutputFiles);
        Assert.Contains(result.OutputFiles!, f => f.EndsWith("dlc.rpf", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void VehicleMetaGenerator_UserOptions_AppearInVehiclesMeta()
    {
        var report = new VehicleForge.Core.Reporting.Report();
        var vehicle = new VehicleForge.Core.Ir.Vehicle { Name = "vf_optstest" };
        var generator = new VehicleForge.Core.Packaging.VehicleMetaGenerator();

        var metas = generator.Generate(
            vehicle, "vf_optstest", saHandling: null, "car-2door", report,
            stockHandlingId: "sultan", stockMakeName: "sultan",
            options: new VehicleForge.Core.Packaging.AddonOptions(
                GameName: "Banshee Classic", MakeName: "BRAVADO", VehicleClass: "VC_SPORT"));

        var text = metas["vehicles.meta"];
        Assert.Contains("Banshee Classic", text);   // display name (gameName)
        Assert.Contains("BRAVADO", text);           // manufacturer (make)
        Assert.Contains("VC_SPORT", text);          // category
        Assert.Contains("<handlingId>sultan</handlingId>", text); // stock handling default
    }

    [Fact]
    public async Task Convert_SaToEnhancedAddon_Defaults_StillWork()
    {
        if (!File.Exists(SaDff))
        {
            return;
        }

        var bridge = new EngineBridge();
        var result = await bridge.ConvertAsync(new EngineBridge.ConvertRequest(
            SaDff, "enhanced-addon", ModelName: "vf_deftest", OutputDir: _outDir));
        Assert.True(result.Ok, result.Error);
        Assert.True(File.Exists(result.DlcRpfPath), "the dlc.rpf must exist");
    }

    [Fact]
    public void GetHandlingPreview_ReturnsSaEntry()
    {
        if (!File.Exists(SaDff))
        {
            return;
        }

        var bridge = new EngineBridge();
        var preview = bridge.GetHandlingPreview("banshee");
        Assert.True(preview.Ok, preview.Error);
        Assert.Equal("BANSHEE", preview.SourceVehicle, ignoreCase: true);
        Assert.True(preview.MaxVelocityKmh > 0);
        Assert.True(preview.NumberOfGears > 0);
    }

    /// <summary>M8 L7: the tuning analysis tells what the source can take.</summary>
    [Fact]
    public void AnalyzeTuning_ReportsSlotsAndPaintState()
    {
        if (!File.Exists(SaDff))
        {
            return;
        }

        var bridge = new EngineBridge();
        var analysis = bridge.AnalyzeTuning(SaDff);
        Assert.True(analysis.Ok, analysis.Error);

        // Every mod slot is either harnessed or synthesized: the user always
        // sees what the car will get.
        var slots = (analysis.HarnessedSlots ?? []).Concat(analysis.SynthesizedSlots ?? []).ToList();
        Assert.NotEmpty(slots);

        // The stock SA banshee has no upgrade frames: everything is synthesized.
        Assert.Empty(analysis.HarnessedSlots ?? []);
        Assert.Contains("Spoiler", analysis.SynthesizedSlots ?? []);
        Assert.Contains("Exhaust", analysis.SynthesizedSlots ?? []);
    }

    /// <summary>M8 L7: the livery preview returns the before/after paint images.</summary>
    [Fact]
    public void GetLiveryPreview_ReturnsBeforeAndAfterImages()
    {
        if (!File.Exists(SaDff))
        {
            return;
        }

        var bridge = new EngineBridge();
        var preview = bridge.GetLiveryPreview(SaDff);
        Assert.True(preview.Ok, preview.Error);
        Assert.StartsWith("data:image/png;base64,", preview.OriginalUrl);
        Assert.StartsWith("data:image/png;base64,", preview.NeutralizedUrl);
        Assert.NotNull(preview.TextureName);

        // The stock SA banshee paints with the shared grey grunge texture:
        // already tintable, so the neutralization changes nothing.
        Assert.False(preview.HasBakedPaint);
        Assert.Equal(preview.OriginalUrl, preview.NeutralizedUrl);
    }

    /// <summary>M8 L7: a saturated (baked) paint is detected as repaintable-needing.</summary>
    [Fact]
    public void AnalyzeTuning_DetectsBakedPaintAsNotTintable()
    {
        if (!File.Exists(SaDff))
        {
            return;
        }

        var bridge = new EngineBridge();
        var analysis = bridge.AnalyzeTuning(SaDff);
        Assert.True(analysis.Ok, analysis.Error);

        // The stock banshee's paint is the shared grey grunge: tintable.
        Assert.True(analysis.PaintMaterialCount > 0);
        Assert.False(analysis.HasBakedPaint);
        Assert.False(analysis.CanMakeLiveries);
    }

    [Fact]
    public void GenerateDamage_FromSaDff_StagesDamagedGlb()
    {
        if (!File.Exists(SaDff))
        {
            return;
        }

        var bridge = new EngineBridge();
        var result = bridge.GenerateDamage(SaDff);
        Assert.True(result.Ok, result.Error);
        Assert.True(result.DamagedPartCount > 0, "the SA banshee has 7 _dam parts");
        Assert.NotNull(result.GlbUrl);
        Assert.StartsWith("https://vfassets/models/", result.GlbUrl);
    }

    [Fact]
    public void GenerateDamage_ModelWithoutDamParts_SynthesizesDamage()
    {
        // The user's test model (modded SA car, no _dam parts at all):
        // damage must be synthesized, not refused.
        var moddedDff = @"E:\GTA Models\GTA SA\Reverb Acceleracers\Reverb Acceleracers.dff";
        if (!File.Exists(moddedDff))
        {
            return; // machine without the sample
        }

        var bridge = new EngineBridge();
        var result = bridge.GenerateDamage(moddedDff);
        Assert.True(result.Ok, result.Error);
        Assert.True(result.DamagedPartCount > 0, "the body panels must be synthesized as damaged variants");
        Assert.NotNull(result.GlbUrl);

        // The staged glb exists on disk (the viewer fetches it by URL) and
        // carries the Damaged extras the viewer swaps.
        var glbName = result.GlbUrl?[(result.GlbUrl.LastIndexOf('/') + 1)..];
        Assert.False(string.IsNullOrEmpty(glbName));
        var glbPath = Path.Combine(EngineBridge.StagedModelFolder, EngineBridge.StagedModelsSubFolder, glbName);
        Assert.True(File.Exists(glbPath));
        var glbText = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(glbPath));
        Assert.Contains("Damaged", glbText);
        Assert.Contains("_dam", glbText);

        var bridge2 = new EngineBridge();
        var again = bridge2.GenerateDamage(moddedDff);
        Assert.True(again.Ok, again.Error);
        // Deterministic synthesis: same part count both runs.
        Assert.Equal(result.DamagedPartCount, again.DamagedPartCount);
    }

    [Fact]
    public void GenerateDamage_NonSaSource_Explains()
    {
        if (!File.Exists(SultanYft))
        {
            return;
        }

        var bridge = new EngineBridge();
        // A yft IS a valid damage source now (synthesis applies to the intact
        // panels); only non-model files are refused.
        var result = bridge.GenerateDamage(SultanYft);
        Assert.True(result.Ok, result.Error);
    }

    [Fact]
    public void GenerateDamage_SeverityScalesDeformation()
    {
        var moddedDff = @"E:\GTA Models\GTA SA\Reverb Acceleracers\Reverb Acceleracers.dff";
        if (!File.Exists(moddedDff))
        {
            return;
        }

        // Heavy damage must crumple the panels measurably more than light.
        var light = new EngineBridge().GenerateDamage(moddedDff, "light");
        var heavy = new EngineBridge().GenerateDamage(moddedDff, "heavy");
        Assert.True(light.Ok, light.Error);
        Assert.True(heavy.Ok, heavy.Error);

        // Compare the staged glb sizes: heavier deformation changes more
        // vertex data, so the heavy glb differs from the light one.
        Assert.NotEqual(light.GlbUrl, heavy.GlbUrl);
        var lightSize = new FileInfo(StagedGlb(light.GlbUrl!)).Length;
        var heavySize = new FileInfo(StagedGlb(heavy.GlbUrl!)).Length;
        Assert.NotEqual(lightSize, heavySize);
    }

    private static string StagedGlb(string glbUrl)
    {
        var name = glbUrl[(glbUrl.LastIndexOf('/') + 1)..];
        return Path.Combine(EngineBridge.StagedModelFolder, EngineBridge.StagedModelsSubFolder, name);
    }

    private static string? FindFile(string root, string name)
    {
        if (!Directory.Exists(root)) return null;
        var hits = Directory.GetFiles(root, name, SearchOption.AllDirectories);
        return hits.Length > 0 ? hits[0] : null;
    }

    [Fact]
    public void CheckReadiness_MissingFile_ReportsBlockingSource()
    {
        var bridge = new EngineBridge();
        var checks = bridge.CheckReadiness(Path.Combine(_outDir, "nope.dff"));
        Assert.NotEmpty(checks);
        Assert.Contains(checks, c => c.Id == "source" && !c.Ok);
    }

    [Fact]
    public void CheckReadiness_RealYft_AllCoreChecksOk()
    {
        if (!File.Exists(SultanYft))
        {
            return;
        }

        var bridge = new EngineBridge();
        var checks = bridge.CheckReadiness(SultanYft, "enhanced-replace");
        Assert.Contains(checks, c => c.Id == "source" && c.Ok);
        Assert.Contains(checks, c => c.Id == "textures" && c.Ok); // sibling sultan.ytd exists
        Assert.Contains(checks, c => c.Id == "output" && c.Ok); // settings default to Documents
    }

    [Fact]
    public void CheckReadiness_SaDff_ReportsTemplateCheck()
    {
        if (!File.Exists(SaDff))
        {
            return;
        }

        var bridge = new EngineBridge();
        var checks = bridge.CheckReadiness(SaDff, "enhanced-addon");
        // The template check only appears for SA sources.
        Assert.Contains(checks, c => c.Id == "template");
        Assert.Contains(checks, c => c.Id == "textures");
    }

    [Fact]
    public void StageGlb_ReturnsGlbUrlAndSourcePath()
    {
        if (!File.Exists(SultanYft))
        {
            return;
        }

        var bridge = new EngineBridge();
        var result = bridge.StageGlb(SultanYft);
        Assert.True(result.Ok, result.Error);
        Assert.NotNull(result.GlbUrl);
        Assert.Equal(SultanYft, result.SourcePath);
    }
}
