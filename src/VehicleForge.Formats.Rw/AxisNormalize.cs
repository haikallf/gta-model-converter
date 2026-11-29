using System.Numerics;
using VehicleForge.Core.Ir;

namespace VehicleForge.Formats.Rw;

/// <summary>
/// Normalizes SA/RenderWare coordinates into the IR convention:
/// right-handed, Z-up, metres. SA RW geometry is already RH/Z-up/metres, so the
/// transform is identity for position; this class remains the single place to
/// change if a source format differs.
/// </summary>
public static class AxisNormalize
{
    /// <summary>Identity for SA sources; kept explicit for testing (R12).</summary>
    public static readonly Matrix4x4 SaToIr = Matrix4x4.Identity;

    /// <summary>glTF is right-handed Y-up: Z-up IR → Y-up glTF.</summary>
    public static readonly Matrix4x4 IrToGltf = Matrix4x4.CreateRotationX(MathF.PI / -2f);

    /// <summary>Transforms every vertex and frame matrix of the vehicle from SA convention to IR.</summary>
    public static void Normalize(Vehicle vehicle)
    {
        if (SaToIr == Matrix4x4.Identity)
        {
            return; // SA is already the IR convention
        }

        foreach (var part in vehicle.Parts)
        {
            foreach (var mesh in part.Meshes)
            {
                for (var i = 0; i < mesh.Positions.Count; i++)
                {
                    mesh.Positions[i] = Vector3.Transform(mesh.Positions[i], SaToIr);
                }

                if (mesh.Normals is not null)
                {
                    for (var i = 0; i < mesh.Normals.Count; i++)
                    {
                        mesh.Normals[i] = Vector3.Normalize(Vector3.TransformNormal(mesh.Normals[i], SaToIr));
                    }
                }
            }
        }

        foreach (var bone in vehicle.Skeleton)
        {
            bone.LocalTransform = SaToIr * bone.LocalTransform;
        }
    }
}
