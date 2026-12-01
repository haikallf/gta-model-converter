#if RAGE_SUPPORT
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Transforms;
using VehicleForge.Formats.Rw.Dff;
using VehicleForge.Formats.Rw.Txd;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// M5 service: SA DFF/TXD → V Legacy .yft/.ytd, via the transform pipeline
/// (PartClassify, RigBuild, MaterialMap, TextureConvert, CollisionBuild,
/// ScaleCheck) and the template-merge SaToLegacyWriter.
/// </summary>
public sealed class SaToLegacyConversionService
{
    public sealed record Result(string YftPath, string? YtdPath, int BoneCount, int TriangleCount, int TextureCount, IReadOnlyList<string> TransformLog);

    public Result Convert(
        string dffPath,
        string outputDirectory,
        string templateYftPath,
        string? profileName,
        string? overridesPath,
        Report report,
        string? outputName = null,
        bool verbose = false)
    {
        ArgumentNullException.ThrowIfNull(dffPath);
        ArgumentNullException.ThrowIfNull(outputDirectory);
        ArgumentNullException.ThrowIfNull(report);

        if (!File.Exists(dffPath))
        {
            throw new FileNotFoundException($"Input file not found: '{dffPath}'");
        }

        // 1. Read the SA vehicle (DFF + sibling TXD + the shared vehicle.txd and
        //    wheels.txd when present: stock cars reference vehicletyres128 and the
        //    generic textures from those dictionaries, not their own .txd).
        var vehicle = new DffReader().Read(dffPath, new ReadOptions { Verbose = verbose }, report);
        AttachTextures(vehicle, dffPath, report);

        // 2. Transform pipeline (task order from the milestone file).
        var profile = VehicleProfile.Load(profileName, report);
        var frameMap = FrameMapTable.Load(overridesPath, report);
        var context = new TransformContext { Settings = new Settings() };

        var log = new List<string>();
        foreach (var step in BuildSteps(profile, frameMap))
        {
            step.Apply(vehicle, context, report);
            log.Add(step.Name);
        }

        // 3. Write the Legacy vehicle.
        var writer = new SaToLegacyWriter(templateYftPath);
        var result = writer.Write(vehicle, outputDirectory, report, outputName);

        return new Result(result.YftPath, result.YtdPath, result.BoneCount, result.TriangleCount, result.TextureCount, log);
    }

    /// <summary>The ordered M5/M7 transform pipeline (each step individually testable).</summary>
    public static ITransformStep[] BuildSteps(VehicleProfile profile, FrameMapTable frameMap) =>
    [
        new PartClassifyStep(frameMap),
        new RigBuildStep(profile, frameMap),
        new InteriorTemplateStep(), // M7 task 6: placeholder interior when the SA source has none
        new MaterialMapStep(),
        new GlassSeparationStep(), // M7 task 4: glass separation + report
        new TextureConvertStep(),
        new NormalSpecularStep(), // M7 task 2: generated normal/specular maps
        new CollisionBuildStep(profile),
        new ScaleCheckStep(profile),
    ];

    private static void AttachTextures(Vehicle vehicle, string dffPath, Report report)
    {
        var txdPath = Path.ChangeExtension(dffPath, ".txd");
        var dir = Path.GetDirectoryName(dffPath) ?? ".";
        var reader = new TxdReader();
        var loaded = 0;

        // The vehicle's own dictionary first, then the shared ones stock SA cars
        // reference by name (models\generic\vehicle.txd and wheels.txd).
        foreach (var path in new[] { txdPath, Path.Combine(dir, "vehicle.txd"), Path.Combine(dir, "wheels.txd") })
        {
            if (File.Exists(path))
            {
                var textures = reader.Read(path, report);
                foreach (var texture in textures)
                {
                    // Duplicate names (wheels.txd and vehicle.txd overlap) keep the
                    // first load, like the game does.
                    if (vehicle.Textures.Any(t => string.Equals(t.Name, texture.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    vehicle.AddTexture(texture);
                }

                loaded += textures.Count;
                report.Info("VF-SAW-320", $"Loaded {textures.Count} textures from '{path}'.");
            }
        }

        if (loaded == 0)
        {
            report.Warn("VF-SAW-321", $"No textures found ('{txdPath}'); the output will render untextured.", dffPath);
        }
    }
}
#else
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

public sealed class SaToLegacyConversionService
{
    public object Convert(string dffPath, string outputDirectory, string templateYftPath, string? profileName, string? overridesPath, Report report, string? outputName = null, bool verbose = false)
    {
        report.Error("VF-SAW-210", "This build has no CodeWalker reference (SA to Legacy conversion is unavailable).");
        throw new NotSupportedException("SA to Legacy conversion requires the local CodeWalker.Core reference.");
    }
}
#endif
