using System.Text;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Reporting;

/// <summary>
/// M7 task 8: per-vehicle quality report. Summarises what was GENERATED
/// versus CONVERTED: textures (normal/spec/interior from the generators),
/// LOD levels, glass parts, damage parts, interior placeholders — from the
/// IR and the Extras the transform pipeline recorded. Written as markdown
/// next to the output files.
/// </summary>
public static class QualityReport
{
    public sealed record Summary(
        string VehicleName,
        int ConvertedTextures,
        int GeneratedTextures,
        IReadOnlyList<string> GeneratedTextureNames,
        int LodLevels,
        int GlassParts,
        int GlassTriangles,
        int DamagedParts,
        int InteriorParts,
        int TotalTriangles);

    /// <summary>Collects the generated-vs-converted summary from a converted vehicle IR.</summary>
    public static Summary Collect(Vehicle vehicle)
    {
        ArgumentNullException.ThrowIfNull(vehicle);

        var generated = vehicle.Extras.TryGetValue("generated.textures", out var genObj)
            && genObj is List<string> names ? names : [];
        var glass = vehicle.Extras.TryGetValue("v.glass", out var glassObj)
            && glassObj is List<Dictionary<string, object>> glassParts ? glassParts : [];
        var damaged = vehicle.Extras.TryGetValue("v.damagedChildren", out var damObj)
            && damObj is int damagedChildren ? damagedChildren : 0;

        var lodLevels = vehicle.Parts
            .SelectMany(p => p.Meshes)
            .Select(m => m.LodLevel)
            .DefaultIfEmpty(0)
            .Max();

        return new Summary(
            vehicle.Name,
            vehicle.Textures.Count - generated.Count,
            generated.Count,
            generated,
            lodLevels + 1,
            glass.Count,
            glass.Sum(g => g.TryGetValue("triangles", out var t) && t is int triangles ? triangles : 0),
            damaged,
            vehicle.Parts.Count(p => p.Name.StartsWith("vf_", StringComparison.Ordinal)),
            vehicle.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count)) / 3);
    }

    /// <summary>Writes the summary as a markdown quality report.</summary>
    public static string WriteMarkdown(Summary summary, Report report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Quality report: {summary.VehicleName}");
        sb.AppendLine();
        sb.AppendLine("Generated (authored heuristics) versus converted (from the SA source):");
        sb.AppendLine();
        sb.AppendLine("| Aspect | Value |");
        sb.AppendLine("|---|---|");
        sb.AppendLine($"| Converted textures | {summary.ConvertedTextures} |");
        sb.AppendLine($"| Generated textures | {summary.GeneratedTextures} |");
        sb.AppendLine($"| LOD levels | {summary.LodLevels} |");
        sb.AppendLine($"| Glass parts / triangles | {summary.GlassParts} / {summary.GlassTriangles} |");
        sb.AppendLine($"| Damage parts filled | {summary.DamagedParts} |");
        sb.AppendLine($"| Interior placeholder parts | {summary.InteriorParts} |");
        sb.AppendLine($"| Total triangles | {summary.TotalTriangles} |");
        sb.AppendLine();

        if (summary.GeneratedTextureNames.Count > 0)
        {
            sb.AppendLine("Generated maps:");
            foreach (var name in summary.GeneratedTextureNames)
            {
                sb.AppendLine($"- `{name}`");
            }

            sb.AppendLine();
        }

        sb.AppendLine("Report entries: ");
        foreach (var entry in report.Entries.Where(e => e.Severity is Severity.Warning or Severity.Error))
        {
            sb.AppendLine($"- **{entry.Severity}** {entry.Code}: {entry.Message}");
        }

        return sb.ToString();
    }
}
