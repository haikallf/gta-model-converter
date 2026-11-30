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
}
#endif
