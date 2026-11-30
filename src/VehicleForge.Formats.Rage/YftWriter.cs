#if RAGE_SUPPORT
using System.Numerics;
using CodeWalker.GameFiles;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using IrBone = VehicleForge.Core.Ir.Bone;
using IrTexture = VehicleForge.Core.Ir.Texture;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Writes the neutral IR back to GTA V Legacy .yft/.ytd.
///
/// Strategy (documented fallback for R3 "writer too lossy"): the IR round-trip
/// is built on CodeWalker's own object model. The reader keeps the parsed
/// fragment alive on the vehicle (Extras "rage.fragment"); the writer patches
/// the in-memory fragment from the IR where the IR carries meaning (skeleton
/// transforms, mesh geometry) and re-serializes it. Everything the IR does not
/// model (physics, glass windows, cloth, shaders' raw parameter blocks) passes
/// through untouched, so a same-format round-trip changes nothing.
/// </summary>
public sealed class YftWriter : IVehicleWriter
{
    public bool CanWrite(Vehicle vehicle) => vehicle.Extras.ContainsKey("rage.fragment");

    public WriteResult Write(Vehicle vehicle, string outputDirectory, WriteOptions options, Report report)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(report);

        CodeWalkerRuntime.EnsureLoaded(report);

        if (vehicle.Extras["rage.fragment"] is not FragType fragment)
        {
            report.Error("VF-YFT-500", "The IR was not read from a YFT (no original fragment to patch).", vehicle.Name);
            throw new NotSupportedException("YFT writing currently requires a YFT-read IR (in-place patch mode).");
        }


        Directory.CreateDirectory(outputDirectory);

        PatchSkeleton(vehicle, fragment, report);
        PatchMeshes(vehicle, fragment, report);

        // This CodeWalker build writes only legacy (162) resources; the Gen9 flag
        // is M4 scope (that build of CodeWalker.Core has RpfManager.IsGen9).
        var bytes = new YftFile { Fragment = fragment }.Save();
        var outPath = Path.Combine(outputDirectory, vehicle.Name + ".yft");
        File.WriteAllBytes(outPath, bytes);
        report.Info("VF-YFT-510", $"Wrote {bytes.Length} bytes to '{outPath}'.", outPath);
        return new WriteResult(outPath);
    }

    private static void PatchSkeleton(Vehicle vehicle, FragType fragment, Report report)
    {
        var skeleton = fragment.Drawable?.Skeleton;
        var bones = skeleton?.Bones?.Items;
        if (bones is null || bones.Length != vehicle.Skeleton.Count)
        {
            report.Warn("VF-YFT-501", "Skeleton size differs between IR and fragment; skeleton left unchanged.", vehicle.Name);
            return;
        }

        // Restore the writer order: the reader recorded order[old] = new.
        var order = vehicle.Extras.TryGetValue("rage.boneOrder", out var o) && o is int[] arr ? arr : null;

        for (var newIndex = 0; newIndex < vehicle.Skeleton.Count; newIndex++)
        {
            var oldIndex = order is null ? newIndex : Array.IndexOf(order, newIndex);
            if (oldIndex < 0 || oldIndex >= bones.Length)
            {
                continue;
            }

            var irBone = vehicle.Skeleton[newIndex];
            var cwBone = bones[oldIndex];
            DecomposeLocal(irBone.LocalTransform, cwBone);
        }
    }

    private static void DecomposeLocal(Matrix4x4 local, CodeWalker.GameFiles.Bone cwBone)
    {
        // Extract translation, then rotation, then a uniform scale approximation.
        cwBone.Translation = new SharpDX.Vector3(local.M41, local.M42, local.M43);

        var upper = new Matrix4x4(
            local.M11, local.M12, local.M13, 0,
            local.M21, local.M22, local.M23, 0,
            local.M31, local.M32, local.M33, 0,
            0, 0, 0, 1);
        if (Matrix4x4.Decompose(upper, out var scale, out var rotation, out _))
        {
            cwBone.Rotation = new SharpDX.Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W);
            cwBone.Scale = new SharpDX.Vector3(scale.X, scale.Y, scale.Z);
        }
    }

    private static void PatchMeshes(Vehicle vehicle, FragType fragment, Report report)
    {
        // Mesh geometry patching from IR arrays: positions/normals/UVs are written
        // back through VertexData setters where the layout matches. Skinned
        // layouts (blend indices/weights) are preserved because the IR does not
        // model them (round-trip safety).
        var drawable = fragment.Drawable;
        var partByName = vehicle.Parts
            .Where(p => p.Meshes.Count > 0)
            .GroupBy(p => p.Name)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var model in drawable?.AllModels ?? [])
        {
            if (model?.Geometries is null)
            {
                continue;
            }

            var modelName = model.BoneIndex < vehicle.Skeleton.Count && model.BoneIndex >= 0
                ? vehicle.Skeleton[model.BoneIndex].Name
                : null;
            if (modelName is null || !partByName.TryGetValue(modelName, out var part))
            {
                continue;
            }

            var meshes = part.Meshes.OrderBy(m => m.Name).ToList();
            for (var gi = 0; gi < model.Geometries.Length && gi < meshes.Count; gi++)
            {
                PatchGeometry(model.Geometries[gi], meshes[gi], report);
            }
        }
    }

    private static void PatchGeometry(DrawableGeometry geometry, Mesh mesh, Report report)
    {
        var vd = geometry.VertexBuffer?.Data1 ?? geometry.VertexBuffer?.Data2;
        if (vd is null)
        {
            return;
        }

        var letters = YftReader.VertexLetters(vd.VertexType);
        var normalIndex = letters.Contains('N') ? letters.IndexOf('N') : -1;
        var texIndex = letters.Contains('T') ? letters.IndexOf('T') : -1;
        var count = (int)vd.VertexCount;

        if (mesh.Positions.Count != count)
        {
            report.Warn("VF-YFT-502", $"Mesh '{mesh.Name}' vertex count differs ({mesh.Positions.Count} vs {count}); geometry left unchanged.", mesh.Name);
            return;
        }

        for (var i = 0; i < count; i++)
        {
            var p = mesh.Positions[i];
            vd.SetVector3(i, 0, new SharpDX.Vector3(p.X, p.Y, p.Z));
            if (normalIndex >= 0 && mesh.Normals is { } n && n.Count > i)
            {
                var nv = n[i];
                vd.SetVector3(i, normalIndex, new SharpDX.Vector3(nv.X, nv.Y, nv.Z));
            }

            if (texIndex >= 0 && mesh.UV0 is { } u && u.Count > i)
            {
                var uv = u[i];
                vd.SetVector2(i, texIndex, new SharpDX.Vector2(uv.X, uv.Y));
            }
        }
    }
}
#else
using VehicleForge.Core;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>Stub used when the build has no local CodeWalker reference.</summary>
public sealed class YftWriter : IVehicleWriter
{
    public bool CanWrite(Vehicle vehicle) => false;

    public WriteResult Write(Vehicle vehicle, string outputDirectory, WriteOptions options, Report report)
    {
        report.Error("VF-RAGE-220", "This build has no CodeWalker reference (.yft writing is unavailable).", vehicle.Name);
        throw new NotSupportedException("YFT writing requires the local CodeWalker.Core reference.");
    }
}
#endif
