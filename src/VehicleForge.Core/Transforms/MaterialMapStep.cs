using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// Task 4 (MaterialMap): detect paint, glass, light, tyre, chrome and generic roles
/// from the SA signals (marker colours, texture names, alpha), then assign the V shader
/// per role. The shader assignment is recorded as Extras "v.shaderMap" for the Rage
/// writer (the IR stays format-neutral: Role/PaintChannel carry the semantics).
/// </summary>
public sealed class MaterialMapStep : ITransformStep
{
    public string Name => "MaterialMap";

    /// <summary>V shader by IR material role (per 03-format-reference mapping table).</summary>
    public static string ShaderFor(Material material) => material.Role switch
    {
        MaterialRole.PaintPrimary => "vehicle_paint1",
        MaterialRole.PaintSecondary => "vehicle_paint2",
        MaterialRole.Glass => "vehicle_vehglass",
        MaterialRole.Tyre => "vehicle_tire",
        MaterialRole.Light => "vehicle_lightsemissive",
        MaterialRole.Chrome => "vehicle_chrome",
        MaterialRole.Interior => "vehicle_interior2",
        _ => "vehicle_mesh",
    };

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // material name -> shader
        var byIndex = new string[vehicle.Materials.Count];
        for (var i = 0; i < vehicle.Materials.Count; i++)
        {
            var material = vehicle.Materials[i];
            RefineRole(material, report);
            byIndex[i] = ShaderFor(material);
            map[material.Name] = byIndex[i];
        }

        vehicle.Extras["v.shaderMap"] = map;

        // SA material names repeat across roles ("material:vehiclegrunge256" is both the
        // primary and the secondary paint, "material:vehiclelights128" is both a plain
        // and a marker-coloured light), so writers must resolve shaders by index.
        vehicle.Extras["v.shaderByIndex"] = byIndex;

        var counts = vehicle.Materials.GroupBy(m => m.Role).OrderBy(g => g.Key);
        report.Info("VF-MAT-310",
            $"Materials mapped: {string.Join(", ", counts.Select(g => $"{g.Key}×{g.Count()}"))}.");
        return vehicle;
    }

    /// <summary>
    /// The SA reader classifies the marker colours already; refine from texture names
    /// and alpha for the roles the colours do not cover (glass, tyre, chrome, interior).
    /// </summary>
    private static void RefineRole(Material material, Report report)
    {
        // Marker-colour roles (paint/light) from the reader are authoritative.
        if (material.Role is MaterialRole.PaintPrimary or MaterialRole.PaintSecondary or MaterialRole.Light)
        {
            return;
        }

        // Safety net: the colour classification normally happens in the DFF reader
        // (marker colours); IR built by other paths (synthetic, tests) gets it here.
        if (material.Role == MaterialRole.Generic)
        {
            var (role, _) = ClassifyColour(material.BaseColor);
            if (role is MaterialRole.PaintPrimary or MaterialRole.PaintSecondary or MaterialRole.Light)
            {
                material.Role = role;
                return;
            }
        }

        var diffuse = material.Textures.Diffuse ?? string.Empty;

        if (material.Role == MaterialRole.Generic)
        {
            if (IsGlass(material, diffuse))
            {
                material.Role = MaterialRole.Glass;
            }
            else if (diffuse.Contains("tyre", StringComparison.OrdinalIgnoreCase)
                || diffuse.Contains("tire", StringComparison.OrdinalIgnoreCase)
                || diffuse.Contains("vehicletyres", StringComparison.OrdinalIgnoreCase))
            {
                material.Role = MaterialRole.Tyre;
            }
            else if (diffuse.Contains("chrome", StringComparison.OrdinalIgnoreCase))
            {
                material.Role = MaterialRole.Chrome;
            }
            else if (diffuse.Contains("seat", StringComparison.OrdinalIgnoreCase)
                || diffuse.Contains("interior", StringComparison.OrdinalIgnoreCase)
                || diffuse.Contains("dial", StringComparison.OrdinalIgnoreCase))
            {
                material.Role = MaterialRole.Interior;
            }
        }

        // The SA "material:0" placeholder slot (black, no texture, no real name)
        // renders nothing in the game: mark it Misc so it maps to nothing visible.
        // Paint/light marker colours stay authoritative (checked above).
        if (material.Role is MaterialRole.Generic or MaterialRole.Misc
            && material.Name.StartsWith("material:", StringComparison.Ordinal)
            && material.Textures.Diffuse is null)
        {
            material.Role = MaterialRole.Misc;
        }
    }

    private static bool IsGlass(Material material, string diffuse) =>
        material.Flags.HasFlag(MaterialFlags.AlphaBlend)
        || diffuse.Contains("shatter", StringComparison.OrdinalIgnoreCase)
        || diffuse.Contains("window", StringComparison.OrdinalIgnoreCase)
        || diffuse.Contains("windscreen", StringComparison.OrdinalIgnoreCase)
        || diffuse.Contains("glass", StringComparison.OrdinalIgnoreCase);

    /// <summary>SA marker-colour classification (same values as the DFF reader).</summary>
    private static (MaterialRole Role, PaintChannel Channel) ClassifyColour(Vector4 colour)
    {
        var (r, g, b) = ((byte)MathF.Round(colour.X * 255f), (byte)MathF.Round(colour.Y * 255f), (byte)MathF.Round(colour.Z * 255f));
        return (r, g, b) switch
        {
            (60, 255, 0) => (MaterialRole.PaintPrimary, PaintChannel.Primary),
            (255, 0, 175) => (MaterialRole.PaintSecondary, PaintChannel.Secondary),
            (255, 175, 0) or (0, 255, 200) or (185, 255, 0) or (255, 60, 0) => (MaterialRole.Light, PaintChannel.None),
            _ => (MaterialRole.Generic, PaintChannel.None),
        };
    }
}
