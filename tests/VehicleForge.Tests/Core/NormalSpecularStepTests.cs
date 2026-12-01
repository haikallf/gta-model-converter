using System.Numerics;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Transforms;
using Xunit;

namespace VehicleForge.Tests.Core;

/// <summary>
/// M7 task 2 + task 10: generated normal/specular maps. Image-metric tests:
/// value ranges, no NaNs, determinism (same input, same output), role
/// defaults, and the IsGenerated marking for the quality report.
/// </summary>
public class NormalSpecularStepTests
{
    private static Texture MakeDiffuse(int w, int h, Func<int, int, byte> lum)
    {
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                var v = lum(x, y);
                pixels[i] = v;
                pixels[i + 1] = v;
                pixels[i + 2] = v;
                pixels[i + 3] = 255;
            }
        }

        return new Texture { Name = "diffuse128", Width = w, Height = h, Format = TextureFormat.Rgba8, Pixels = pixels };
    }

    private static Vehicle MakeVehicle(Texture diffuse, MaterialRole role = MaterialRole.PaintPrimary)
    {
        var vehicle = new Vehicle { Name = "test" };
        var index = vehicle.AddTexture(diffuse);
        vehicle.AddMaterial(new Material { Name = "mat" + role, Role = role, Textures = { Diffuse = diffuse.Name } });
        var mesh = new Mesh { Name = "mesh", Positions = [Vector3.Zero], Indices = [0], MaterialIndex = 0 };
        vehicle.AddPart(new Part { Name = "part", Meshes = { mesh } });
        _ = index;
        return vehicle;
    }

    [Fact]
    public void FlatDiffuse_ProducesFlatNormal_BlueChannelHigh()
    {
        var step = new NormalSpecularStep();
        var diffuse = MakeDiffuse(8, 8, (_, _) => 128);
        var vehicle = MakeVehicle(diffuse);

        vehicle = step.Apply(vehicle, new TransformContext { Settings = new Settings() }, new Report());

        var normal = vehicle.Textures.Single(t => t.Name == "diffuse128_n");
        Assert.True(normal.IsGenerated);
        for (var i = 0; i < normal.Pixels.Length; i += 4)
        {
            // Flat areas encode the neutral tangent-space normal (128, 128, 255).
            Assert.InRange(normal.Pixels[i], 120, 136);
            Assert.InRange(normal.Pixels[i + 1], 120, 136);
            Assert.InRange(normal.Pixels[i + 2], 249, 255);
            Assert.Equal(255, normal.Pixels[i + 3]);
        }
    }

    [Fact]
    public void GradientDiffuse_ProducesTiltedNormals_InRange()
    {
        var step = new NormalSpecularStep();
        var diffuse = MakeDiffuse(16, 16, (x, _) => (byte)(x * 16));
        var vehicle = MakeVehicle(diffuse);

        vehicle = step.Apply(vehicle, new TransformContext { Settings = new Settings() }, new Report());

        var normal = vehicle.Textures.Single(t => t.Name == "diffuse128_n");
        var nz = normal.Pixels[2];
        for (var i = 0; i < normal.Pixels.Length; i += 4)
        {
            // All channels stay in range (no NaNs possible in byte pixels, but
            // the contract is explicit: a valid tangent-space normal).
            Assert.InRange(normal.Pixels[i], 0, 255);
            Assert.InRange(normal.Pixels[i + 1], 0, 255);
            Assert.InRange(normal.Pixels[i + 2], 0, 255);
        }

        // A strong X gradient tilts the normal away from flat: B drops below 255.
        Assert.True(nz < 255, "a luminance gradient must tilt the normal");
    }

    [Fact]
    public void Specular_UsesRoleDefaults_AndStaysInRange()
    {
        var step = new NormalSpecularStep();
        var report = new Report();

        foreach (var (role, minExpected) in new[]
        {
            (MaterialRole.Chrome, 200),
            (MaterialRole.Tyre, 0),
            (MaterialRole.PaintPrimary, 100),
            (MaterialRole.Interior, 40),
        })
        {
            var diffuse = MakeDiffuse(8, 8, (_, _) => 128);
            var vehicle = MakeVehicle(diffuse, role);
            vehicle = step.Apply(vehicle, new TransformContext { Settings = new Settings() }, report);

            var specular = vehicle.Textures.Single(t => t.Name == "diffuse128_s");
            Assert.True(specular.IsGenerated);

            var average = specular.Pixels.Where((_, i) => i % 4 == 0).Average(v => (double)v);
            Assert.InRange(average, minExpected, 255);
            for (var i = 0; i < specular.Pixels.Length; i += 4)
            {
                Assert.Equal(specular.Pixels[i], specular.Pixels[i + 1]);
                Assert.Equal(specular.Pixels[i], specular.Pixels[i + 2]);
                Assert.Equal(255, specular.Pixels[i + 3]);
            }
        }

        // Chrome is shinier than rubber on the same diffuse.
        Assert.True(SpecularAverage(MaterialRole.Chrome) > SpecularAverage(MaterialRole.Tyre));
    }

    private static double SpecularAverage(MaterialRole role)
    {
        var step = new NormalSpecularStep();
        var diffuse = MakeDiffuse(8, 8, (_, _) => 128);
        var vehicle = MakeVehicle(diffuse, role);
        vehicle = step.Apply(vehicle, new TransformContext { Settings = new Settings() }, new Report());
        return vehicle.Textures.Single(t => t.Name == "diffuse128_s").Pixels
            .Where((_, i) => i % 4 == 0).Average(v => (double)v);
    }

    [Fact]
    public void Generation_IsDeterministic_SameInputSameOutput()
    {
        var step = new NormalSpecularStep();
        var diffuseBytes = new byte[16 * 16 * 4];
        var rng = new Random(42);
        rng.NextBytes(diffuseBytes);
        for (var i = 3; i < diffuseBytes.Length; i += 4)
        {
            diffuseBytes[i] = 255;
        }

        Texture Make() => new()
        {
            Name = "diffuse128",
            Width = 16,
            Height = 16,
            Format = TextureFormat.Rgba8,
            Pixels = (byte[])diffuseBytes.Clone(),
        };

        var report = new Report();
        var a = step.Apply(MakeVehicle(Make()), new TransformContext { Settings = new Settings() }, report);
        var b = step.Apply(MakeVehicle(Make()), new TransformContext { Settings = new Settings() }, report);

        var na = a.Textures.Single(t => t.Name == "diffuse128_n");
        var nb = b.Textures.Single(t => t.Name == "diffuse128_n");
        Assert.Equal(na.Pixels, nb.Pixels);

        var sa = a.Textures.Single(t => t.Name == "diffuse128_s");
        var sb = b.Textures.Single(t => t.Name == "diffuse128_s");
        Assert.Equal(sa.Pixels, sb.Pixels);
    }

    [Fact]
    public void ExistingMaps_AreNotOverwritten_AndMarkedGenerated()
    {
        var step = new NormalSpecularStep();
        var diffuse = MakeDiffuse(8, 8, (_, _) => 128);
        var vehicle = MakeVehicle(diffuse);

        // Pre-existing normal + specular: the step must not generate anything.
        var existingNormal = new Texture
        {
            Name = "existing_n", Width = 8, Height = 8, Format = TextureFormat.Rgba8,
            Pixels = new byte[8 * 8 * 4], IsGenerated = false,
        };
        var existingSpec = new Texture
        {
            Name = "existing_s", Width = 8, Height = 8, Format = TextureFormat.Rgba8,
            Pixels = new byte[8 * 8 * 4], IsGenerated = false,
        };
        vehicle.AddTexture(existingNormal);
        vehicle.AddTexture(existingSpec);
        vehicle.Materials[0].Textures.Normal = "existing_n";
        vehicle.Materials[0].Textures.Specular = "existing_s";

        var report = new Report();
        vehicle = step.Apply(vehicle, new TransformContext { Settings = new Settings() }, report);

        Assert.DoesNotContain(vehicle.Textures, t => t.Name == "diffuse128_n");
        Assert.DoesNotContain(vehicle.Textures, t => t.Name == "diffuse128_s");
        Assert.Equal("existing_n", vehicle.Materials[0].Textures.Normal);
        Assert.Equal("existing_s", vehicle.Materials[0].Textures.Specular);
    }

    [Fact]
    public void GeneratedTextures_AreTrackedForTheQualityReport()
    {
        var step = new NormalSpecularStep();
        var diffuse = MakeDiffuse(8, 8, (_, _) => 128);
        var vehicle = MakeVehicle(diffuse);

        var report = new Report();
        vehicle = step.Apply(vehicle, new TransformContext { Settings = new Settings() }, report);

        Assert.True(vehicle.Extras.TryGetValue("generated.textures", out var tracked));
        var names = Assert.IsType<List<string>>(tracked);
        Assert.Contains("diffuse128_n", names);
        Assert.Contains("diffuse128_s", names);
    }
}
