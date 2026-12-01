using System.Numerics;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Transforms;
using Xunit;

namespace VehicleForge.Tests.Core;

/// <summary>M5 transform step unit tests (task 12): synthetic fixtures, no game assets.</summary>
public class TransformStepTests
{
    private static (Vehicle Vehicle, Report Report) BuildSyntheticCar()
    {
        var vehicle = new Vehicle { Name = "test-car", Kind = VehicleKind.Car };
        var chassis = vehicle.AddBone(new Bone { Name = "chassis", ParentIndex = -1, LocalTransform = Matrix4x4.Identity });
        vehicle.AddBone(new Bone { Name = "wheel_lf_dummy", ParentIndex = chassis, LocalTransform = Matrix4x4.CreateTranslation(-0.8f, 1.3f, 0) });
        vehicle.AddBone(new Bone { Name = "wheel_rf_dummy", ParentIndex = chassis, LocalTransform = Matrix4x4.CreateTranslation(0.8f, 1.3f, 0) });
        vehicle.AddBone(new Bone { Name = "door_lf_dummy", ParentIndex = chassis, LocalTransform = Matrix4x4.CreateTranslation(-0.7f, 0.4f, 0.5f) });
        vehicle.AddBone(new Bone { Name = "mystery_part", ParentIndex = chassis, LocalTransform = Matrix4x4.Identity });

        var part = new Part { Name = "chassis", BoneIndex = chassis, Meshes = { BuildMesh() } };
        vehicle.AddPart(part);

        var material = new Material { Name = "material:0", BaseColor = new Vector4(60 / 255f, 255 / 255f, 0, 1) };
        var materialIndex = vehicle.AddMaterial(material);
        part.Meshes[0].MaterialIndex = materialIndex;

        return (vehicle, new Report());
    }

    private static Mesh BuildMesh()
    {
        var positions = new List<Vector3>
        {
            new(-1, -2, 0), new(1, -2, 0), new(1, 2, 0), new(-1, 2, 0),
            new(-1, -2, 1), new(1, -2, 1), new(1, 2, 1), new(-1, 2, 1),
        };
        return new Mesh
        {
            Name = "test_mesh",
            Positions = positions,
            Normals = Enumerable.Repeat(Vector3.UnitZ, 8).ToList(),
            UV0 = Enumerable.Range(0, 8).Select(i => new Vector2(i / 8f, 0)).ToList(),
            Indices = [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7],
            MaterialIndex = 0,
        };
    }

    private static TransformContext Context() => new() { Settings = new() };

    [Fact]
    public void PartClassify_TagsKnownFramesAndWarnsUnknown()
    {
        var (vehicle, report) = BuildSyntheticCar();
        var table = FrameMapTable.Load(null, report);
        new PartClassifyStep(table).Apply(vehicle, Context(), report);

        Assert.Equal(SemanticTag.Chassis, vehicle.Skeleton.First(b => b.Name == "chassis").SemanticTag);
        Assert.Equal(SemanticTag.WheelFrontLeft, vehicle.Skeleton.First(b => b.Name == "wheel_lf_dummy").SemanticTag);
        Assert.Equal(SemanticTag.DoorFrontLeft, vehicle.Skeleton.First(b => b.Name == "door_lf_dummy").SemanticTag);
        Assert.Equal(SemanticTag.Misc, vehicle.Skeleton.First(b => b.Name == "mystery_part").SemanticTag);
        Assert.Contains(report.Entries, e => e.Code == "VF-CLS-301");
    }

    [Fact]
    public void PartClassify_VariantsClassifyThroughBaseName()
    {
        var (vehicle, report) = BuildSyntheticCar();
        vehicle.Parts.Add(new Part { Name = "door_lf_dam", BoneIndex = 3, Meshes = { BuildMesh() } });

        var table = FrameMapTable.Load(null, report);
        new PartClassifyStep(table).Apply(vehicle, Context(), report);

        var damaged = vehicle.Parts.First(p => p.Name == "door_lf_dam");
        Assert.Equal(SemanticTag.DoorFrontLeft, damaged.SemanticTag);
        Assert.Equal(PartState.Damaged, damaged.State);
    }

    [Fact]
    public void RigBuild_CapturesWheelPositionsAndMapsBones()
    {
        var (vehicle, report) = BuildSyntheticCar();
        var table = FrameMapTable.Load(null, report);
        var profile = VehicleProfile.Load("car-4door", report);
        new PartClassifyStep(table).Apply(vehicle, Context(), report);
        new RigBuildStep(profile, table).Apply(vehicle, Context(), report);

        var rig = (VBoneRig)vehicle.Extras["v.rig"];
        Assert.Equal("chassis", rig.BoneMap["chassis"]);
        Assert.Equal("wheel_lf", rig.BoneMap["wheel_lf_dummy"]);
        Assert.Equal("door_dside_f", rig.BoneMap["door_lf_dummy"]);
        Assert.Equal(2, rig.WheelPositions.Count);
        Assert.Equal(-0.8f, rig.WheelPositions["wheel_lf"].X, 0.001f);
        Assert.Equal(1.3f, rig.WheelPositions["wheel_lf"].Y, 0.001f);
    }

    [Fact]
    public void RigBuild_EstimatesDoorPivot()
    {
        var (vehicle, report) = BuildSyntheticCar();
        vehicle.AddPart(new Part
        {
            Name = "door_lf_dummy",
            SemanticTag = SemanticTag.DoorFrontLeft,
            BoneIndex = 3,
            Meshes = { BuildMesh() },
        });

        var table = FrameMapTable.Load(null, report);
        var profile = VehicleProfile.Load("car-4door", report);
        new RigBuildStep(profile, table).Apply(vehicle, Context(), report);

        var rig = (VBoneRig)vehicle.Extras["v.rig"];
        Assert.True(rig.Pivots.ContainsKey(SemanticTag.DoorFrontLeft));
        // Left door: hinge at the max X edge (inner edge of a -X door): -0.7 + 1 = 0.3.
        Assert.Equal(0.3f, rig.Pivots[SemanticTag.DoorFrontLeft].X, 0.001f);
    }

    [Fact]
    public void MaterialMap_ResolvesDuplicateMaterialNamesByIndex()
    {
        var (vehicle, report) = BuildSyntheticCar();
        vehicle.Materials.Add(new Material { Name = "material:dup", Role = MaterialRole.PaintPrimary, Textures = { Diffuse = "vehiclegrunge256" } });
        vehicle.Materials.Add(new Material { Name = "material:dup", Role = MaterialRole.PaintSecondary, Textures = { Diffuse = "vehiclegrunge256" } });

        new MaterialMapStep().Apply(vehicle, Context(), report);

        var byIndex = (string[])vehicle.Extras["v.shaderByIndex"];
        Assert.Equal("vehicle_paint1", byIndex[^2]);
        Assert.Equal("vehicle_paint2", byIndex[^1]);
    }

    [Fact]
    public void MaterialMap_AssignsShaderByRole()
    {
        var (vehicle, report) = BuildSyntheticCar();
        vehicle.Materials.Add(new Material
        {
            Name = "material:window",
            Role = MaterialRole.Generic,
            Flags = MaterialFlags.AlphaBlend,
            Textures = { Diffuse = "vehicleshatter128" },
        });
        vehicle.Materials.Add(new Material { Name = "material:tyre", Textures = { Diffuse = "vehicletyres128" } });

        new MaterialMapStep().Apply(vehicle, Context(), report);

        var map = (Dictionary<string, string>)vehicle.Extras["v.shaderMap"];
        Assert.Equal("vehicle_paint1", map["material:0"]);
        Assert.Equal("vehicle_vehglass", map["material:window"]);
        Assert.Equal("vehicle_tire", map["material:tyre"]);
        Assert.Equal(MaterialRole.Glass, vehicle.Materials[1].Role);
        Assert.Equal(MaterialRole.Tyre, vehicle.Materials[2].Role);
    }

    [Fact]
    public void TextureConvert_PadsNonPow2AndRescalesUvs()
    {
        var vehicle = new Vehicle { Name = "tex-test" };
        vehicle.AddTexture(new Texture
        {
            Name = "odd_size",
            Width = 3,
            Height = 2,
            Format = TextureFormat.Rgba8,
            Pixels = new byte[3 * 2 * 4],
        });

        var part = new Part { Name = "chassis" };
        var mesh = BuildMesh();
        mesh.UV0 = Enumerable.Range(0, 8).Select(_ => new Vector2(0.5f, 0.5f)).ToList();
        part.Meshes.Add(mesh);
        vehicle.AddPart(part);
        vehicle.AddMaterial(new Material { Name = "material:odd", Textures = { Diffuse = "odd_size" } });
        mesh.MaterialIndex = 0;

        var report = new Report();
        new TextureConvertStep().Apply(vehicle, Context(), report);

        Assert.Equal(4, vehicle.Textures[0].Width);
        Assert.Equal(2, vehicle.Textures[0].Height);
        // UV scale = old/new per axis: 0.5 * 3/4 = 0.375.
        Assert.Equal(0.375f, mesh.UV0[0].X, 0.001f);
        Assert.Equal(0.5f, mesh.UV0[0].Y, 0.001f);
    }

    [Fact]
    public void TextureConvert_NormalizesNames()
    {
        var vehicle = new Vehicle { Name = "tex-test" };
        vehicle.AddTexture(new Texture
        {
            Name = "Body Work-128",
            Width = 4,
            Height = 4,
            Format = TextureFormat.Rgba8,
            Pixels = new byte[4 * 4 * 4],
        });
        vehicle.AddMaterial(new Material { Name = "material:body", Textures = { Diffuse = "Body Work-128" } });

        var report = new Report();
        new TextureConvertStep().Apply(vehicle, Context(), report);

        Assert.Equal("body_work_128", vehicle.Textures[0].Name);
        Assert.Equal("body_work_128", vehicle.Materials[0].Textures.Diffuse);
    }

    [Fact]
    public void CollisionBuild_AddsBodyBoxAndWheelSpheres()
    {
        var (vehicle, report) = BuildSyntheticCar();
        var table = FrameMapTable.Load(null, report);
        var profile = VehicleProfile.Load("car-4door", report);
        new PartClassifyStep(table).Apply(vehicle, Context(), report);
        new RigBuildStep(profile, table).Apply(vehicle, Context(), report);
        new CollisionBuildStep(profile).Apply(vehicle, Context(), report);

        Assert.NotNull(vehicle.Collision);
        Assert.Single(vehicle.Collision.Boxes);
        Assert.Equal(2, vehicle.Collision.Spheres.Count);
        Assert.NotNull(vehicle.Extras["v.massCentre"]);
    }

    [Fact]
    public void ScaleCheck_ReportsSuspiciousDimensions()
    {
        var (vehicle, report) = BuildSyntheticCar();
        var profile = VehicleProfile.Load("car-4door", report);
        new ScaleCheckStep(profile).Apply(vehicle, Context(), report);

        Assert.DoesNotContain(report.Entries, e => e.Code == "VF-SCL-301");

        var mesh = vehicle.Parts[0].Meshes[0];
        for (var i = 0; i < mesh.Positions.Count; i++)
        {
            mesh.Positions[i] = new Vector3(mesh.Positions[i].X / 8f, mesh.Positions[i].Y / 8f, mesh.Positions[i].Z / 8f);
        }

        var report2 = new Report();
        new ScaleCheckStep(profile).Apply(vehicle, Context(), report2);
        Assert.Contains(report2.Entries, e => e.Code == "VF-SCL-301");
    }
}
