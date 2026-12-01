#if RAGE_SUPPORT && RAGE_GEN9
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>Result of an SA → Enhanced chained conversion.</summary>
public sealed record SaToEnhancedResult(
    string YftPath,
    string? YtdPath,
    IReadOnlyList<string> PipelineLog,
    EnhancedConversionService.StructureComparison Comparison,
    IReadOnlyList<string> EnhancedChecks);

/// <summary>
/// M7 task 1: SA → Enhanced chain (decision D9): SA DFF/TXD → V Legacy
/// (M5 pipeline + template-merge writer) → Enhanced (M4 Gen9 converter),
/// validated by the Enhanced reader. A direct Enhanced writer is only built
/// if this chain proves lossy.
/// </summary>
public sealed class SaToEnhancedConversionService
{
    private readonly SaToLegacyConversionService _saToLegacy = new();
    private readonly EnhancedConversionService _legacyToEnhanced = new();

    public SaToEnhancedResult Convert(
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

        // 1. SA -> V Legacy (M5): full transform pipeline + template merge.
        var legacy = _saToLegacy.Convert(
            dffPath, outputDirectory, templateYftPath, profileName, overridesPath,
            report, outputName, verbose);

        // 2. Extra chain-specific checks (M7 task 1): what the Legacy → Enhanced
        //    converter may not handle on GENERATED data.
        var enhancedChecks = RunEnhancedInputChecks(report, dffPath);

        // 3. Legacy -> Enhanced (M4): Gen9 conversion + structural comparison.
        var enhanced = _legacyToEnhanced.Convert(legacy.YftPath, outputDirectory, report, verbose);

        var pipeline = new List<string>(legacy.TransformLog) { "LegacyToEnhanced" };
        return new SaToEnhancedResult(
            enhanced.YftPath, enhanced.YtdPath, pipeline, enhanced.Comparison, enhancedChecks);
    }

    /// <summary>
    /// Checks the SA source for the things the Gen9 converter handles
    /// differently (or not at all) on generated data: glass, damage parts,
    /// generated shaders. Warns; never blocks (per the M7 risk note, keep
    /// each feature bisectable).
    /// </summary>
    private static List<string> RunEnhancedInputChecks(Report report, string dffPath)
    {
        var checks = new List<string>();
        var vehicle = new VehicleForge.Formats.Rw.Dff.DffReader().Read(
            dffPath, new ReadOptions(), report);

        // Glass: the chain writes SA glass as a plain alpha-blended material;
        // CodeWalker's Gen9 converter has a glass-fragment fix (08 finding 1.13)
        // but it targets stock files, not generated ones.
        var glass = vehicle.Materials.Where(m => m.Role == MaterialRole.Glass).ToList();
        if (glass.Count > 0)
        {
            report.Warn("VF-SAE-301",
                $"{glass.Count} glass material(s) found; the Gen9 converter's glass handling is unproven on generated data — verify transparency in-game.",
                dffPath);
            checks.Add($"glass: {glass.Count} material(s) flagged");
        }

        // Damage: SA ships damaged parts as separate frames; the Legacy writer
        // writes them as intact geometry unless M7 damage generation handles them.
        var damaged = vehicle.Parts.Count(p => p.State == PartState.Damaged);
        if (damaged > 0)
        {
            report.Warn("VF-SAE-302",
                $"{damaged} damaged part(s) present in the SA source; damage detach behaviour is unverified in-game.",
                dffPath);
            checks.Add($"damage: {damaged} part(s) flagged");
        }

        // Generated shaders: the Legacy writer emits mapped V shaders; any that
        // the converter's remap table does not cover would lose parameters.
        var generated = vehicle.Materials
            .Where(m => m.Name.StartsWith("shader_", StringComparison.Ordinal))
            .ToList();
        if (generated.Count > 0)
        {
            report.Warn("VF-SAE-303",
                $"{generated.Count} material(s) carry generated shader names; check the shader remap warnings from the converter stage.",
                dffPath);
            checks.Add($"generated shaders: {generated.Count} material(s) flagged");
        }

        if (checks.Count == 0)
        {
            checks.Add("no glass / damage / generated-shader concerns detected");
        }

        return checks;
    }
}
#else
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

public sealed class SaToEnhancedConversionService
{
    public object Convert(string dffPath, string outputDirectory, string templateYftPath, string? profileName, string? overridesPath, Report report, string? outputName = null, bool verbose = false)
    {
        report.Error("VF-SAE-210", "This build has no CodeWalker reference (SA to Enhanced conversion is unavailable).");
        throw new NotSupportedException("SA to Enhanced conversion requires the local CodeWalker.Core reference.");
    }
}
#endif
