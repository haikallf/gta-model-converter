#if RAGE_SUPPORT
using CodeWalker.GameFiles;
using VehicleForge.Core;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Structural checks on a written .yft that the IR does not model: the skinned
/// vertex data (blend weights, blend indices, vertex colour) and the geometry's
/// bone palette. These are what decide whether the vehicle renders at all
/// (M5 game test 2026-12-01: missing blend data ⇒ invisible car).
/// </summary>
public static class YftGeometryChecks
{
    public sealed record GeometryInfo(
        int VertexCount,
        int IndexCount,
        int BonePaletteCount,
        byte[] BlendWeights,
        byte[] BlendIndices,
        byte[] VertexColour,
        string Layout);

    /// <summary>Reads the raw geometry data of a .yft (no IR involved).</summary>
    public static List<GeometryInfo> ReadGeometries(string yftPath, Report report)
    {
        var result = new List<GeometryInfo>();
        var bytes = File.ReadAllBytes(yftPath);
        var (entry, data, version) = ResourceFile.ReadVersioned(bytes, YftReader.LegacyVersion);

        // Enhanced resources must be read with CodeWalker's Gen9 flag set.
        var isEnhanced = version == EnhancedConverter.EnhancedYftVersion;
        var previous = YftReader.ReadGen9Flag();
        if (isEnhanced)
        {
            YftReader.SetGen9Flag(true);
        }

        YftFile yft;
        try
        {
            yft = new YftFile();
            yft.Load(data, entry);
        }
        finally
        {
            YftReader.SetGen9Flag(previous);
        }

        var drawable = yft.Fragment?.Drawable;
        if (drawable?.DrawableModels?.High is null)
        {
            report.Warn("VF-YGC-300", $"'{yftPath}' has no high-LOD drawable models.");
            return result;
        }

        foreach (var model in drawable.DrawableModels.High)
        {
            foreach (var geometry in model?.Geometries ?? [])
            {
                var vd = geometry?.VertexBuffer?.Data1 ?? geometry?.VertexBuffer?.Data2;
                var info = vd?.Info;
                var flags = info?.Flags ?? 0;
                var weights = ComponentBytes(vd, flags, VertexSemantics.BlendWeights);
                var indices = ComponentBytes(vd, flags, VertexSemantics.BlendIndices);
                var colour = ComponentBytes(vd, flags, VertexSemantics.Colour0);
                var layout = "";
                foreach (var ch in (vd?.VertexType ?? default).ToString())
                {
                    if (ch is 'P' or 'B' or 'N' or 'C' or 'T' or 'X')
                    {
                        layout += ch;
                    }
                }

                result.Add(new GeometryInfo(
                    geometry?.VerticesCount ?? 0,
                    (int)(geometry?.IndicesCount ?? 0),
                    geometry?.BoneIds?.Length ?? 0,
                    weights,
                    indices,
                    colour,
                    layout));
            }
        }

        return result;
    }

    public sealed record LodSummary(string Lod, int GeometryCount, int Triangles, int MaxShaderId);

    public sealed record DrawableSummary(List<LodSummary> Lods, int ShaderCount, float BoundsMinZ, float BoundsMaxZ);

    /// <summary>Per-LOD geometry/triangle/shader-id summary plus the drawable's shader count and bounds.</summary>
    public static DrawableSummary ReadDrawableSummary(string yftPath, Report report)
    {
        var bytes = File.ReadAllBytes(yftPath);
        var (entry, data, version) = ResourceFile.ReadVersioned(bytes, YftReader.LegacyVersion);
        var isEnhanced = version == EnhancedConverter.EnhancedYftVersion;
        var previous = YftReader.ReadGen9Flag();
        if (isEnhanced)
        {
            YftReader.SetGen9Flag(true);
        }

        YftFile yft;
        try
        {
            yft = new YftFile();
            yft.Load(data, entry);
        }
        finally
        {
            YftReader.SetGen9Flag(previous);
        }

        var drawable = yft.Fragment?.Drawable;
        var lods = new List<LodSummary>();
        var sets = new (string Name, DrawableModel[]? Models)[]
        {
            ("high", drawable?.DrawableModels?.High),
            ("med", drawable?.DrawableModels?.Med),
            ("low", drawable?.DrawableModels?.Low),
            ("vlow", drawable?.DrawableModels?.VLow),
        };
        foreach (var (name, models) in sets)
        {
            var geometries = (models ?? []).SelectMany(m => m?.Geometries ?? []).Where(g => g is not null).ToList();
            lods.Add(new LodSummary(
                name,
                geometries.Count,
                geometries.Sum(g => (int)g.TrianglesCount),
                geometries.Count == 0 ? -1 : geometries.Max(g => (int)g.ShaderID)));
        }

        return new DrawableSummary(
            lods,
            drawable?.ShaderGroup?.Shaders?.data_items?.Length ?? 0,
            drawable?.BoundingBoxMin.Z ?? 0f,
            drawable?.BoundingBoxMax.Z ?? 0f);
    }

    public sealed record ChildGeometrySummary(int ChildGeometryCount, int ChildMaxShaderId, int ShaderCount);

    /// <summary>
    /// The shader names the wheel child (the physics child bound to the wheel_lf bone)
    /// draws with, one per geometry of its High LOD.
    /// </summary>
    /// <remarks>
    /// The game renders the wheel child through the vehicle_tire shader only: a wheel
    /// part on any other shader (vehicle_mesh / vehicle_interior2) is not drawn at all
    /// in-game, which made the rims and hubs invisible (verified M5 against the stock
    /// sultan and ten reference mod cars, which all use vehicle_tire for the wheel).
    /// </remarks>
    public static IReadOnlyList<string> ReadWheelShaderNames(string yftPath, Report report)
    {
        var bytes = File.ReadAllBytes(yftPath);
        var (entry, data, version) = ResourceFile.ReadVersioned(bytes, YftReader.LegacyVersion);
        var isEnhanced = version == EnhancedConverter.EnhancedYftVersion;
        var previous = YftReader.ReadGen9Flag();
        if (isEnhanced)
        {
            YftReader.SetGen9Flag(true);
        }

        YftFile yft;
        try
        {
            yft = new YftFile();
            yft.Load(data, entry);
        }
        finally
        {
            YftReader.SetGen9Flag(previous);
        }

        var fragment = yft.Fragment;
        var shaders = fragment?.Drawable?.ShaderGroup?.Shaders?.data_items ?? [];
        var wheelBoneTag = fragment?.Drawable?.Skeleton?.Bones?.Items?
            .FirstOrDefault(b => string.Equals(b.Name, "wheel_lf", StringComparison.OrdinalIgnoreCase))?.Tag;

        var names = new List<string>();
        foreach (var child in Children(fragment))
        {
            if (wheelBoneTag is not { } tag || child.OwnerFragmentPhys?.BoneTag != tag)
            {
                continue;
            }

            foreach (var geometry in child.DrawableModels?.High?.FirstOrDefault()?.Geometries ?? [])
            {
                var shaderId = geometry.ShaderID;
                names.Add(shaderId < shaders.Length
                    ? YftReader.ResolveShaderName(shaders[shaderId].Name)
                    : "<out of range>");
            }
        }

        return names;
    }

    /// <summary>Shader id range check over the fragment's physics child drawables.</summary>
    public static ChildGeometrySummary ReadChildGeometrySummary(string yftPath, Report report)
    {
        var bytes = File.ReadAllBytes(yftPath);
        var (entry, data, version) = ResourceFile.ReadVersioned(bytes, YftReader.LegacyVersion);
        var isEnhanced = version == EnhancedConverter.EnhancedYftVersion;
        var previous = YftReader.ReadGen9Flag();
        if (isEnhanced)
        {
            YftReader.SetGen9Flag(true);
        }

        YftFile yft;
        try
        {
            yft = new YftFile();
            yft.Load(data, entry);
        }
        finally
        {
            YftReader.SetGen9Flag(previous);
        }

        var shaderCount = yft.Fragment?.Drawable?.ShaderGroup?.Shaders?.data_items?.Length ?? 0;
        var count = 0;
        var maxId = -1;
        foreach (var child in Children(yft.Fragment))
        {
            foreach (var model in child.AllModels ?? [])
            {
                foreach (var geometry in model?.Geometries ?? [])
                {
                    count++;
                    maxId = Math.Max(maxId, (int)geometry.ShaderID);
                }
            }
        }

        return new ChildGeometrySummary(count, maxId, shaderCount);
    }

    private static IEnumerable<CodeWalker.GameFiles.FragDrawable> Children(FragType? fragment)
    {
        var lodGroup = fragment?.PhysicsLODGroup;
        if (lodGroup is null)
        {
            yield break;
        }

        foreach (var lod in new[] { lodGroup.PhysicsLOD1, lodGroup.PhysicsLOD2, lodGroup.PhysicsLOD3 })
        {
            if (lod?.Children?.data_items is not { } children)
            {
                continue;
            }

            foreach (var child in children)
            {
                if (child?.Drawable1 is { } d1)
                {
                    yield return d1;
                }

                if (child?.Drawable2 is { } d2)
                {
                    yield return d2;
                }
            }
        }

        if (fragment?.DrawableArray?.data_items is { } array)
        {
            foreach (var child in array)
            {
                if (child is not null)
                {
                    yield return child;
                }
            }
        }
    }

    private static byte[] ComponentBytes(VertexData? data, uint flags, VertexSemantics semantic)
    {
        if (data?.Info is null || data.VertexBytes is null)
        {
            return [];
        }

        var bit = (int)semantic;
        if (((flags >> bit) & 1) != 1)
        {
            return [];
        }

        var offset = data.Info.GetComponentOffset(bit);
        if (offset + 4 > data.VertexBytes.Length)
        {
            return [];
        }

        return data.VertexBytes.Skip(offset).Take(4).ToArray();
    }
}
#else
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>Stub used when the build has no local CodeWalker reference.</summary>
public static class YftGeometryChecks
{
    public sealed record GeometryInfo(
        int VertexCount,
        int IndexCount,
        int BonePaletteCount,
        byte[] BlendWeights,
        byte[] BlendIndices,
        byte[] VertexColour,
        string Layout);

    public static List<GeometryInfo> ReadGeometries(string yftPath, Report report)
    {
        report.Error("VF-YGC-200", "This build has no CodeWalker reference (geometry checks are unavailable).");
        return [];
    }

    public sealed record LodSummary(string Lod, int GeometryCount, int Triangles, int MaxShaderId);

    public sealed record DrawableSummary(List<LodSummary> Lods, int ShaderCount, float BoundsMinZ, float BoundsMaxZ);

    public static DrawableSummary ReadDrawableSummary(string yftPath, Report report)
    {
        report.Error("VF-YGC-200", "This build has no CodeWalker reference (geometry checks are unavailable).");
        return new DrawableSummary([], 0, 0, 0);
    }

    public sealed record ChildGeometrySummary(int ChildGeometryCount, int ChildMaxShaderId, int ShaderCount);

    public static ChildGeometrySummary ReadChildGeometrySummary(string yftPath, Report report)
    {
        report.Error("VF-YGC-200", "This build has no CodeWalker reference (geometry checks are unavailable).");
        return new ChildGeometrySummary(0, -1, 0);
    }
}
#endif
