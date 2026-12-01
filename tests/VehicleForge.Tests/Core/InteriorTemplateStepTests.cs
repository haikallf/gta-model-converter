using System.Numerics;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Transforms;
using Xunit;

namespace VehicleForge.Tests.Core;

/// <summary>
/// M7 task 6: the placeholder interior. A vehicle with no interior gets
/// generated seats/dashboard/steering wheel bound to the V seat and steering
/// bones; a vehicle with interior meshes is left untouched.
/// </summary>
public class InteriorTemplateStepTests
{
    private static TransformContext Context() => new() { Settings = new Settings { Interior = "on" } };

    private static Vehicle MakeVehicle(bool withInterior)
    {
        var vehicle = new Vehicle { Name = "test" };

        // Wheels the rig needs: two positions.
        vehicle.AddBone(new Bone { Name = "wheel_lf_dummy", SemanticTag = SemanticTag.WheelFrontLeft, LocalTransform = Matrix4x4.CreateTranslation(-0.8f, 0.9f, 0.3f) });
        vehicle.AddBone(new Bone { Name = "wheel_lr_dummy", SemanticTag = SemanticTag.WheelRearLeft, LocalTransform = Matrix4x4.CreateTranslation(-0.8f, -1.1f, 0.3f) });
        vehicle.AddBone(new Bone { Name = "chassis_dummy", SemanticTag = SemanticTag.Chassis, LocalTransform = Matrix4x4.Identity });

        // A body part with a paint material (no interior).
        vehicle.AddMaterial(new Material { Name = "paint", Role = MaterialRole.PaintPrimary });
        vehicle.AddPart(new Part
        {
            Name = "chassis",
            SemanticTag = SemanticTag.Chassis,
            BoneIndex = 2,
            Meshes = { new Mesh { Name = "body", Positions = [Vector3.Zero, Vector3.One, Vector3.UnitX], Indices = [0, 1, 2], MaterialIndex = 0 } },
        });

        if (withInterior)
        {
            vehicle.AddMaterial(new Material { Name = "interiorMat", Role = MaterialRole.Interior });
            vehicle.AddPart(new Part
            {
                Name = "seats",
                SemanticTag = SemanticTag.Interior,
                Meshes = { new Mesh { Name = "seat", Positions = [Vector3.Zero, Vector3.One, Vector3.UnitX], Indices = [0, 1, 2], MaterialIndex = 1 } },
            });
        }

        // Rig with wheel positions (the step reads them).
        var rig = new VBoneRig();
        rig.WheelPositions["wheel_lf"] = new Vector3(-0.8f, 0.9f, 0.3f);
        rig.WheelPositions["wheel_lr"] = new Vector3(-0.8f, -1.1f, 0.3f);
        rig.WheelPositions["wheel_rf"] = new Vector3(0.8f, 0.9f, 0.3f);
        rig.WheelPositions["wheel_rr"] = new Vector3(0.8f, -1.1f, 0.3f);
        vehicle.Extras["v.rig"] = rig;
        return vehicle;
    }

    [Fact]
    public void NoInterior_GeneratesPlaceholderParts_AndBones()
    {
        var vehicle = MakeVehicle(withInterior: false);
        vehicle = new InteriorTemplateStep().Apply(vehicle, Context(), new Report());

        var parts = vehicle.Parts.Where(p => p.Name.StartsWith("vf_", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, parts.Count); // 2 seats, dashboard, steering wheel

        // Seats bind to bones named after the V seat bones.
        var seatBones = parts.Where(p => p.Name.StartsWith("vf_seat")).Select(p => vehicle.Skeleton[p.BoneIndex].Name).ToList();
        Assert.Contains("seat_dside_f", seatBones);
        Assert.Contains("seat_pside_f", seatBones);

        // The steering wheel binds to a steeringwheel bone.
        var steering = parts.First(p => p.Name == "vf_steeringwheel");
        Assert.Equal("steeringwheel", vehicle.Skeleton[steering.BoneIndex].Name);

        // The generated interior texture exists and is marked.
        var texture = vehicle.Textures.Single(t => t.Name == "vf_interior");
        Assert.True(texture.IsGenerated);

        // Meshes are valid (indices in range, non-empty).
        foreach (var mesh in parts.SelectMany(p => p.Meshes))
        {
            Assert.True(mesh.Positions.Count >= 3);
            Assert.Equal(0, mesh.Indices.Count % 3);
            Assert.All(mesh.Indices, i => Assert.InRange(i, 0, mesh.Positions.Count - 1));
        }
    }

    [Fact]
    public void InteriorOff_GeneratesNothing()
    {
        var vehicle = MakeVehicle(withInterior: false);
        var context = new TransformContext { Settings = new Settings { Interior = "off" } };
        vehicle = new InteriorTemplateStep().Apply(vehicle, context, new Report());

        Assert.DoesNotContain(vehicle.Parts, p => p.Name.StartsWith("vf_", StringComparison.Ordinal));
    }

    [Fact]
    public void InteriorMaterial_Named_CountsAsExistingInterior()
    {
        // SA cars bake the seats into the chassis mesh with an interior texture:
        // the material role stays Generic/Paint, so the name heuristic must
        // detect it (the placeholder duplicated the real seats otherwise).
        var vehicle = MakeVehicle(withInterior: false);
        vehicle.Materials[0].Role = MaterialRole.PaintPrimary;
        vehicle.Materials[0].Textures.Diffuse = "banshee92interior128";

        var report = new Report();
        vehicle = new InteriorTemplateStep().Apply(vehicle, Context(), report);

        Assert.DoesNotContain(vehicle.Parts, p => p.Name.StartsWith("vf_", StringComparison.Ordinal));
        Assert.Contains(report.Entries, e => e.Code == "VF-INT-301");
    }

    [Fact]
    public void WithInterior_GeneratesNothing()
    {
        var vehicle = MakeVehicle(withInterior: true);
        vehicle = new InteriorTemplateStep().Apply(vehicle, Context(), new Report());

        Assert.DoesNotContain(vehicle.Parts, p => p.Name.StartsWith("vf_", StringComparison.Ordinal));
    }
}
