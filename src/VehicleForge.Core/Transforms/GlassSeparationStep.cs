using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// M7 task 4: glass separation. Ensures every glass-role material is fully
/// set up for the V pipeline: alpha-blend flag (transparency), the vehglass
/// shader route (via the MaterialMap role), and a per-vehicle glass report
/// (Extras "v.glass") for the quality report: which parts carry glass, how
/// many triangles, and whether a windscreen/window bone exists to attach
/// break data to. The writer's template keeps its VehicleGlassWindows block,
/// so breakability follows the window bones that survive the template merge.
/// </summary>
public sealed class GlassSeparationStep : ITransformStep
{
    public string Name => "GlassSeparation";

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        var glassMaterials = new HashSet<int>(
            vehicle.Materials
                .Select((m, i) => (m, i))
                .Where(x => x.m.Role == MaterialRole.Glass)
                .Select(x => x.i));

        if (glassMaterials.Count == 0)
        {
            report.Info("VF-GLS-301", "No glass materials found; nothing to separate.");
            vehicle.Extras["v.glass"] = new List<Dictionary<string, object>>();
            return vehicle;
        }

        // Transparency: glass renders alpha-blended (the SA reader usually sets
        // this from the material's alpha; enforce it for every glass role).
        foreach (var i in glassMaterials)
        {
            vehicle.Materials[i].Flags |= MaterialFlags.AlphaBlend;
            vehicle.Materials[i].Flags &= ~MaterialFlags.AlphaTest;
        }

        // Per-part glass report: meshes that use a glass material.
        var glassParts = new List<Dictionary<string, object>>();
        foreach (var part in vehicle.Parts)
        {
            var glassTriangles = part.Meshes
                .Where(m => m.MaterialIndex >= 0 && glassMaterials.Contains(m.MaterialIndex))
                .Sum(m => m.Indices.Count / 3);
            if (glassTriangles > 0)
            {
                glassParts.Add(new Dictionary<string, object>
                {
                    ["part"] = part.Name,
                    ["triangles"] = glassTriangles,
                    ["state"] = part.State.ToString().ToLowerInvariant(),
                });
            }
        }

        // A window bone to hang break data on: the template merge preserves
        // bone names, so a semantic Windscreen/Window bone means the V
        // VehicleGlassWindows block has a target.
        var windowBone = vehicle.Skeleton.FirstOrDefault(b =>
            b.SemanticTag is SemanticTag.Windscreen or SemanticTag.WindowRear);
        if (windowBone is null)
        {
            report.Warn("VF-GLS-302",
                "No windscreen/window bone in the IR; the template's glass-window block keeps its own bones (breakability follows the template).",
                vehicle.Name);
        }

        vehicle.Extras["v.glass"] = glassParts;
        report.Info("VF-GLS-303",
            $"Glass separated: {glassMaterials.Count} material(s), {glassParts.Count} part(s), {glassParts.Sum(p => (int)p["triangles"])} triangles, alpha-blend enforced.");
        return vehicle;
    }
}
