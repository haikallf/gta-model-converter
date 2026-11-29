using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Validation;

/// <summary>Checks the IR invariants from 02-ir-spec on a produced vehicle.</summary>
public static class IrValidator
{
    public static void Validate(Vehicle vehicle, Report report)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(report);

        ValidateSkeleton(vehicle, report);
        ValidateParts(vehicle, report);
        ValidateMaterials(vehicle, report);
        ValidateTextures(vehicle, report);
    }

    private static void ValidateSkeleton(Vehicle vehicle, Report report)
    {
        var count = vehicle.Skeleton.Count;
        if (count > 1_000)
        {
            report.Warn("VF-IR-001", $"Unusually large skeleton ({count} bones); check the reader.");
        }

        for (var i = 0; i < count; i++)
        {
            var bone = vehicle.Skeleton[i];
            if (bone.ParentIndex >= count)
            {
                report.Error("VF-IR-101", $"Bone '{bone.Name}' has parent index {bone.ParentIndex} out of range ({count}).", bone.Name);
            }
            else if (bone.ParentIndex >= i)
            {
                report.Error("VF-IR-102", $"Bone '{bone.Name}' at index {i} references parent index {bone.ParentIndex}; parents must come before children.", bone.Name);
            }
        }

        // Invariant 2: acyclic (guaranteed by ordering; walk-up as a double check).
        for (var i = 0; i < count; i++)
        {
            var depth = 0;
            var node = i;
            while (node != -1)
            {
                if (depth++ > count)
                {
                    report.Error("VF-IR-103", $"Cycle detected in skeleton at bone '{vehicle.Skeleton[i].Name}'.", vehicle.Skeleton[i].Name);
                    break;
                }

                node = vehicle.Skeleton[node].ParentIndex;
            }
        }
    }

    private static void ValidateParts(Vehicle vehicle, Report report)
    {
        foreach (var part in vehicle.Parts)
        {
            if (part.BoneIndex >= vehicle.Skeleton.Count)
            {
                report.Error("VF-IR-110", $"Part '{part.Name}' references bone index {part.BoneIndex} out of range.", part.Name);
            }

            foreach (var mesh in part.Meshes)
            {
                if (mesh.MaterialIndex < -1 || mesh.MaterialIndex >= vehicle.Materials.Count)
                {
                    report.Error("VF-IR-111", $"Mesh '{mesh.Name}' references material index {mesh.MaterialIndex} out of range ({vehicle.Materials.Count}).", mesh.Name);
                }

                var vertexCount = mesh.Positions.Count;
                if (vertexCount == 0)
                {
                    report.Warn("VF-IR-112", $"Mesh '{mesh.Name}' has no vertices.", mesh.Name);
                }

                if (mesh.Normals is { } normals && normals.Count != vertexCount)
                {
                    report.Error("VF-IR-113", $"Mesh '{mesh.Name}' normals count {normals.Count} != vertex count {vertexCount}.", mesh.Name);
                }

                if (mesh.Colors is { } colors && colors.Count != vertexCount)
                {
                    report.Error("VF-IR-114", $"Mesh '{mesh.Name}' colors count {colors.Count} != vertex count {vertexCount}.", mesh.Name);
                }

                if (mesh.UV0 is { } uv0 && uv0.Count != vertexCount)
                {
                    report.Error("VF-IR-115", $"Mesh '{mesh.Name}' UV0 count {uv0.Count} != vertex count {vertexCount}.", mesh.Name);
                }

                if (mesh.UV1 is { } uv1 && uv1.Count != vertexCount)
                {
                    report.Error("VF-IR-116", $"Mesh '{mesh.Name}' UV1 count {uv1.Count} != vertex count {vertexCount}.", mesh.Name);
                }

                if (mesh.Indices.Count % 3 != 0)
                {
                    report.Error("VF-IR-117", $"Mesh '{mesh.Name}' index count {mesh.Indices.Count} is not a multiple of 3.", mesh.Name);
                }

                for (var k = 0; k < mesh.Indices.Count; k++)
                {
                    var index = mesh.Indices[k];
                    if (index < 0 || index >= vertexCount)
                    {
                        report.Error("VF-IR-118", $"Mesh '{mesh.Name}' index {index} at position {k} out of vertex range (0..{vertexCount - 1}).", mesh.Name);
                        break;
                    }
                }
            }
        }
    }

    private static void ValidateMaterials(Vehicle vehicle, Report report)
    {
        var textureNames = vehicle.Textures.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var material in vehicle.Materials)
        {
            foreach (var name in material.Textures.Names)
            {
                if (!textureNames.Contains(name))
                {
                    report.Warn("VF-IR-120", $"Material '{material.Name}' references texture '{name}' not present in the texture set.", material.Name);
                }
            }
        }
    }

    private static void ValidateTextures(Vehicle vehicle, Report report)
    {
        foreach (var texture in vehicle.Textures)
        {
            var expected = texture.Width * texture.Height * 4;
            if (texture.Pixels.Length != expected)
            {
                report.Error("VF-IR-130", $"Texture '{texture.Name}' pixel buffer length {texture.Pixels.Length} != {expected} for {texture.Width}x{texture.Height} RGBA8.", texture.Name);
            }
        }
    }
}
