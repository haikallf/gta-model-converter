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

        // The user's settings drive the feature flags (interior, damage): the
        // defaults are read from the settings file, so a feature can be turned
        // off without a code change.
        var settings = Settings.Load();
        var context = new TransformContext { Settings = settings, OutputName = outputName };

        var log = new List<string>();
        foreach (var step in BuildSteps(profile, frameMap, settings))
        {
            step.Apply(vehicle, context, report);
            log.Add(step.Name);
        }

        // 3. Write the Legacy vehicle.
        var writer = new SaToLegacyWriter(templateYftPath)
        {
            // M7: the damage slots are off by default (settings "damage"):
            // the fragment has no native per-part damage slot, so a filled
            // damage drawable renders unconditionally (visible chunk in-game).
            WriteDamage = !string.Equals(settings.Damage, "off", StringComparison.OrdinalIgnoreCase),
        };
        var result = writer.Write(vehicle, outputDirectory, report, outputName);

        // 4. Quality report (M7 task 8): generated vs converted summary + a
        //    thumbnail (the first paint diffuse scaled to 256x256 PNG).
        var qualityPath = Path.Combine(outputDirectory, (outputName ?? vehicle.Name) + "-quality.md");
        try
        {
            var summary = VehicleForge.Core.Reporting.QualityReport.Collect(vehicle);
            File.WriteAllText(qualityPath, QualityReport.WriteMarkdown(summary, report));
            var thumbnailPath = WriteThumbnail(vehicle, Path.Combine(outputDirectory, (outputName ?? vehicle.Name) + "-thumb.png"));
            if (thumbnailPath is not null)
            {
                report.Info("VF-QRP-303", $"Preview thumbnail written to '{thumbnailPath}'.", thumbnailPath);
            }

            report.Info("VF-QRP-301", $"Quality report written to '{qualityPath}'.", qualityPath);
        }
        catch (Exception ex)
        {
            report.Warn("VF-QRP-302", $"The quality report could not be written: {ex.Message}");
        }

        return new Result(result.YftPath, result.YtdPath, result.BoneCount, result.TriangleCount, result.TextureCount, log);
    }

    /// <summary>The ordered M5/M7/M8 transform pipeline (each step individually testable).</summary>
    public static ITransformStep[] BuildSteps(VehicleProfile profile, FrameMapTable frameMap) =>
    [
        new PartClassifyStep(frameMap),
        new RigBuildStep(profile, frameMap),
        new InteriorTemplateStep(), // M7 task 6: placeholder interior when the SA source has none
        new MaterialMapStep(),
        new GlassSeparationStep(), // M7 task 4: glass separation + report
        new TextureConvertStep(),
        new NormalSpecularStep(), // M7 task 2: generated normal/specular maps
        new PaintAsLiveryStep(), // M8: baked paint -> repaintable liveries
        new ModPartsStep(), // M8: upgrade geometry -> mod-shop parts
        new CollisionBuildStep(profile),
        new ScaleCheckStep(profile),
    ];

    /// <summary>The steps above gated by the user's settings (off features are skipped).</summary>
    public static ITransformStep[] BuildSteps(VehicleProfile profile, FrameMapTable frameMap, Settings settings) =>
        BuildSteps(profile, frameMap)
            .Where(step => step.Name switch
            {
                "PaintAsLivery" => !IsOff(settings.Liveries),
                "ModParts" => !IsOff(settings.Tuning),
                _ => true,
            })
            .ToArray();

    private static bool IsOff(string value) =>
        string.Equals(value, "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A quick thumbnail: the first paint-role diffuse scaled to 256×256 (nearest
    /// neighbour), PNG-encoded. Null when the vehicle has no usable diffuse.
    /// </summary>
    private static string? WriteThumbnail(Vehicle vehicle, string path)
    {
        var texture = vehicle.Materials
            .FirstOrDefault(m => m.Role is MaterialRole.PaintPrimary or MaterialRole.PaintSecondary)
            ?.Textures.Diffuse is { Length: > 0 } paintName
            ? vehicle.Textures.FirstOrDefault(t => string.Equals(t.Name, paintName, StringComparison.OrdinalIgnoreCase))
            : vehicle.Textures.FirstOrDefault(t => !t.IsGenerated);

        if (texture is null)
        {
            return null;
        }

        const int size = 256;
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var sx = (int)(x * (texture.Width / (float)size));
                var sy = (int)(y * (texture.Height / (float)size));
                sx = Math.Clamp(sx, 0, texture.Width - 1);
                sy = Math.Clamp(sy, 0, texture.Height - 1);
                var src = (sy * texture.Width + sx) * 4;
                var dst = (y * size + x) * 4;
                pixels[dst] = texture.Pixels[src];
                pixels[dst + 1] = texture.Pixels[src + 1];
                pixels[dst + 2] = texture.Pixels[src + 2];
                pixels[dst + 3] = 255;
            }
        }

        File.WriteAllBytes(path, VehicleForge.Preview.PngEncoder.EncodeRgba(size, size, pixels));
        return path;
    }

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
