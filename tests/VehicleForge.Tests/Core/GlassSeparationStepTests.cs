using System.Numerics;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Transforms;
using Xunit;

namespace VehicleForge.Tests.Core;

/// <summary>
/// M7 task 4: glass separation. Glass materials get alpha-blend, non-glass
/// stay untouched, the Extras glass report lists parts and triangles, and a
/// missing window bone warns without failing.
/// </summary>
public class GlassSeparationStepTests
{
    private static Vehicle MakeVehicle()
    {
        var vehicle = new Vehicle { Name = "test" };

        // Glass material + mesh on the windscreen part.
        vehicle.AddMaterial(new Material
        {
            Name = "matglass",
            Role = MaterialRole.Glass,
            Textures = { Diffuse = "vehicleshatter128" },
        });
        vehicle.AddMaterial(new Material { Name = "matpaint", Role = MaterialRole.PaintPrimary });

        var glassMesh = new Mesh
        {
            Name = "windscreen",
            Positions = [Vector3.Zero, Vector3.One, Vector3.UnitX],
            Indices = [0, 1, 2],
            MaterialIndex = 0,
        };
        vehicle.AddPart(new Part { Name = "windscreen_dummy", SemanticTag = SemanticTag.Windscreen, Meshes = { glassMesh } });

        var bodyMesh = new Mesh
        {
            Name = "body",
            Positions = [Vector3.Zero, Vector3.One, Vector3.UnitX],
            Indices = [0, 1, 2],
            MaterialIndex = 1,
        };
        vehicle.AddPart(new Part { Name = "chassis", Meshes = { bodyMesh } });

        return vehicle;
    }

    [Fact]
    public void GlassMaterials_GetAlphaBlend_AndReport()
    {
        var vehicle = MakeVehicle();
        vehicle.Materials[0].Flags = MaterialFlags.AlphaTest; // SA alpha-test glass

        var report = new Report();
        vehicle = new GlassSeparationStep().Apply(vehicle, new TransformContext { Settings = new Settings() }, report);

        // Alpha-blend replaces alpha-test on glass.
        Assert.True(vehicle.Materials[0].Flags.HasFlag(MaterialFlags.AlphaBlend));
        Assert.False(vehicle.Materials[0].Flags.HasFlag(MaterialFlags.AlphaTest));

        // Non-glass untouched.
        Assert.Equal(MaterialFlags.None, vehicle.Materials[1].Flags);

        // The report entry in Extras lists the windscreen part with 1 triangle.
        var glass = Assert.IsType<List<Dictionary<string, object>>>(vehicle.Extras["v.glass"]);
        var entry = Assert.Single(glass);
        Assert.Equal("windscreen_dummy", entry["part"]);
        Assert.Equal(1, entry["triangles"]);

        Assert.False(report.HasErrors);
    }

    [Fact]
    public void WindowBonePresent_NoWarning()
    {
        var vehicle = MakeVehicle();
        vehicle.AddBone(new Bone
        {
            Name = "windscreen",
            SemanticTag = SemanticTag.Windscreen,
            LocalTransform = Matrix4x4.Identity,
        });

        var report = new Report();
        new GlassSeparationStep().Apply(vehicle, new TransformContext { Settings = new Settings() }, report);

        Assert.DoesNotContain(report.Entries, e => e.Code == "VF-GLS-302");
    }

    [Fact]
    public void NoGlass_CleanNoop()
    {
        var vehicle = new Vehicle { Name = "test" };
        vehicle.AddMaterial(new Material { Name = "matpaint", Role = MaterialRole.PaintPrimary });

        var report = new Report();
        vehicle = new GlassSeparationStep().Apply(vehicle, new TransformContext { Settings = new Settings() }, report);

        Assert.Empty(Assert.IsType<List<Dictionary<string, object>>>(vehicle.Extras["v.glass"]));
        Assert.False(report.HasErrors);
    }
}
