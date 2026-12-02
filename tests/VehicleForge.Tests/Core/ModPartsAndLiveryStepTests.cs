using System.Numerics;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Transforms;
using Xunit;

namespace VehicleForge.Tests.Core;

public class ModPartsStepTests
{
    private static Vehicle CarWithParts(params (string Name, SemanticTag Tag)[] parts)
    {
        var vehicle = new Vehicle { Name = "vf_test" };
        vehicle.AddBone(new Bone { Name = "chassis", LocalTransform = Matrix4x4.Identity });
        foreach (var (name, tag) in parts)
        {
            var part = new Part { Name = name, SemanticTag = tag, BoneIndex = 0 };
            var mesh = new Mesh
            {
                Name = name,
                Positions = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)],
                Indices = [0, 1, 2],
            };
            part.Meshes.Add(mesh);
            vehicle.AddPart(part);
        }

        return vehicle;
    }

    [Fact]
    public void HarnessesSaUpgradeFrames()
    {
        var vehicle = CarWithParts(
            ("chassis", SemanticTag.Chassis),
            ("spoils", SemanticTag.None),
            ("fbump_1", SemanticTag.BumperFront),
            ("exh_1", SemanticTag.Exhaust));

        new ModPartsStep().Apply(vehicle, new TransformContext { Settings = new() }, new Report());

        Assert.Equal(ModSlot.Spoiler, vehicle.Parts.First(p => p.Name == "spoils").ModSlot);
        Assert.Equal(ModSlot.BumperFront, vehicle.Parts.First(p => p.Name == "fbump_1").ModSlot);
        Assert.Equal(ModSlot.Exhaust, vehicle.Parts.First(p => p.Name == "exh_1").ModSlot);
    }

    [Fact]
    public void DoesNotHarnessBodyPanels()
    {
        var vehicle = CarWithParts(
            ("chassis", SemanticTag.Chassis),
            ("bump_front_dummy", SemanticTag.BumperFront),
            ("bonnet", SemanticTag.Bonnet));

        new ModPartsStep().Apply(vehicle, new TransformContext { Settings = new() }, new Report());

        Assert.All(vehicle.Parts, p => Assert.Equal(ModSlot.None, p.ModSlot));
    }

    [Fact]
    public void SynthesizesSpoilerSkirtsExhaust_WhenNoUpgradeFrames()
    {
        var vehicle = CarWithParts(("chassis", SemanticTag.Chassis));
        var report = new Report();

        new ModPartsStep().Apply(vehicle, new TransformContext { Settings = new() }, report);

        var mods = Assert.IsType<List<Dictionary<string, object>>>(vehicle.Extras["v.modParts"]);
        Assert.Contains(mods, m => (string)m["slot"] == "Spoiler");
        Assert.Contains(mods, m => (string)m["slot"] == "Skirt");
        Assert.Contains(mods, m => (string)m["slot"] == "Exhaust");
        Assert.All(mods, m => Assert.Equal(true, m["synthesized"]));
    }

    [Fact]
    public void ExtrasCarryWriterFacts()
    {
        var vehicle = CarWithParts(("chassis", SemanticTag.Chassis));
        new ModPartsStep().Apply(vehicle, new TransformContext { Settings = new() }, new Report());

        var mods = Assert.IsType<List<Dictionary<string, object>>>(vehicle.Extras["v.modParts"]);
        Assert.All(mods, m =>
        {
            Assert.NotNull(m["name"]);
            Assert.NotNull(m["bone"]);
        });
    }
}

public class PaintAsLiveryStepTests
{
    private static Vehicle PaintedCar()
    {
        var vehicle = new Vehicle { Name = "vf_paint" };
        vehicle.AddBone(new Bone { Name = "chassis", LocalTransform = Matrix4x4.Identity });

        // A bright red painted skin.
        var pixels = new byte[4 * 4 * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 220;
            pixels[i + 1] = 20;
            pixels[i + 2] = 20;
            pixels[i + 3] = 255;
        }

        vehicle.AddTexture(new Texture
        {
            Name = "bodywork",
            Width = 4,
            Height = 4,
            Pixels = pixels,
        });

        var material = new Material
        {
            Name = "paint",
            Role = MaterialRole.PaintPrimary,
        };
        material.Textures.Diffuse = "bodywork";
        vehicle.AddMaterial(material);

        var part = new Part { Name = "chassis", SemanticTag = SemanticTag.Chassis, BoneIndex = 0 };
        part.Meshes.Add(new Mesh
        {
            Name = "chassis",
            Positions = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)],
            Indices = [0, 1, 2],
            MaterialIndex = 0,
        });
        vehicle.AddPart(part);
        return vehicle;
    }

    [Fact]
    public void CreatesOriginalAndNeutralizedLiveries()
    {
        var vehicle = PaintedCar();
        new PaintAsLiveryStep().Apply(vehicle, new TransformContext { Settings = new() }, new Report());

        var liveries = Assert.IsType<List<string>>(vehicle.Extras["v.liveries"]);
        Assert.Equal(2, liveries.Count);
        Assert.Equal("vf_paint_sign_1", liveries[0]);
        Assert.Equal("vf_paint_sign_2", liveries[1]);
    }

    [Fact]
    public void MaterialRepointsToTheNeutralizedLivery()
    {
        var vehicle = PaintedCar();
        new PaintAsLiveryStep().Apply(vehicle, new TransformContext { Settings = new() }, new Report());

        Assert.Equal("vf_paint_sign_2", vehicle.Materials[0].Textures.Diffuse);
    }

    [Fact]
    public void NeutralizedTextureIsDesaturated()
    {
        var vehicle = PaintedCar();
        new PaintAsLiveryStep().Apply(vehicle, new TransformContext { Settings = new() }, new Report());

        var neutral = vehicle.Textures.First(t => t.Name == "vf_paint_sign_2");
        var original = vehicle.Textures.First(t => t.Name == "bodywork");

        // The red channel must drop toward the (much lower) neutral luminance.
        Assert.True(neutral.Pixels[0] < original.Pixels[0] - 40);
        // And the pixel must be near-grey (channels close together).
        Assert.True(Math.Abs(neutral.Pixels[0] - neutral.Pixels[1]) < 24);
    }

    [Fact]
    public void OriginalSkinIsPreservedAsLivery1()
    {
        var vehicle = PaintedCar();
        new PaintAsLiveryStep().Apply(vehicle, new TransformContext { Settings = new() }, new Report());

        var original = vehicle.Textures.First(t => t.Name == "vf_paint_sign_1");
        Assert.Equal(vehicle.Textures.First(t => t.Name == "bodywork").Pixels, original.Pixels);
    }
}
