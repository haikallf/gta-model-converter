using System.IO;
using VehicleForge.Core;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rw;
using VehicleForge.Formats.Rw.Dff;
using VehicleForge.Formats.Rw.Txd;
using VehicleForge.Preview;

namespace VehicleForge.App;

/// <summary>
/// Conversion side of the bridge (M8 L4). Wraps the same services the CLI
/// drives — no new conversion logic. Progress is streamed through a callback
/// the host marshals into PostJson events; the web layer only renders.
/// </summary>
public sealed partial class EngineBridge
{
    /// <summary>Source format detected from extension + content sniff.</summary>
    public enum SourceFormat
    {
        Unknown,
        SaDff,
        LegacyYft,
        EnhancedYft,
    }

    /// <summary>What the Convert page shows after a file is picked/dropped.</summary>
    public sealed record DetectResult(
        bool Ok,
        string? Error = null,
        string? Format = null,
        string? FormatLabel = null,
        string? VehicleName = null,
        int PartCount = 0,
        int TextureCount = 0,
        int BoneCount = 0,
        string? TemplateProfile = null);

    /// <summary>One pipeline step in the progress UI (L2).</summary>
    public sealed record ConvertStep(string Label, string? Detail = null);

    /// <summary>A conversion request from the Convert page.</summary>
    public sealed record ConvertRequest(
        string InputPath,
        /// <summary>enhanced-addon | enhanced-replace | legacy | preview</summary>
        string Target,
        string? ModelName = null,
        string? OutputDir = null,
        string? Profile = null,
        // --- Add-on options (M8 flow: user-customizable identity) ---
        /// <summary>Display name shown in-game (vehicles.meta gameName).</summary>
        string? GameName = null,
        /// <summary>Manufacturer (vehicles.meta vehicleMakeName).</summary>
        string? MakeName = null,
        /// <summary>Category (vehicles.meta vehicleClass, e.g. VC_SPORT).</summary>
        string? VehicleClass = null,
        /// <summary>Handling source: "stock" (template) or "sa" (convert the SA entry).</summary>
        string? HandlingMode = null,
        /// <summary>vehicles.meta layout override (default: the profile's).</summary>
        string? Layout = null,
        // --- M8 tuning / liveries ---
        /// <summary>Tuning: convert/synthesize mod-shop parts ("on" default). "off" skips them.</summary>
        string? Tuning = null,
        /// <summary>Paint-as-livery: neutralize baked paint so the colour changes ("on" default). "off" skips it.</summary>
        string? Liveries = null);

    /// <summary>Where every output file landed, for the result card (L2).</summary>
    public sealed record ConvertResult(
        bool Ok,
        string? Error = null,
        string? OutputDir = null,
        string? ModelName = null,
        string? PackName = null,
        string? DlcRpfPath = null,
        string? YftPath = null,
        string? YtdPath = null,
        string? InstallTxtPath = null,
        IReadOnlyList<string>? OutputFiles = null,
        IReadOnlyList<ConvertStep>? Steps = null,
        IReadOnlyList<CheckDto>? Warnings = null,
        IReadOnlyList<CheckDto>? Errors = null,
        string? ReportPath = null,
        string? QualitySummary = null,
        string? GlbUrl = null);

    /// <summary>Progress callback: called per pipeline step from the worker.</summary>
    public delegate void ConvertProgressHandler(ConvertStep step, int doneSteps, int totalSteps);

    /// <summary>
    /// Detects the source format and quick stats. Cheap: reads via the existing
    /// readers; the sniff distinguishes Legacy (v162) from Enhanced (v171) yft.
    /// </summary>
    public DetectResult DetectSource(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new DetectResult(false, Error: $"File not found: {path}");
            }

            var ext = Path.GetExtension(path).ToLowerInvariant();
            var report = new Report();
            VehicleForge.Core.Ir.Vehicle vehicle;
            switch (ext)
            {
                case ".dff":
                    vehicle = new DffReader().Read(path, new ReadOptions(), report);
                    return ToDetect(vehicle, "sa", "GTA San Andreas vehicle", path);
                case ".yft":
                    vehicle = new VehicleForge.Formats.Rage.YftReader().Read(path, new ReadOptions(), report);
                    var (fmt, label) = ReadYftVersion(path) >= 171
                        ? ("enhanced", "GTA V Enhanced vehicle")
                        : ("legacy", "GTA V Legacy vehicle");
                    return ToDetect(vehicle, fmt, label, path);
                default:
                    return new DetectResult(false,
                        Error: ext is ".txd" or ".ytd"
                            ? "This is a texture dictionary; open the model (.dff/.yft) file instead."
                            : $"Unsupported file type '{ext}'. Supported: .dff (SA), .yft (V).");
            }
        }
        catch (Exception ex)
        {
            return new DetectResult(false, Error: $"Could not read '{Path.GetFileName(path)}': {ex.Message}");
        }
    }

    /// <summary>
    /// Reads the RSC7 version word (offset 4): 162 = Legacy, 171 = Enhanced.
    /// 0 means unreadable/unknown.
    /// </summary>
    private static int ReadYftVersion(string path)
    {
        Span<byte> header = stackalloc byte[8];
        using var stream = File.OpenRead(path);
        var read = stream.Read(header);
        if (read < 8 || header[0] != (byte)'R' || header[1] != (byte)'S' || header[2] != (byte)'C' || header[3] != (byte)'7')
        {
            return 0;
        }

        return BitConverter.ToInt32(header[4..]);
    }

    private DetectResult ToDetect(VehicleForge.Core.Ir.Vehicle vehicle, string format, string label, string path)
    {
        // The profile heuristic mirrors VehicleProfile.DetectFromName usage in the CLI.
        var profile = vehicle.Parts.Count > 8 ? "car-4door" : "car-2door";
        return new DetectResult(
            true,
            Format: format,
            FormatLabel: label,
            VehicleName: Path.GetFileNameWithoutExtension(path),
            PartCount: vehicle.Parts.Count,
            TextureCount: vehicle.Textures.Count,
            BoneCount: vehicle.Skeleton.Count,
            TemplateProfile: profile);
    }

    /// <summary>
    /// M8 flow: stages a converted .yft/.dff into the viewer (same pipeline as
    /// OpenFile, by path). Returns the glb URL.
    /// </summary>
    public OpenResult StageGlb(string path)
    {
        var open = OpenFile(path);
        return open;
    }

    /// <summary>
    /// M8 L2: the INSTALL.txt steps for the result card (the exact game paths,
    /// rendered inline so the user never opens a text editor).
    /// </summary>
    public string? GetInstallGuide(string installTxtPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(installTxtPath) || !File.Exists(installTxtPath))
            {
                return null;
            }

            return File.ReadAllText(installTxtPath);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>One readiness check row for the viewer Convert tab (M8 flow).</summary>
    public sealed record ReadinessCheck(
        string Id,
        string Label,
        bool Ok,
        string? Detail = null,
        string? FixHint = null);

    /// <summary>
    /// M8 flow: the pre-conversion checkup. Tells whether everything needed for
    /// the chosen target is present (source, textures, template, output dir),
    /// plus the IR validation warnings, so the user sees what is missing BEFORE
    /// converting.
    /// </summary>
    public IReadOnlyList<ReadinessCheck> CheckReadiness(string path, string? target = null)
    {
        var checks = new List<ReadinessCheck>();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            checks.Add(new ReadinessCheck("source", "Source model", false, path, "Drop or browse a .dff/.yft file."));
            return checks;
        }

        var detect = DetectSource(path);
        if (!detect.Ok)
        {
            checks.Add(new ReadinessCheck("source", "Source model", false, detect.Error, "Drop a .dff (SA) or .yft (V) file."));
            return checks;
        }

        checks.Add(new ReadinessCheck(
            "source", "Source model", true,
            $"{detect.FormatLabel} — {detect.PartCount} parts, {detect.TextureCount} textures"));

        var ext = Path.GetExtension(path).ToLowerInvariant();
        var needsTemplate = detect.Format == "sa" && target is null or "legacy" or "enhanced-addon" or "enhanced-replace";
        if (needsTemplate)
        {
            var template = FindTemplateYft("sultan");
            checks.Add(template is null
                ? new ReadinessCheck("template", "Structural template (sultan.yft)", false,
                    null, "Place sultan.yft in spikes\\out (the SA → V chain needs the stock skeleton).")
                : new ReadinessCheck("template", "Structural template", true, Path.GetFileName(template)));
        }

        // Textures: SA needs a sibling .txd; V needs a sibling .ytd.
        var sibling = Path.ChangeExtension(path, ext == ".dff" ? ".txd" : ".ytd");
        var texturesOk = File.Exists(sibling) || detect.TextureCount > 0;
        checks.Add(texturesOk
            ? new ReadinessCheck("textures", "Textures", true, Path.GetFileName(sibling))
            : new ReadinessCheck("textures", "Textures", false, null,
                ext == ".dff"
                    ? "Place the vehicle's .txd next to the .dff (the shared vehicle.txd is merged automatically)."
                    : "Place the .ytd next to the .yft; without it the model converts untextured."));

        var settings = Settings.Load();
        var outDir = string.IsNullOrWhiteSpace(settings.OutputPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VehicleForge")
            : settings.OutputPath;
        checks.Add(new ReadinessCheck("output", "Output folder", true, outDir));

        // Enhanced install is only needed to register packs (install stays
        // manual), so it is informational, not blocking.
        if (target == "enhanced-addon")
        {
            checks.Add(string.IsNullOrWhiteSpace(settings.EnhancedPath)
                ? new ReadinessCheck("enhanced", "Enhanced install (optional)", false, null,
                    "Set the Enhanced path in Settings to get exact install steps in the result.")
                : new ReadinessCheck("enhanced", "Enhanced install", true, settings.EnhancedPath));
        }

        return checks;
    }

    /// <summary>
    /// M8 L7 analysis: what tuning and paint-as-livery CAN be done for a source
    /// model — which slots the SA upgrade frames already carry (harnessable),
    /// which would be synthesized, and whether the paint is baked into the
    /// diffuse (needs neutralizing) or already tintable. Powers the Convert
    /// tab's tuning/paint CTA.
    /// </summary>
    public sealed record TuningAnalysis(
        bool Ok,
        string? Error = null,
        /// <summary>Slots found in the SA upgrade frames (real geometry).</summary>
        IReadOnlyList<string>? HarnessedSlots = null,
        /// <summary>Slots that would be synthesized (generic, fitted to the body).</summary>
        IReadOnlyList<string>? SynthesizedSlots = null,
        /// <summary>The SA upgrade frame names that were recognized.</summary>
        IReadOnlyList<string>? HarnessPartNames = null,
        /// <summary>True when at least one paint material's diffuse carries baked colour (neutralize → repaintable).</summary>
        bool HasBakedPaint = false,
        /// <summary>Paint materials found (primary/secondary).</summary>
        int PaintMaterialCount = 0,
        /// <summary>True when a paint diffuse exists to neutralize.</summary>
        bool CanMakeLiveries = false);

    public TuningAnalysis AnalyzeTuning(string sourcePath)
    {
        try
        {
            if (!File.Exists(sourcePath))
            {
                return new TuningAnalysis(false, Error: $"File not found: {sourcePath}");
            }

            var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (ext != ".dff" && ext != ".yft")
            {
                return new TuningAnalysis(false, Error: "Tuning analysis needs a .dff or .yft model.");
            }

            var report = new Report();
            VehicleForge.Core.Ir.Vehicle vehicle;
            if (ext == ".yft")
            {
                vehicle = new VehicleForge.Formats.Rage.YftReader().Read(sourcePath, new ReadOptions(), report);
            }
            else
            {
                vehicle = new DffReader().Read(sourcePath, new ReadOptions(), report);
            }

            AttachSourceTextures(vehicle, sourcePath, report);

            // Run the analysis steps (harness/synthesis logic lives in ModPartsStep;
            // the material classification must run first so the paint roles and
            // the upgrade frames are known).
            var frameMap = VehicleForge.Core.Transforms.FrameMapTable.Load(null, report);
            var context = new TransformContext { Settings = Settings.Load() };
            new VehicleForge.Core.Transforms.PartClassifyStep(frameMap).Apply(vehicle, context, report);
            new VehicleForge.Core.Transforms.MaterialMapStep().Apply(vehicle, context, report);
            new VehicleForge.Core.Transforms.ModPartsStep().Apply(vehicle, context, report);

            return AnalyzeVehicleTuning(vehicle, report);
        }
        catch (Exception ex)
        {
            return new TuningAnalysis(false, Error: ex.Message);
        }
    }

    private static TuningAnalysis AnalyzeVehicleTuning(
        VehicleForge.Core.Ir.Vehicle vehicle, Report report)
    {
        var mods = vehicle.Extras.TryGetValue("v.modParts", out var mpObj)
            && mpObj is List<Dictionary<string, object>> list ? list : [];

        var harnessed = mods.Where(m => !(bool)m["synthesized"]).Select(m => (string)m["slot"]).Distinct().ToList();
        var synthesized = mods.Where(m => (bool)m["synthesized"]).Select(m => (string)m["slot"]).Distinct().ToList();
        var harnessNames = mods.Where(m => !(bool)m["synthesized"]).Select(m => (string)m["name"]).ToList();

        // Paint analysis: a paint material with a diffuse is the body skin. A
        // SATURATED skin means the colour is baked into the texture (modded
        // cars) — V tints via colour indices, so the colour cannot change
        // until the skin is neutralized. A grey skin (the stock SA grunge) is
        // already tintable: nothing to do.
        var paints = vehicle.Materials.Where(m =>
            m.Role is VehicleForge.Core.Ir.MaterialRole.PaintPrimary
                or VehicleForge.Core.Ir.MaterialRole.PaintSecondary).ToList();
        var paintTextures = paints
            .Select(p => p.Textures.Diffuse)
            .Where(d => d is { Length: > 0 })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(d => vehicle.Textures.FirstOrDefault(t => string.Equals(t.Name, d, StringComparison.OrdinalIgnoreCase)))
            .Where(t => t is not null)
            .Select(t => t!)
            .ToList();

        var hasBakedPaint = paintTextures.Any(IsSaturated);

        return new TuningAnalysis(
            true,
            HarnessedSlots: harnessed,
            SynthesizedSlots: synthesized,
            HarnessPartNames: harnessNames,
            HasBakedPaint: hasBakedPaint,
            PaintMaterialCount: paints.Count,
            CanMakeLiveries: hasBakedPaint);
    }

    /// <summary>
    /// True when the texture carries real colour over a large part of the skin:
    /// the paint is baked into the pixels and the game's colour tint cannot
    /// show through. A few coloured pixels (a stripe, a logo, rust in the
    /// stock grunge) do not count — those are details, not a painted body.
    /// </summary>
    private static bool IsSaturated(VehicleForge.Core.Ir.Texture texture)
    {
        var pixels = texture.Pixels;
        var saturated = 0;
        var counted = 0;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            var r = pixels[i];
            var g = pixels[i + 1];
            var b = pixels[i + 2];
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            if (max < 16)
            {
                continue; // near-black detail
            }

            counted++;
            if (max > 0 && (max - min) / (float)max > 0.25f)
            {
                saturated++;
            }
        }

        if (counted == 0)
        {
            return false;
        }

        // A painted body colours most of the skin; the stock SA grunge has
        // almost none (a few rust pixels).
        return saturated * 100 >= counted * 25;    }

    /// <summary>The before/after preview of the paint-as-livery conversion.</summary>
    public sealed record LiveryPreviewResult(
        bool Ok,
        string? Error = null,
        /// <summary>The original baked paint (PNG data URL).</summary>
        string? OriginalUrl = null,
        /// <summary>The neutralized repaintable base (PNG data URL).</summary>
        string? NeutralizedUrl = null,
        /// <summary>The texture name that was neutralized.</summary>
        string? TextureName = null,
        /// <summary>True when the paint carries colour (the neutralize step changes it).</summary>
        bool HasBakedPaint = false);

    /// <summary>
    /// M8 L7: previews what "Make paint changeable" does — the paint diffuse
    /// and its neutralized twin side by side, so the user sees the repaintable
    /// base BEFORE converting. Cheap: pixels are computed in memory, PNG-encoded.
    /// </summary>
    public LiveryPreviewResult GetLiveryPreview(string sourcePath)
    {
        try
        {
            if (!File.Exists(sourcePath))
            {
                return new LiveryPreviewResult(false, Error: $"File not found: {sourcePath}");
            }

            var report = new Report();
            VehicleForge.Core.Ir.Vehicle vehicle;
            var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (ext == ".yft")
            {
                vehicle = new VehicleForge.Formats.Rage.YftReader().Read(sourcePath, new ReadOptions(), report);
            }
            else
            {
                vehicle = new DffReader().Read(sourcePath, new ReadOptions(), report);
            }

            AttachSourceTextures(vehicle, sourcePath, report);

            // Find the first paint diffuse (the skin that would be neutralized).
            // The paint roles are assigned by the transform pipeline, so the
            // material classification runs first.
            new VehicleForge.Core.Transforms.MaterialMapStep()
                .Apply(vehicle, new TransformContext { Settings = Settings.Load() }, report);
            var paint = vehicle.Materials.FirstOrDefault(m =>
                m.Role is VehicleForge.Core.Ir.MaterialRole.PaintPrimary
                    or VehicleForge.Core.Ir.MaterialRole.PaintSecondary
                && m.Textures.Diffuse is { Length: > 0 });
            var paintTexture = paint is null
                ? null
                : vehicle.Textures.FirstOrDefault(t => string.Equals(t.Name, paint.Textures.Diffuse, StringComparison.OrdinalIgnoreCase));
            if (paintTexture is null)
            {
                return new LiveryPreviewResult(false,
                    Error: "This model has no painted texture (already tintable, or untextured).");
            }

            // Neutralize with the exact production algorithm: run the real step
            // on a minimal host vehicle carrying the paint texture.
            var probe = new VehicleForge.Core.Ir.Texture
            {
                Name = paintTexture.Name,
                Width = paintTexture.Width,
                Height = paintTexture.Height,
                Pixels = paintTexture.Pixels,
            };

            // Run the real step on a minimal vehicle to reuse the production code.
            var host = new VehicleForge.Core.Ir.Vehicle { Name = "vf_preview" };
            host.AddTexture(probe);
            var material = new VehicleForge.Core.Ir.Material { Name = "preview", Role = paint!.Role };
            material.Textures.Diffuse = paintTexture.Name;
            host.AddMaterial(material);
            new VehicleForge.Core.Transforms.PaintAsLiveryStep()
                .Apply(host, new TransformContext { Settings = Settings.Load() }, report);

            var neutralized = host.Textures.FirstOrDefault(t => t.Name == "vf_preview_sign_2");
            if (neutralized is null)
            {
                return new LiveryPreviewResult(false, Error: "The paint could not be neutralized.");
            }

            return new LiveryPreviewResult(
                true,
                OriginalUrl: PngDataUrl(paintTexture),
                NeutralizedUrl: PngDataUrl(neutralized),
                TextureName: paintTexture.Name,
                HasBakedPaint: IsSaturated(paintTexture));
        }
        catch (Exception ex)
        {
            return new LiveryPreviewResult(false, Error: ex.Message);
        }
    }

    /// <summary>
    /// Loads the model's textures: its own .txd/.ytd plus the shared
    /// vehicle.txd / wheels.txd next to it (stock SA cars reference those,
    /// not their own .txd).
    /// </summary>
    private static void AttachSourceTextures(
        VehicleForge.Core.Ir.Vehicle vehicle, string sourcePath, Report report)
    {
        var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        var dir = Path.GetDirectoryName(sourcePath) ?? ".";
        var paths = ext == ".yft"
            ? new[] { Path.ChangeExtension(sourcePath, ".ytd") }
            : new[] { Path.ChangeExtension(sourcePath, ".txd"), Path.Combine(dir, "vehicle.txd"), Path.Combine(dir, "wheels.txd") };

        foreach (var path in paths)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                if (ext == ".yft")
                {
                    new VehicleForge.Formats.Rage.YtdReader().ReadInto(vehicle, path, report);
                    continue;
                }

                foreach (var texture in new TxdReader().Read(path, report))
                {
                    if (!vehicle.Textures.Any(t => string.Equals(t.Name, texture.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        vehicle.AddTexture(texture);
                    }
                }
            }
            catch (Exception ex)
            {
                report.Warn("VF-ENG-320", $"The textures of '{path}' could not be read: {ex.Message}", path);
            }
        }
    }

    /// <summary>One generated texture entry for the L6 panel.</summary>
    public sealed record GeneratedMapDto(
        string Name,
        string Role,
        int Width,
        int Height,
        string DataUrl);

    /// <summary>
    /// M8 L6: the generated-map list for the result card. Reads the converted
    /// vehicle via the normal readers and returns every IsGenerated texture
    /// as a small PNG data URL (the maps are tiny; the grid is cheap).
    /// </summary>
    public IReadOnlyList<GeneratedMapDto> GetGeneratedMaps(string modelPath)
    {
        try
        {
            if (!File.Exists(modelPath))
            {
                return [];
            }

            var report = new Report();
            VehicleForge.Core.Ir.Vehicle vehicle;
            var ext = Path.GetExtension(modelPath).ToLowerInvariant();
            if (ext == ".yft")
            {
                vehicle = new VehicleForge.Formats.Rage.YftReader().Read(modelPath, new ReadOptions(), report);
                var ytd = Path.ChangeExtension(modelPath, ".ytd");
                if (File.Exists(ytd))
                {
                    new VehicleForge.Formats.Rage.YtdReader().ReadInto(vehicle, ytd, report);
                }
            }
            else
            {
                vehicle = new DffReader().Read(modelPath, new ReadOptions(), report);
                var txd = Path.ChangeExtension(modelPath, ".txd");
                if (File.Exists(txd))
                {
                    foreach (var texture in new TxdReader().Read(txd, report))
                    {
                        vehicle.AddTexture(texture);
                    }
                }
            }

            return [.. vehicle.Textures
                .Where(t => t.IsGenerated)
                .Select(t => new GeneratedMapDto(
                    t.Name,
                    GuessMapRole(t.Name),
                    t.Width,
                    t.Height,
                    PngDataUrl(t)))];
        }
        catch
        {
            return [];
        }
    }

    private static string GuessMapRole(string name)
    {
        if (name.Contains("normal", StringComparison.OrdinalIgnoreCase)) return "normal";
        if (name.Contains("spec", StringComparison.OrdinalIgnoreCase)) return "specular";
        if (name.Contains("dirt", StringComparison.OrdinalIgnoreCase)) return "dirt (clean sheet)";
        if (name.Contains("dirt", StringComparison.OrdinalIgnoreCase)) return "dirt";
        if (name.Contains("dam", StringComparison.OrdinalIgnoreCase)) return "damage (undamaged)";
        if (name.Contains("interior", StringComparison.OrdinalIgnoreCase)) return "interior placeholder";
        return "generated";
    }

    private static string PngDataUrl(VehicleForge.Core.Ir.Texture texture)
    {
        var png = Preview.PngEncoder.EncodeRgba(texture.Width, texture.Height, texture.Pixels);
        return "data:image/png;base64," + Convert.ToBase64String(png);
    }

    /// <summary>
    /// Runs a conversion on a background task. Only one conversion at a time
    /// (the M4 CodeWalker wrapper is not thread-safe — 08 finding 1.10).
    /// Progress is delivered through <paramref name="progress"/>; the caller
    /// marshals it to the UI thread.
    /// </summary>
    public async Task<ConvertResult> ConvertAsync(ConvertRequest request, ConvertProgressHandler? progress = null)
    {
        if (_converting)
        {
            return new ConvertResult(false, Error: "A conversion is already running.");
        }

        _converting = true;
        try
        {
            await Task.Yield(); // leave the caller's context before heavy work
            return await Task.Run(() => ConvertCore(request, progress));
        }
        finally
        {
            _converting = false;
        }
    }

    private bool _converting;

    private ConvertResult ConvertCore(ConvertRequest request, ConvertProgressHandler? progress)
    {
        var report = new Report();
        var steps = new List<ConvertStep>();
        int totalSteps = request.Target switch
        {
            "enhanced-addon" => 6,
            "enhanced-replace" => 3,
            "legacy" => 3,
            _ => 1,
        };
        var done = 0;
        void Step(string label, string? detail = null)
        {
            var step = new ConvertStep(label, detail);
            steps.Add(step);
            progress?.Invoke(step, ++done, totalSteps);
        }

        try
        {
            if (!File.Exists(request.InputPath))
            {
                return new ConvertResult(false, Error: $"File not found: {request.InputPath}");
            }

            var outDir = request.OutputDir;
            if (string.IsNullOrWhiteSpace(outDir))
            {
                var settings = Settings.Load();
                outDir = settings.OutputPath ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VehicleForge");
            }

            Directory.CreateDirectory(outDir);

            switch (request.Target)
            {
                case "preview":
                    return ConvertPreview(request, report);
                case "legacy":
                    return ConvertSaToLegacy(request, outDir, report, Step);
                case "enhanced-replace":
                    return ConvertLegacyToEnhanced(request, outDir, report, Step);
                case "enhanced-addon":
                    return ConvertSaAddon(request, outDir, report, Step);
                default:
                    return new ConvertResult(false, Error: $"Unknown target '{request.Target}'.");
            }
        }
        catch (Exception ex)
        {
            return new ConvertResult(
                false,
                Error: $"{ex.Message}",
                Steps: steps,
                Errors: [.. report.Entries.Where(e => e.Severity == Severity.Error).Select(ToDto)],
                Warnings: [.. report.Entries.Where(e => e.Severity == Severity.Warning).Select(ToDto)]);
        }
    }

    private ConvertResult ConvertPreview(ConvertRequest request, Report report)
    {
        var open = OpenFile(request.InputPath);
        if (!open.Ok)
        {
            return new ConvertResult(false, Error: open.Error);
        }

        return new ConvertResult(true, GlbUrl: open.GlbUrl, Steps: [new ConvertStep("preview")]);
    }

    /// <summary>SA .dff -> V Legacy (the M5 pipeline; replace-mode template merge).</summary>
    private ConvertResult ConvertSaToLegacy(
        ConvertRequest request, string outDir, Report report, Action<string, string?> step)
    {
        // M8: per-request feature flags (tuning / paint-as-livery).
        var previousAmbient = VehicleForge.Core.Settings.Ambient;
        var ambient = VehicleForge.Core.Settings.Load();
        if (!string.IsNullOrWhiteSpace(request.Tuning))
        {
            ambient.Tuning = request.Tuning!;
        }

        if (!string.IsNullOrWhiteSpace(request.Liveries))
        {
            ambient.Liveries = request.Liveries!;
        }

        VehicleForge.Core.Settings.Ambient = ambient;
        ConvertResult result;
        try
        {
            result = ConvertSaToLegacyCore(request, outDir, report, step);
        }
        finally
        {
            VehicleForge.Core.Settings.Ambient = previousAmbient;
        }

        return result;
    }

    private ConvertResult ConvertSaToLegacyCore(
        ConvertRequest request, string outDir, Report report, Action<string, string?> step)
    {
        step("read", "reading the SA model");
        var templateYft = FindTemplateYft(request.Profile);
        if (templateYft is null)
        {
            return new ConvertResult(false, Error: "The structural template YFT was not found (spikes\\out).");
        }

        step("classify", "mapping SA frames to V bones");
        step("rig", "building the skeleton from the template");
        var service = new VehicleForge.Formats.Rage.SaToLegacyConversionService();
        var result = service.Convert(
            request.InputPath, outDir, templateYft, request.Profile, null, report, request.ModelName);

        step("materials", "converting textures and shaders");
        step("write", "writing .yft/.ytd");
        return new ConvertResult(
            true,
            OutputDir: outDir,
            YftPath: result.YftPath,
            YtdPath: result.YtdPath,
            Warnings: [.. report.Entries.Where(e => e.Severity == Severity.Warning).Select(ToDto)],
            Errors: [.. report.Entries.Where(e => e.Severity == Severity.Error).Select(ToDto)],
            QualitySummary: $"{result.BoneCount} bones, {result.TriangleCount} triangles, {result.TextureCount} textures",
            Steps: null);
    }

    /// <summary>Legacy .yft -> Enhanced (M4 Gen9 conversion).</summary>
    private ConvertResult ConvertLegacyToEnhanced(
        ConvertRequest request, string outDir, Report report, Action<string, string?> step)
    {
        step("read", "reading the Legacy model");
        step("convert", "rewriting for Gen9");
        var service = new VehicleForge.Formats.Rage.EnhancedConversionService();
        var result = service.Convert(request.InputPath, outDir, report);

        step("verify", "structural comparison");
        return new ConvertResult(
            result.Comparison.IsClean && !report.HasErrors,
            Error: result.Comparison.IsClean ? null
                : $"Structural comparison failed {result.Comparison.FailCount} checks: {string.Join("; ", result.Comparison.Failures.Take(3))}",
            OutputDir: outDir,
            YftPath: result.YftPath,
            YtdPath: result.YtdPath,
            Errors: [.. report.Entries.Where(e => e.Severity == Severity.Error).Select(ToDto)],
            Warnings: [.. report.Entries.Where(e => e.Severity == Severity.Warning).Select(ToDto)],
            QualitySummary: $"{result.Comparison.PassCount} structural checks passed (legacy v{result.LegacyYftVersion} -> enhanced v{result.EnhancedYftVersion})");
    }

    /// <summary>Result of on-the-fly damage generation (M8 flow).</summary>
    public sealed record GenerateDamageResult(
        bool Ok,
        string? Error = null,
        string? GlbUrl = null,
        int DamagedPartCount = 0,
        IReadOnlyList<CheckDto>? Warnings = null);

    /// <summary>How wrecked the generated damage is (M8: user-selectable).</summary>
    public enum DamageSeverity
    {
        /// <summary>Light: a couple of shallow dents.</summary>
        Light = 1,

        /// <summary>Medium: several dents, visible buckling.</summary>
        Medium = 2,

        /// <summary>Heavy: deep crumple, the panel caves in.</summary>
        Heavy = 3,
    }

    /// <summary>
    /// M8: generate the damage variants on the fly. When the SA source carries
    /// _dam parts they are used as the damaged state (the M7 writer route).
    /// When it does not (modded cars like this one), the damage geometry is
    /// SYNTHESIZED: the intact body-panel parts are cloned and deformed
    /// (procedural crumple — vertex displacement toward dented centres), then
    /// marked PartState.Damaged so the preview glb's damage toggle swaps them.
    /// </summary>
    public GenerateDamageResult GenerateDamage(string sourcePath, string? severity = null)
    {
        var level = severity?.ToLowerInvariant() switch
        {
            "light" => 0.55f,
            "heavy" => 1.6f,
            _ => 1.0f,
        };

        try
        {
            if (!File.Exists(sourcePath))
            {
                return new GenerateDamageResult(false, Error: $"File not found: {sourcePath}");
            }

            var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (ext != ".dff" && ext != ".yft")
            {
                return new GenerateDamageResult(false,
                    Error: "Damage variants are generated from a .dff (SA) or .yft (V) source.");
            }

            var report = new Report();
            VehicleForge.Core.Ir.Vehicle vehicle;
            if (ext == ".yft")
            {
                vehicle = new VehicleForge.Formats.Rage.YftReader().Read(sourcePath, new ReadOptions(), report);
                var ytd = Path.ChangeExtension(sourcePath, ".ytd");
                if (File.Exists(ytd))
                {
                    new VehicleForge.Formats.Rage.YtdReader().ReadInto(vehicle, ytd, report);
                }
            }
            else
            {
                vehicle = new DffReader().Read(sourcePath, new ReadOptions(), report);
                var txdPath = Path.ChangeExtension(sourcePath, ".txd");
                if (File.Exists(txdPath))
                {
                    foreach (var texture in new TxdReader().Read(txdPath, report))
                    {
                        vehicle.AddTexture(texture);
                    }
                }
            }

            AxisNormalize.Normalize(vehicle);
            VehicleForge.Core.Validation.IrValidator.Validate(vehicle, report);

            var existingDamaged = vehicle.Parts.Count(p => p.State == VehicleForge.Core.Ir.PartState.Damaged);
            if (existingDamaged > 0)
            {
                // The source already ships _dam parts: use them directly.
                return StageDamagedPreview(vehicle, existingDamaged, report, "source _dam parts");
            }

            // No _dam parts: synthesize damaged variants of the body panels.
            var synthesized = SynthesizeDamage(vehicle, report, level);
            if (synthesized == 0)
            {
                return new GenerateDamageResult(false,
                    Error: "No deformable body parts were found to generate damage from.",
                    Warnings: [.. report.Entries.Where(e => e.Severity == Severity.Warning).Select(ToDto)]);
            }

            return StageDamagedPreview(vehicle, synthesized, report, "synthesized damage");
        }
        catch (Exception ex)
        {
            return new GenerateDamageResult(false, Error: ex.Message);
        }
    }

    private GenerateDamageResult StageDamagedPreview(
        VehicleForge.Core.Ir.Vehicle vehicle, int damagedCount, Report report, string provenance)
    {
        var id = Interlocked.Increment(ref _stagedCounter);
        var modelsDir = Path.Combine(StagedModelFolder, StagedModelsSubFolder);
        Directory.CreateDirectory(modelsDir);
        var glbPath = Path.Combine(modelsDir, $"{id}.glb");
        new GltfExporter().Export(vehicle, glbPath, report);
        _glbFiles[id] = glbPath;

        report.Info("VF-DMG-100", $"Damage preview staged ({provenance}): {damagedCount} damaged part variant(s).");
        return new GenerateDamageResult(
            true,
            GlbUrl: $"https://{ModelHostName}/models/{id}.glb",
            DamagedPartCount: damagedCount,
            Warnings: [.. report.Entries.Where(e => e.Severity == Severity.Warning).Select(ToDto)]);
    }

    /// <summary>The part's semantic tag, resolved through the bone chain when
    /// the part carries none: SA mesh parts bind to their own untagged bone
    /// (chassis1 → parent chassis_dummy [Chassis]).</summary>
    private static VehicleForge.Core.Ir.SemanticTag TagOf(
        VehicleForge.Core.Ir.Vehicle vehicle, VehicleForge.Core.Ir.Part part)
    {
        if (part.SemanticTag != VehicleForge.Core.Ir.SemanticTag.None)
        {
            return part.SemanticTag;
        }

        var bone = part.BoneIndex;
        for (var depth = 0; depth < 5 && bone >= 0 && bone < vehicle.Skeleton.Count; depth++)
        {
            var tag = vehicle.Skeleton[bone].SemanticTag;
            if (tag != VehicleForge.Core.Ir.SemanticTag.None)
            {
                return tag;
            }

            bone = vehicle.Skeleton[bone].ParentIndex;
        }

        return VehicleForge.Core.Ir.SemanticTag.None;
    }

    /// <summary>
    /// Synthesizes damaged variants: for each intact deformable body panel
    /// (chassis, bonnet, boot, doors, bumpers — not wheels/lights/glass),
    /// clone the part, dent it (a procedural crumple: vertices pushed toward
    /// one to three dent centres with noise falloff), and add it as a
    /// PartState.Damaged sibling. The viewer's damage toggle then swaps the
    /// intact panels for the dented ones — the classic game damage look.
    /// </summary>
    private static int SynthesizeDamage(VehicleForge.Core.Ir.Vehicle vehicle, Report report, float severity = 1.0f)
    {
        // Deterministic per-vehicle seed so regenerating gives the same result.
        var seed = vehicle.Name.Aggregate(17, (acc, c) => acc * 31 + c);
        var rng = new Random(seed);

        var dentableTags = new HashSet<VehicleForge.Core.Ir.SemanticTag>
        {
            VehicleForge.Core.Ir.SemanticTag.Chassis,
            VehicleForge.Core.Ir.SemanticTag.Bonnet,
            VehicleForge.Core.Ir.SemanticTag.Boot,
            VehicleForge.Core.Ir.SemanticTag.DoorFrontLeft,
            VehicleForge.Core.Ir.SemanticTag.DoorFrontRight,
            VehicleForge.Core.Ir.SemanticTag.DoorRearLeft,
            VehicleForge.Core.Ir.SemanticTag.DoorRearRight,
            VehicleForge.Core.Ir.SemanticTag.BumperFront,
            VehicleForge.Core.Ir.SemanticTag.BumperRear,
            VehicleForge.Core.Ir.SemanticTag.WingLeft,
            VehicleForge.Core.Ir.SemanticTag.WingRight,
        };

        var candidates = vehicle.Parts
            .Where(p => p.State == VehicleForge.Core.Ir.PartState.Intact
                && p.Meshes.Any(m => m.Positions.Count >= 3)
                && dentableTags.Contains(TagOf(vehicle, p)))
            .ToList();

        var added = 0;
        foreach (var part in candidates)
        {
            var clone = new VehicleForge.Core.Ir.Part
            {
                Name = part.Name + "_dam",
                SemanticTag = part.SemanticTag,
                BoneIndex = part.BoneIndex,
                State = VehicleForge.Core.Ir.PartState.Damaged,
            };

            foreach (var mesh in part.Meshes)
            {
                var positions = new System.Numerics.Vector3[mesh.Positions.Count];
                for (var i = 0; i < positions.Length; i++)
                {
                    positions[i] = mesh.Positions[i];
                }

                // Two to five dent centres in the mesh's local bounds.
                var minX = positions.Min(v => v.X); var maxX = positions.Max(v => v.X);
                var minY = positions.Min(v => v.Y); var maxY = positions.Max(v => v.Y);
                var minZ = positions.Min(v => v.Z); var maxZ = positions.Max(v => v.Z);
                var span = Math.Max(Math.Max(maxX - minX, maxY - minY), maxZ - minZ);
                var dentCount = Math.Max(1, (int)Math.Round(rng.Next(2, 6) * severity));
                var dents = new (System.Numerics.Vector3 centre, float radius, float depth, System.Numerics.Vector3 dir)[dentCount];
                for (var d = 0; d < dentCount; d++)
                {
                    var centre = new System.Numerics.Vector3(
                        (float)(minX + rng.NextDouble() * (maxX - minX)),
                        (float)(minY + rng.NextDouble() * (maxY - minY)),
                        (float)(minZ + rng.NextDouble() * (maxZ - minZ)));
                    var radius = (float)(span * (0.25 + rng.NextDouble() * 0.35) * severity);
                    var depth = (float)(span * (0.2 + rng.NextDouble() * 0.25) * severity);
                    var dir = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(
                        (float)(rng.NextDouble() * 2 - 1),
                        (float)(rng.NextDouble() * 2 - 1),
                        (float)(rng.NextDouble() * 2 - 1)));
                    dents[d] = (centre, radius, depth, dir);
                }

                // Crumple: push vertices toward each dent's direction with a
                // smooth falloff; noise varies the surface so it reads as
                // buckled metal, not a smooth dent. Overlapping dents
                // accumulate, so the panel buckles visibly.
                for (var i = 0; i < positions.Length; i++)
                {
                    var v = positions[i];
                    var shift = System.Numerics.Vector3.Zero;
                    foreach (var (centre, radius, depth, dir) in dents)
                    {
                        var dist = System.Numerics.Vector3.Distance(v, centre);
                        if (dist > radius)
                        {
                            continue;
                        }

                        var falloff = 1 - (dist / radius);
                        var smooth = falloff * falloff;
                        var noise = 1 + 0.6f * (float)Math.Sin(v.X * 31.7 + v.Y * 17.3 + v.Z * 11.9);
                        shift += dir * (depth * smooth * noise);
                    }

                    // Overall warp: the whole panel sags and skews, like the
                    // body took a hit.
                    var warp = (float)(span * 0.04 * severity);
                    shift += new System.Numerics.Vector3(
                        (float)(Math.Sin(v.Y * 3.1) * warp),
                        (float)(Math.Cos(v.X * 2.7) * warp * 0.7),
                        (float)(Math.Sin(v.X * 2.3 + v.Y * 1.9) * warp));

                    positions[i] = v + shift;
                }

                var cloneMesh = new VehicleForge.Core.Ir.Mesh
                {
                    Name = mesh.Name,
                    Positions = [.. positions],
                    Indices = [.. mesh.Indices],
                    MaterialIndex = mesh.MaterialIndex,
                    LodLevel = mesh.LodLevel,
                    Normals = mesh.Normals is { Count: > 0 } ? [.. mesh.Normals] : null,
                    UV0 = mesh.UV0 is { Count: > 0 } ? [.. mesh.UV0] : null,
                    UV1 = mesh.UV1 is { Count: > 0 } ? [.. mesh.UV1] : null,
                };

                // Normals must be recomputed — the surface buckled.
                if (cloneMesh.Normals is { Count: > 0 })
                {
                    for (var i = 0; i < cloneMesh.Normals.Count; i++)
                    {
                        cloneMesh.Normals[i] = System.Numerics.Vector3.Zero;
                    }

                    for (var t = 0; t < cloneMesh.Indices.Count; t += 3)
                    {
                        var a = cloneMesh.Indices[t];
                        var b = cloneMesh.Indices[t + 1];
                        var c = cloneMesh.Indices[t + 2];
                        var n = System.Numerics.Vector3.Normalize(
                            System.Numerics.Vector3.Cross(
                                cloneMesh.Positions[b] - cloneMesh.Positions[a],
                                cloneMesh.Positions[c] - cloneMesh.Positions[a]));
                        cloneMesh.Normals[a] += n;
                        cloneMesh.Normals[b] += n;
                        cloneMesh.Normals[c] += n;
                    }

                    for (var i = 0; i < cloneMesh.Normals.Count; i++)
                    {
                        cloneMesh.Normals[i] = System.Numerics.Vector3.Normalize(cloneMesh.Normals[i]);
                    }
                }

                clone.Meshes.Add(cloneMesh);
            }

            if (clone.Meshes.Count > 0)
            {
                vehicle.AddPart(clone);
                added++;
            }
        }

        report.Info("VF-DMG-101",
            $"Synthesized {added} damaged part variant(s) from {candidates.Count} body panel(s) (procedural crumple).");
        return added;
    }

    /// <summary>SA handling performance preview for the Convert tab (read-only).</summary>
    public sealed record HandlingPreviewDto(
        bool Ok,
        string? Error = null,
        string? SourceVehicle = null,
        decimal Mass = 0,
        int NumberOfGears = 0,
        decimal MaxVelocityKmh = 0,
        decimal EngineAcceleration = 0,
        string? DriveType = null,
        string? EngineType = null,
        decimal BrakeDeceleration = 0,
        decimal SteeringLock = 0,
        decimal TractionMultiplier = 0);

    /// <summary>
    /// M8 flow: the SA handling entry of the given vehicle (performance
    /// preview before converting). Uses the configured SA install's
    /// handling.cfg.
    /// </summary>
    public HandlingPreviewDto GetHandlingPreview(string vehicleName)
    {
        try
        {
            var settings = Settings.Load();
            var cfg = Path.Combine(settings.SaPath ?? string.Empty, "data", "handling.cfg");
            if (string.IsNullOrWhiteSpace(settings.SaPath) || !File.Exists(cfg))
            {
                return new HandlingPreviewDto(false,
                    Error: "The SA handling.cfg was not found; set the San Andreas path in Settings.");
            }

            var entry = VehicleForge.Core.Packaging.SaHandlingParser.Find(cfg, vehicleName, new Report());
            if (entry is null)
            {
                return new HandlingPreviewDto(false, Error: $"No handling entry for '{vehicleName}' in the SA handling.cfg.");
            }

            return new HandlingPreviewDto(
                true,
                SourceVehicle: entry.Name,
                Mass: entry.Mass,
                NumberOfGears: entry.NumberOfGears,
                MaxVelocityKmh: entry.MaxVelocityKmh,
                EngineAcceleration: entry.EngineAcceleration,
                DriveType: entry.DriveType,
                EngineType: entry.EngineType,
                BrakeDeceleration: entry.BrakeDeceleration,
                SteeringLock: entry.SteeringLock,
                TractionMultiplier: entry.TractionMultiplier);
        }
        catch (Exception ex)
        {
            return new HandlingPreviewDto(false, Error: ex.Message);
        }
    }

    /// <summary>SA .dff -> Enhanced add-on pack (the M7 one-command chain).</summary>
    private ConvertResult ConvertSaAddon(
        ConvertRequest request, string outDir, Report report, Action<string, string?> step)
    {
        var modelName = request.ModelName ?? Path.GetFileNameWithoutExtension(request.InputPath);
        var packName = modelName.StartsWith("vf_", StringComparison.OrdinalIgnoreCase) ? modelName : "vf_" + modelName;

        // M8: per-request feature flags (tuning / paint-as-livery) applied as an
        // ambient settings override for the duration of this conversion.
        var previousAmbient = VehicleForge.Core.Settings.Ambient;
        var ambient = VehicleForge.Core.Settings.Load();
        if (!string.IsNullOrWhiteSpace(request.Tuning))
        {
            ambient.Tuning = request.Tuning!;
        }

        if (!string.IsNullOrWhiteSpace(request.Liveries))
        {
            ambient.Liveries = request.Liveries!;
        }

        VehicleForge.Core.Settings.Ambient = ambient;
        try
        {
            return ConvertSaAddonCore(request, outDir, report, step, modelName, packName);
        }
        finally
        {
            VehicleForge.Core.Settings.Ambient = previousAmbient;
        }
    }

    private ConvertResult ConvertSaAddonCore(
        ConvertRequest request, string outDir, Report report, Action<string, string?> step, string modelName, string packName)
    {

        // M8 flow: user-customizable identity (nulls fall back to derived
        // defaults inside the generator).
        var options = new VehicleForge.Core.Packaging.AddonOptions(
            GameName: request.GameName,
            MakeName: request.MakeName,
            VehicleClass: request.VehicleClass,
            HandlingMode: string.Equals(request.HandlingMode, "sa", StringComparison.OrdinalIgnoreCase)
                ? VehicleForge.Core.Packaging.AddonHandlingMode.Sa
                : VehicleForge.Core.Packaging.AddonHandlingMode.Stock,
            Layout: request.Layout);

        step("validate", $"checking the name '{modelName}'");
        // Add-ons need a NEW name: converting the source's own name would
        // collide with the stock vehicle (same guard as the CLI).
        if (string.Equals(modelName, Path.GetFileNameWithoutExtension(request.InputPath), StringComparison.OrdinalIgnoreCase))
        {
            return new ConvertResult(false,
                Error: $"The add-on needs a NEW model name; '{modelName}' is the source name.",
                Steps: [new ConvertStep("validate", "rejected: the source name")]);
        }
        var templateYft = FindTemplateYft(request.Profile);
        if (templateYft is null)
        {
            return new ConvertResult(false, Error: "The structural template YFT was not found (spikes\\out).");
        }

        step("read", "reading the SA model");
        step("rig", "SA -> V Legacy");
        step("materials", "Legacy -> Enhanced (Gen9)");
        step("pack", $"building the {packName} dlc.rpf");
        var service = new VehicleForge.Formats.Rage.AddonConversionService();
        var result = service.Convert(
            request.InputPath, outDir, modelName, packName, request.Profile, null, templateYft, null,
            install: false, report, options: options);

        step("done", "writing the quality report");
        // The Enhanced yft the pack was built from (for the L6 generated-map
        // panel and the result file list).
        var enhancedYft = Path.Combine(outDir, modelName + ".yft");
        return new ConvertResult(
            !report.HasErrors,
            OutputDir: Path.GetDirectoryName(result.DlcRpfPath),
            ModelName: result.ModelName,
            PackName: result.PackName,
            DlcRpfPath: result.DlcRpfPath,
            YftPath: File.Exists(enhancedYft) ? enhancedYft : null,
            InstallTxtPath: result.InstallTxtPath,
            OutputFiles: CollectOutputFiles(outDir, packName),
            Errors: [.. report.Entries.Where(e => e.Severity == Severity.Error).Select(ToDto)],
            Warnings: [.. report.Entries.Where(e => e.Severity == Severity.Warning).Select(ToDto)]);
    }

    /// <summary>Every file the conversion produced, relative to the output dir.</summary>
    private static List<string> CollectOutputFiles(string outDir, string packName)
    {
        var root = Path.Combine(outDir, packName);
        var files = new List<string>();
        if (Directory.Exists(root))
        {
            CollectFiles(root, root, files);
        }

        return files;
    }

    private static void CollectFiles(string root, string dir, List<string> files)
    {
        foreach (var file in Directory.GetFiles(dir))
        {
            files.Add(Path.GetRelativePath(root, file));
        }

        foreach (var sub in Directory.GetDirectories(dir))
        {
            CollectFiles(root, sub, files);
        }
    }

    /// <summary>Template YFT: spikes\out\<profile>.yft (same lookup as the CLI).</summary>
    private static string? FindTemplateYft(string? target)
    {
        var name = string.IsNullOrWhiteSpace(target) ? "sultan" : target;
        if (File.Exists(name))
        {
            return name;
        }

        // Resolve spikes\out from the working directory (CLI / app run from
        // the repo) and from the binary's upward path (tests, published app).
        var candidates = new[]
        {
            Path.Combine("spikes", "out", name + ".yft"),
            Path.Combine(Directory.GetCurrentDirectory(), name + ".yft"),
            Path.Combine(AppContext.BaseDirectory, "spikes", "out", name + ".yft"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", name + ".yft")),
        };
        return candidates.FirstOrDefault(File.Exists);
    }
}

