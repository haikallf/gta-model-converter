using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Mapping;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// Task 3 (RigBuild): build the V skeleton from the profile using SA frame positions.
///
/// Template-merge strategy: a stock V vehicle YFT is the structural template (handled
/// by the Rage writer); this step only computes the IR-side facts the writer needs —
/// the SA frame world transforms, mapped V bone names, pivots (door/bonnet hinges),
/// and the bone binding of parts. The writer merges them into the template skeleton.
/// </summary>
public sealed class RigBuildStep : ITransformStep
{
    public string Name => "RigBuild";

    private readonly VehicleProfile _profile;
    private readonly FrameMapTable _table;

    public RigBuildStep(VehicleProfile profile, FrameMapTable table)
    {
        _profile = profile;
        _table = table;
    }

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        // World transforms of the SA frames (the frame hierarchy is flat-ish but parents exist).
        var world = ComputeWorldTransforms(vehicle);

        // The rig: for each IR bone, the V bone name it maps to (or null = keep as Misc
        // with its own name). Extras "v.rig" carries this for the Rage writer.
        var rig = new VBoneRig();
        foreach (var bone in vehicle.Skeleton)
        {
            string? vBone = null;
            if (_table.TryGetMapping(bone.Name, out var mapping))
            {
                vBone = mapping.Bone;
                if (vBone is not null && mapping.SplitByX is { } other && world.TryGetValue(bone.Name, out var t))
                {
                    // A single centre frame (e.g. "headlights") stands for both sides:
                    // split by the X sign of its position.
                    vBone = t.M41 < 0 ? vBone : other;
                }
            }

            rig.BoneMap[bone.Name] = vBone ?? bone.Name;
        }

        vehicle.Extras["v.rig"] = rig;

        // Pivot estimates for doors/bonnet/boot: the hinge axis runs along Z (side axis X
        // for doors, Y for bonnet/boot); the pivot sits at the inner edge of the part.
        ComputePivots(vehicle, world, rig, report);

        // Required-bones check (task 3's invariant): the profile's required bones must
        // be present in the SA skeleton (by mapped name or semantic tag).
        var present = rig.BoneMap.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var required in _profile.RequiredBones)
        {
            if (!present.Contains(required))
            {
                report.Warn("VF-RIG-301", $"Required bone '{required}' (profile '{_profile.Name}') not present in the SA skeleton.");
            }
        }

        // Wheel positions from the four SA wheel dummies — the writer uses them to place
        // the template's wheel bones. The generic "wheel" frame is the single shared wheel
        // mesh (parented to one dummy): it is not a wheel position.
        var wheels = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);
        foreach (var bone in vehicle.Skeleton)
        {
            if (_table.TryGetMapping(bone.Name, out var m) && m.Tag is SemanticTag.WheelFrontLeft or
                SemanticTag.WheelFrontRight or SemanticTag.WheelRearLeft or SemanticTag.WheelRearRight)
            {
                if (world.TryGetValue(bone.Name, out var t))
                {
                    var target = rig.BoneMap[bone.Name];
                    wheels[target] = new Vector3(t.M41, t.M42, t.M43);
                }
            }
        }

        rig.WheelPositions = wheels;
        report.Info("VF-RIG-310",
            $"Rig built: {rig.BoneMap.Count} SA bones mapped, {wheels.Count} wheel positions captured, " +
            $"{rig.Pivots.Count} pivots estimated.");
        return vehicle;
    }

    private static Dictionary<string, Matrix4x4> ComputeWorldTransforms(Vehicle vehicle)
    {
        var world = new Dictionary<string, Matrix4x4>(StringComparer.OrdinalIgnoreCase);
        var byIndex = new Matrix4x4[vehicle.Skeleton.Count];

        Matrix4x4 World(int i)
        {
            if (i < 0)
            {
                return Matrix4x4.Identity;
            }

            if (byIndex[i] == default)
            {
                var bone = vehicle.Skeleton[i];
                byIndex[i] = bone.LocalTransform * World(bone.ParentIndex);
            }

            return byIndex[i];
        }

        for (var i = 0; i < vehicle.Skeleton.Count; i++)
        {
            world[vehicle.Skeleton[i].Name] = World(i);
        }

        return world;
    }

    /// <summary>
    /// Door/bonnet/boot hinge pivots from the mesh bounds in world space: the pivot is
    /// the edge of the part nearest its parent chassis, on the hinge axis.
    /// </summary>
    private static void ComputePivots(
        Vehicle vehicle,
        Dictionary<string, Matrix4x4> world,
        VBoneRig rig,
        Report report)
    {
        foreach (var part in vehicle.Parts)
        {
            if (part.Meshes.Count == 0)
            {
                continue;
            }

            var tag = part.SemanticTag;
            var isDoor = tag is SemanticTag.DoorFrontLeft or SemanticTag.DoorFrontRight
                or SemanticTag.DoorRearLeft or SemanticTag.DoorRearRight;
            var isHinge = tag is SemanticTag.Bonnet or SemanticTag.Boot;
            if (!isDoor && !isHinge)
            {
                continue;
            }

            // World-space bounds of the part.
            var boneIndex = part.BoneIndex;
            var boneName = boneIndex >= 0 && boneIndex < vehicle.Skeleton.Count
                ? vehicle.Skeleton[boneIndex].Name
                : null;
            if (boneName is null || !world.TryGetValue(boneName, out var transform))
            {
                continue;
            }

            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var mesh in part.Meshes)
            {
                foreach (var p in mesh.Positions)
                {
                    var w = Vector3.Transform(p, transform);
                    min = Vector3.Min(min, w);
                    max = Vector3.Max(max, w);
                }
            }

            if (min.X > max.X)
            {
                continue; // empty bounds
            }

            // Door hinge: inner edge in X (side); bonnet/boot hinge: inner edge in Y (length).
            // SA "l"/"lf" frames are negative X (model left). Driver-side default is left.
            var pivot = tag switch
            {
                SemanticTag.DoorFrontLeft or SemanticTag.DoorRearLeft => new Vector3(max.X, 0, min.Z),
                SemanticTag.DoorFrontRight or SemanticTag.DoorRearRight => new Vector3(min.X, 0, min.Z),
                SemanticTag.Bonnet => new Vector3(0, min.Y, min.Z), // rear edge of the bonnet
                SemanticTag.Boot => new Vector3(0, max.Y, min.Z), // front edge of the boot
                _ => Vector3.Zero,
            };

            rig.Pivots[tag] = pivot;
            report.Info("VF-RIG-311",
                $"{tag} pivot estimated at world ({pivot.X:F2}, {pivot.Y:F2}, {pivot.Z:F2}) from bounds " +
                $"({min.X:F2}..{max.X:F2}, {min.Y:F2}..{max.Y:F2}, {min.Z:F2}..{max.Z:F2}).");
        }
    }
}

/// <summary>The rig facts the Rage writer needs: SA bone → V bone name, wheel positions, pivots.</summary>
public sealed class VBoneRig
{
    public Dictionary<string, string> BoneMap { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Vector3> WheelPositions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<SemanticTag, Vector3> Pivots { get; } = new();
}
