using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// Task 6 (CollisionBuild, simplified): oriented box bounds from the SA COL when
/// present (spheres + boxes read by the M1 reader), else per-part oriented boxes
/// estimated from the mesh bounds; wheel bounds as spheres; mass-centre estimate.
/// Everything is kept simple on purpose — the template's physics blocks stay in place
/// (template-merge), this only rebuilds the bound boxes the IR understands.
/// </summary>
public sealed class CollisionBuildStep : ITransformStep
{
    public string Name => "CollisionBuild";

    private readonly VehicleProfile _profile;

    public CollisionBuildStep(VehicleProfile profile)
    {
        _profile = profile;
    }

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        var collision = vehicle.Collision ??= new CollisionSet { Source = vehicle.Source };

        // SA COL boxes/spheres are already in vehicle space; keep them.
        if (collision.Boxes.Count > 0 || collision.Spheres.Count > 0)
        {
            report.Info("VF-COL-310",
                $"Collision from SA COL: {collision.Boxes.Count} boxes, {collision.Spheres.Count} spheres kept as-is.");
        }

        // Body box: the whole-vehicle bounds, axis-aligned (simple, safe).
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var part in vehicle.Parts.Where(p => p.State == PartState.Intact && !IsWheelPart(p)))
        {
            foreach (var mesh in part.Meshes)
            {
                foreach (var p in mesh.Positions)
                {
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
        }

        if (min.X <= max.X)
        {
            var center = (min + max) / 2f;
            var half = (max - min) / 2f;
            collision.Boxes.Add(new CollisionBox(center, half, Vector3.Zero, "metal", 0));
            report.Info("VF-COL-311",
                $"Body bound box: center ({center.X:F2}, {center.Y:F2}, {center.Z:F2}), half extents ({half.X:F2}, {half.Y:F2}, {half.Z:F2}).");

            // Mass centre estimate: geometric centre, slightly lowered (engine weight).
            vehicle.Extras["v.massCentre"] = new Vector3(center.X, center.Y, center.Z - half.Z * 0.1f);
        }

        // Wheel bounds: spheres at the wheel positions from the rig.
        if (vehicle.Extras.TryGetValue("v.rig", out var rigObj) && rigObj is VBoneRig rig)
        {
            foreach (var (bone, position) in rig.WheelPositions)
            {
                collision.Spheres.Add(new CollisionSphere(position, _profile.WheelRadius, "tyre", 0));
            }

            report.Info("VF-COL-312", $"Wheel bounds: {rig.WheelPositions.Count} spheres of radius {_profile.WheelRadius:F2}.");
        }

        return vehicle;
    }

    private static bool IsWheelPart(Part part) =>
        part.SemanticTag is SemanticTag.Wheel or SemanticTag.WheelFrontLeft or SemanticTag.WheelFrontRight
            or SemanticTag.WheelRearLeft or SemanticTag.WheelRearRight or SemanticTag.WheelSpare;
}
