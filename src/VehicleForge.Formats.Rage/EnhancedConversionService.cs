#if RAGE_SUPPORT
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>Result of a Legacy → Enhanced conversion.</summary>
public sealed record EnhancedConversionResult(
    string YftPath,
    string? YtdPath,
    int LegacyYftVersion,
    int EnhancedYftVersion,
    IReadOnlyList<string> LogLines,
    EnhancedConversionService.StructureComparison Comparison);

/// <summary>
/// Converts a Legacy vehicle (.yft + sibling .ytd) to Enhanced, then validates the
/// result against the Legacy input (milestone task 4): bones, drawables, shader
/// count, textures must survive; anything dropped is reported, never silent.
/// </summary>
public sealed class EnhancedConversionService
{
    /// <summary>Converts the vehicle and writes the Enhanced files to the output folder.</summary>
    public EnhancedConversionResult Convert(
        string legacyYftPath,
        string outputDirectory,
        Report report,
        bool verbose = false)
    {
        ArgumentNullException.ThrowIfNull(legacyYftPath);
        ArgumentNullException.ThrowIfNull(outputDirectory);
        ArgumentNullException.ThrowIfNull(report);

        CodeWalkerRuntime.EnsureGen9Loaded(report);

        Directory.CreateDirectory(outputDirectory);
        var logLines = new List<string>();

        // 1. Read the Legacy source (also gives us the structure to compare with).
        var legacy = new YftReader().Read(legacyYftPath, new ReadOptions { Verbose = verbose }, report);
        var legacyYtdPath = Path.ChangeExtension(legacyYftPath, ".ytd");
        string? legacyYtdPathUsed = null;
        if (File.Exists(legacyYtdPath))
        {
            var ytdReader = new YtdReader();
            ytdReader.ReadInto(legacy, legacyYtdPath, report);
            legacyYtdPathUsed = legacyYtdPath;
        }

        // 2. Convert the resources with CodeWalker's Gen9 converter.
        var yftBytes = File.ReadAllBytes(legacyYftPath);
        var enhancedYft = EnhancedConverter.ConvertFile(
            legacyYftPath, ".yft", line => logLines.Add(line));
        if (enhancedYft is null)
        {
            report.Error("VF-ENH-100",
                $"CodeWalker could not convert '{Path.GetFileName(legacyYftPath)}' to the Enhanced format.", legacyYftPath);
            throw new InvalidOperationException("The Gen9 conversion failed; see the report for the converter's log.");
        }

        var outYft = Path.Combine(outputDirectory, Path.GetFileName(legacyYftPath));
        File.WriteAllBytes(outYft, enhancedYft);
        report.Info("VF-ENH-101", $"Converted '{Path.GetFileName(legacyYftPath)}' to Enhanced ({enhancedYft.Length} bytes).", outYft);

        string? outYtd = null;
        if (legacyYtdPathUsed is not null)
        {
            var enhancedYtd = EnhancedConverter.ConvertFile(legacyYtdPathUsed, ".ytd", line => logLines.Add(line));
            if (enhancedYtd is not null)
            {
                outYtd = Path.Combine(outputDirectory, Path.GetFileName(legacyYtdPathUsed));
                File.WriteAllBytes(outYtd, enhancedYtd);
                report.Info("VF-ENH-102", $"Converted '{Path.GetFileName(legacyYtdPathUsed)}' to Enhanced ({enhancedYtd.Length} bytes).", outYtd);
            }
            else
            {
                report.Error("VF-ENH-103", $"CodeWalker could not convert '{Path.GetFileName(legacyYtdPathUsed)}' to the Enhanced format.", legacyYtdPathUsed);
            }
        }

        // 3. Validate: re-read the converted files and compare with the Legacy source.
        var enhanced = new YftReader().Read(outYft, new ReadOptions { Verbose = verbose }, report);
        if (outYtd is not null && File.Exists(outYtd))
        {
            // The converted dictionary carries the textures; attach them so the
            // comparison covers the texture set too.
            new YtdReader().ReadInto(enhanced, outYtd, report);
        }

        var comparison = Compare(legacy, enhanced, report);

        // 4. Shader remap check (task 4/5): every Legacy shader must have an
        //    Enhanced mapping, otherwise the conversion silently drops it.
        var remap = ShaderRemapTable.Load(report);
        var legacyShaders = legacy.Materials
            .Select(m => m.Name.Split('#')[0])
            .Where(n => !n.StartsWith("shader_", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var unmapped = remap.FindUnmapped(legacyShaders);
        foreach (var shader in unmapped)
        {
            report.Warn("VF-ENH-300",
                $"Shader '{shader}' has no Enhanced mapping in CodeWalker's conversion table; " +
                "its parameters may be dropped. Add it to data\\mappings\\shaders-legacy-to-enhanced.json if needed.",
                enhanced.Name);
        }

        var legacyVersion = legacy.Extras.TryGetValue("rage", out var extras) && extras is RageExtras re
            ? re.ResourceVersion
            : 0;

        return new EnhancedConversionResult(
            outYft,
            outYtd,
            legacyVersion,
            EnhancedConverter.EnhancedYftVersion,
            logLines,
            comparison);
    }

    /// <summary>Structure comparison result (task 4).</summary>
    public sealed record StructureComparison(int PassCount, int FailCount, IReadOnlyList<string> Failures)
    {
        public bool IsClean => FailCount == 0;
    }

    private static StructureComparison Compare(Vehicle legacy, Vehicle enhanced, Report report)
    {
        var pass = 0;
        var failures = new List<string>();

        void Check(bool ok, string what)
        {
            if (ok)
            {
                pass++;
                return;
            }

            failures.Add(what);
            report.Error("VF-ENH-200", $"Converted file differs from the Legacy source: {what}.", enhanced.Name);
        }

        Check(legacy.Skeleton.Count == enhanced.Skeleton.Count,
            $"bone count {legacy.Skeleton.Count} -> {enhanced.Skeleton.Count}");

        var legacyTris = legacy.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count));
        var enhancedTris = enhanced.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count));
        Check(legacyTris == enhancedTris, $"triangle count {legacyTris / 3} -> {enhancedTris / 3}");

        var legacyVerts = legacy.Parts.Sum(p => p.Meshes.Sum(m => m.Positions.Count));
        var enhancedVerts = enhanced.Parts.Sum(p => p.Meshes.Sum(m => m.Positions.Count));
        Check(legacyVerts == enhancedVerts, $"vertex count {legacyVerts} -> {enhancedVerts}");

        Check(legacy.Materials.Count == enhanced.Materials.Count,
            $"material/shader count {legacy.Materials.Count} -> {enhanced.Materials.Count}");

        // The shader set must survive: compare by name, not by slot index.
        var legacyShaders = legacy.Materials.Select(m => m.Source?.OriginalName ?? m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var enhancedShaders = enhanced.Materials.Select(m => m.Source?.OriginalName ?? m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var shader in legacyShaders)
        {
            if (!enhancedShaders.Contains(shader))
            {
                failures.Add($"shader '{shader}' is missing after conversion");
                report.Error("VF-ENH-201", $"Shader '{shader}' is missing after the conversion.", enhanced.Name);
            }
            else
            {
                pass++;
            }
        }

        // Textures: the converted YTD must carry the same names as the Legacy one.
        var legacyTextures = legacy.Textures.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var enhancedTextures = enhanced.Textures.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var texture in legacyTextures)
        {
            if (!enhancedTextures.Contains(texture))
            {
                failures.Add($"texture '{texture}' is missing after conversion");
                report.Error("VF-ENH-202", $"Texture '{texture}' is missing after the conversion.", enhanced.Name);
            }
            else
            {
                pass++;
            }
        }

        return new StructureComparison(pass, failures.Count, failures);
    }
}
#else
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

public sealed record EnhancedConversionResult(
    string YftPath,
    string? YtdPath,
    int LegacyYftVersion,
    int EnhancedYftVersion,
    IReadOnlyList<string> LogLines,
    EnhancedConversionService.StructureComparison Comparison);

public sealed class EnhancedConversionService
{
    public sealed record StructureComparison(int PassCount, int FailCount, IReadOnlyList<string> Failures)
    {
        public bool IsClean => FailCount == 0;
    }

    public EnhancedConversionResult Convert(string legacyYftPath, string outputDirectory, Report report, bool verbose = false)
    {
        report.Error("VF-RAGE-240", "This build has no CodeWalker reference (Enhanced conversion is unavailable).", legacyYftPath);
        throw new NotSupportedException("Enhanced conversion requires the local CodeWalker.Core reference with Gen9 support.");
    }
}
#endif
