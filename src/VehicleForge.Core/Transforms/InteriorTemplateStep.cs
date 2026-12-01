using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// M7 task 6: simple interior. SA cars often ship no interior meshes (only
/// textures and a ped seat frame). This step generates authored placeholder
/// meshes — seat cushions + backrests, a dashboard slab, a steering wheel —
/// from scratch geometry (no game assets, per LICENSING), placed from the
/// vehicle's own dimensions (wheel positions), and bound to the V seat and
/// steering bones the writer maps by name.
/// Skipped entirely when the SA source already has interior meshes.
/// </summary>
public sealed class InteriorTemplateStep : ITransformStep
{
    public string Name => "InteriorTemplate";

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        // Only when the source has no interior of its own.
        var hasInterior = vehicle.Parts.Any(p => p.SemanticTag is SemanticTag.Interior)
            || vehicle.Materials.Any(m => m.Role == MaterialRole.Interior
                && vehicle.Parts.SelectMany(x => x.Meshes).Any(mesh => mesh.MaterialIndex == vehicle.Materials.IndexOf(m)));
        if (hasInterior)
        {
            report.Info("VF-INT-301", "The SA source has interior meshes; no placeholder interior generated.");
            return vehicle;
        }

        // Wheel positions give the interior's placement: seats above the rear
        // axle, the dashboard ahead of the front seats.
        var rig = vehicle.Extras.TryGetValue("v.rig", out var rigObj) && rigObj is VBoneRig r ? r : null;
        var positions = rig?.WheelPositions;
        if (positions is null || positions.Count == 0)
        {
            report.Warn("VF-INT-302", "No wheel positions on the rig; the placeholder interior is skipped.", vehicle.Name);
            return vehicle;
        }

        var front = positions.GetValueOrDefault("wheel_lf", new Vector3(-0.8f, 0.9f, 0.3f));
        var rear = positions.GetValueOrDefault("wheel_lr", new Vector3(-0.8f, -1.1f, 0.3f));
        var seatHeight = 0.55f; // profile default; conservative

        // The interior material: a generated plain grey diffuse (no game asset).
        const string interiorTexture = "vf_interior";
        if (vehicle.Textures.All(t => !string.Equals(t.Name, interiorTexture, StringComparison.OrdinalIgnoreCase)))
        {
            vehicle.AddTexture(MakeInteriorTexture(interiorTexture));
        }

        var material = vehicle.Materials.FirstOrDefault(m => m.Role == MaterialRole.Interior)
            ?? new Material { Name = "vf_interior_mat", Role = MaterialRole.Interior, Textures = { Diffuse = interiorTexture } };
        var materialIndex = vehicle.Materials.IndexOf(material);
        if (materialIndex < 0)
        {
            materialIndex = vehicle.AddMaterial(material);
        }

        // Seats: driver + passenger at the front axle, rear bench (4-door) skipped
        // for simplicity — the front pair is the "Good" tier placeholder.
        var interiorCenterY = front.Y - 0.35f;
        AddSeat(vehicle, materialIndex, new Vector3(-0.38f, interiorCenterY, seatHeight), "seat_dside_f", report);
        AddSeat(vehicle, materialIndex, new Vector3(+0.38f, interiorCenterY, seatHeight), "seat_pside_f", report);

        // Dashboard: a slab ahead of the seats.
        var dash = new Part { Name = "vf_dashboard", SemanticTag = SemanticTag.Interior };
        dash.Meshes.Add(BoxMesh(
            new Vector3(-0.72f, interiorCenterY - 0.28f, 0.42f),
            new Vector3(+0.72f, interiorCenterY - 0.12f, 0.72f),
            materialIndex, "vf_dashboard"));
        dash.BoneIndex = EnsureInteriorBone(vehicle, "chassis");
        vehicle.AddPart(dash);

        // Steering wheel: a torus-ish ring ahead of the driver seat.
        var wheelCenter = new Vector3(-0.38f, interiorCenterY - 0.12f, seatHeight + 0.22f);
        var steering = new Part { Name = "vf_steeringwheel", SemanticTag = SemanticTag.SteeringWheel };
        steering.Meshes.Add(RingMesh(wheelCenter, 0.17f, materialIndex, "vf_steeringwheel"));
        steering.BoneIndex = EnsureInteriorBone(vehicle, "steeringwheel");
        vehicle.AddPart(steering);

        var generated = vehicle.Parts.Count(p => p.Name.StartsWith("vf_", StringComparison.Ordinal));
        report.Info("VF-INT-303",
            $"Generated a placeholder interior: {generated} part(s) (2 seats, dashboard, steering wheel), bound to the seat/steering bones.");
        return vehicle;
    }

    /// <summary>A bone for the part to bind to: reuse the SA bone if present, else the V bone name by convention.</summary>
    private static int EnsureInteriorBone(Vehicle vehicle, string boneName)
    {
        var existing = vehicle.Skeleton.FirstOrDefault(b => string.Equals(b.Name, boneName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return vehicle.Skeleton.IndexOf(existing);
        }

        // A generated bone named as the V bone: RigBuild maps unmapped names to
        // themselves, so the writer binds it straight to the template bone.
        return vehicle.AddBone(new Bone
        {
            Name = boneName,
            SemanticTag = SemanticTag.Interior,
            LocalTransform = Matrix4x4.Identity,
        });
    }

    private static void AddSeat(Vehicle vehicle, int materialIndex, Vector3 baseCenter, string boneName, Report report)
    {
        var part = new Part
        {
            Name = "vf_" + boneName,
            SemanticTag = boneName.StartsWith("seat", StringComparison.Ordinal) ? SemanticTag.SeatDriver : SemanticTag.Interior,
        };
        part.Meshes.Add(BoxMesh(
            new Vector3(baseCenter.X - 0.24f, baseCenter.Y - 0.15f, baseCenter.Z),
            new Vector3(baseCenter.X + 0.24f, baseCenter.Y + 0.15f, baseCenter.Z + 0.08f),
            materialIndex, "vf_seat_cushion"));
        part.Meshes.Add(BoxMesh(
            new Vector3(baseCenter.X - 0.24f, baseCenter.Y - 0.05f, baseCenter.Z + 0.08f),
            new Vector3(baseCenter.X + 0.24f, baseCenter.Y + 0.12f, baseCenter.Z + 0.38f),
            materialIndex, "vf_seat_back"));
        part.BoneIndex = EnsureInteriorBone(vehicle, boneName);
        vehicle.AddPart(part);
        _ = report;
    }

    private static Mesh BoxMesh(Vector3 min, Vector3 max, int materialIndex, string name)
    {
        var positions = new List<Vector3>
        {
            new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, max.Y, min.Z), new(min.X, max.Y, min.Z),
            new(min.X, min.Y, max.Z), new(max.X, min.Y, max.Z), new(max.X, max.Y, max.Z), new(min.X, max.Y, max.Z),
        };
        var indices = new List<int>
        {
            0, 1, 2, 0, 2, 3, // bottom
            4, 6, 5, 4, 7, 6, // top
            0, 4, 5, 0, 5, 1, // front
            2, 6, 7, 2, 7, 3, // back
            1, 5, 6, 1, 6, 2, // right
            0, 3, 7, 0, 7, 4, // left
        };
        var uvs = positions.Select((_, i) => new Vector2((i % 4) * 0.25f, 0.25f)).ToList();
        return new Mesh { Name = name, Positions = positions, Indices = indices, UV0 = uvs, MaterialIndex = materialIndex };
    }

    private static Mesh RingMesh(Vector3 center, float radius, int materialIndex, string name)
    {
        const int segments = 12;
        var positions = new List<Vector3>();
        var indices = new List<int>();
        for (var i = 0; i < segments; i++)
        {
            var angle = i * MathF.PI * 2 / segments;
            var dir = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle));
            positions.Add(center + dir * radius);
            positions.Add(center + dir * (radius + 0.03f));
            var inner = i * 2;
            var outer = i * 2 + 1;
            var nextInner = ((i + 1) % segments) * 2;
            var nextOuter = ((i + 1) % segments) * 2 + 1;
            indices.AddRange([inner, nextInner, outer, outer, nextInner, nextOuter]);
        }

        var uvs = positions.Select(p => new Vector2(p.X, p.Z)).ToList();
        return new Mesh { Name = name, Positions = positions, Indices = indices, UV0 = uvs, MaterialIndex = materialIndex };
    }

    /// <summary>A plain grey generated diffuse (marked IsGenerated for the quality report).</summary>
    private static Texture MakeInteriorTexture(string name)
    {
        var size = 64;
        var pixels = new byte[size * size * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 96;
            pixels[i + 1] = 96;
            pixels[i + 2] = 98;
            pixels[i + 3] = 255;
        }

        return new Texture
        {
            Name = name,
            Width = size,
            Height = size,
            Format = TextureFormat.Rgba8,
            Pixels = pixels,
            IsGenerated = true,
        };
    }
}
