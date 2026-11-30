using System.Numerics;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Validation;
using VehicleForge.Formats.Rage;
using Xunit;

namespace VehicleForge.Tests.Rage;

public class BoneNameMapTests
{
    [Theory]
    [InlineData("chassis", SemanticTag.Chassis)]
    [InlineData("wheel_lf", SemanticTag.WheelFrontLeft)]
    [InlineData("wheel_rf", SemanticTag.WheelFrontRight)]
    [InlineData("wheel_lr", SemanticTag.WheelRearLeft)]
    [InlineData("wheel_rr", SemanticTag.WheelRearRight)]
    [InlineData("wheelmesh_lf", SemanticTag.WheelFrontLeft)]
    [InlineData("door_dside_f", SemanticTag.DoorFrontLeft)]
    [InlineData("door_pside_f", SemanticTag.DoorFrontRight)]
    [InlineData("door_dside_r", SemanticTag.DoorRearLeft)]
    [InlineData("door_pside_r", SemanticTag.DoorRearRight)]
    [InlineData("bonnet", SemanticTag.Bonnet)]
    [InlineData("boot", SemanticTag.Boot)]
    [InlineData("bumper_f", SemanticTag.BumperFront)]
    [InlineData("bumper_r", SemanticTag.BumperRear)]
    [InlineData("windscreen", SemanticTag.Windscreen)]
    [InlineData("exhaust", SemanticTag.Exhaust)]
    [InlineData("steeringwheel", SemanticTag.SteeringWheel)]
    [InlineData("seat_dside_f", SemanticTag.SeatDriver)]
    [InlineData("seat_pside_f", SemanticTag.SeatPassenger)]
    [InlineData("headlight_l", SemanticTag.HeadlightLeft)]
    [InlineData("headlight_r", SemanticTag.HeadlightRight)]
    [InlineData("taillight_l", SemanticTag.TaillightLeft)]
    [InlineData("taillight_r", SemanticTag.TaillightRight)]
    [InlineData("brakelight_l", SemanticTag.BrakeLight)]
    [InlineData("reversinglight_r", SemanticTag.ReverseLight)]
    [InlineData("platelight", SemanticTag.NumberPlate)]
    [InlineData("engine", SemanticTag.EngineBay)]
    [InlineData("interiorlight", SemanticTag.Interior)]
    [InlineData("totally_unknown_bone", SemanticTag.None)]
    public void MapSemanticTag_MapsKnownVVehicleBones(string name, SemanticTag expected)
    {
        Assert.Equal(expected, BoneNameMap.MapSemanticTag(name));
    }
}

public class ShaderRoleTests
{
    [Theory]
    [InlineData("vehicle_paint1", MaterialRole.PaintPrimary)]
    [InlineData("vehicle_paint3_enveff", MaterialRole.PaintPrimary)]
    [InlineData("vehicle_vehglass", MaterialRole.Glass)]
    [InlineData("vehicle_vehglass_inner", MaterialRole.Glass)]
    [InlineData("vehicle_tire", MaterialRole.Tyre)]
    [InlineData("vehicle_interior2", MaterialRole.Interior)]
    [InlineData("vehicle_lightsemissive", MaterialRole.Light)]
    [InlineData("vehicle_licenseplate", MaterialRole.Misc)]
    [InlineData("vehicle_chrome", MaterialRole.Chrome)]
    [InlineData("something_unknown", MaterialRole.Generic)]
    public void MapShaderRole_MapsVehicleShaders(string shader, MaterialRole expected)
    {
        Assert.Equal(expected, YftReader.MapShaderRole(shader));
    }
}

/// <summary>
/// Tests against the local CodeWalker reference and the extracted stock V
/// vehicle (spikes\out\sultan.yft, from the M0 spike; git-ignored).
/// All tests skip silently when the local reference or the file is absent,
/// so the suite runs on machines without CodeWalker.
/// </summary>
public class YftReaderTests
{
    private static readonly string SultanYft = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.yft"));

    private static bool Available => File.Exists(SultanYft);

    [Fact]
    public void ReadsStockSultan_IntoValidIr()
    {
        if (!Available)
        {
            return; // local sample absent; skipping.
        }

        var report = new Report();
        var vehicle = new YftReader().Read(SultanYft, new ReadOptions(), report);

        Assert.Equal("sultan", vehicle.Name);
        Assert.Equal(80, vehicle.Skeleton.Count); // verified bone count (03-format-reference)
        Assert.NotEmpty(vehicle.Parts);
        Assert.True(vehicle.Parts.Sum(p => p.Meshes.Sum(m => m.Positions.Count)) > 10000,
            "a full car mesh should have more than 10k vertices");

        IrValidator.Validate(vehicle, report);
        Assert.False(report.HasErrors);
    }

    [Fact]
    public void SkeletonIsParentOrdered()
    {
        if (!Available)
        {
            return;
        }

        var report = new Report();
        var vehicle = new YftReader().Read(SultanYft, new ReadOptions(), report);

        for (var i = 0; i < vehicle.Skeleton.Count; i++)
        {
            Assert.True(
                vehicle.Skeleton[i].ParentIndex < i,
                $"bone {i} ({vehicle.Skeleton[i].Name}) has parent {vehicle.Skeleton[i].ParentIndex}");
        }
    }

    [Fact]
    public void ShaderNamesResolve_AndRolesAssigned()
    {
        if (!Available)
        {
            return;
        }

        var report = new Report();
        var vehicle = new YftReader().Read(SultanYft, new ReadOptions(), report);

        // Verified shader set from the M0 dump; paint, glass, tire must be present.
        Assert.Contains(vehicle.Materials, m => m.Role == MaterialRole.PaintPrimary);
        Assert.Contains(vehicle.Materials, m => m.Role == MaterialRole.Glass);
        Assert.Contains(vehicle.Materials, m => m.Role == MaterialRole.Tyre);

        // Shader names resolve to real names for the known set.
        Assert.Contains(vehicle.Materials, m => m.Name.StartsWith("vehicle_paint1", StringComparison.Ordinal));
    }

    [Fact]
    public void MeshArraysAreConsistent()
    {
        if (!Available)
        {
            return;
        }

        var report = new Report();
        var vehicle = new YftReader().Read(SultanYft, new ReadOptions(), report);
        Assert.NotNull(vehicle);

        foreach (var mesh in vehicle.Parts.SelectMany(p => p.Meshes))
        {
            Assert.NotNull(mesh.UV0);
            Assert.Equal(mesh.Positions.Count, mesh.UV0.Count);
            Assert.All(mesh.Indices, i => Assert.InRange(i, 0, mesh.Positions.Count - 1));
            Assert.Equal(0, mesh.Indices.Count % 3);
        }
    }

    [Fact]
    public void BoneTransforms_LookLikeCarDimensions()
    {
        if (!Available)
        {
            return;
        }

        var report = new Report();
        var vehicle = new YftReader().Read(SultanYft, new ReadOptions(), report);

        // Whole-model bounds must be car-sized (verified class: 2.5 x 1.45 x 5.5 m).
        var positions = vehicle.Parts.SelectMany(p => p.Meshes).SelectMany(m => m.Positions).ToList();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }

        var size = max - min;
        Assert.InRange(size.X, 0.5f, 8f);
        Assert.InRange(size.Y, 0.5f, 8f);
        Assert.InRange(size.Z, 1f, 10f);
    }
}

public class YtdReaderTests
{
    private static readonly string SultanYtd = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.ytd"));

    private static bool Available => File.Exists(SultanYtd);

    [Fact]
    public void ReadsTextures_DecodedToRgba8()
    {
        if (!Available)
        {
            return;
        }

        var report = new Report();
        var textures = new YtdReader().Read(SultanYtd, report);

        Assert.True(textures.Count >= 3, "sultan.ytd carries at least 3 textures");
        Assert.All(textures, t => Assert.Equal(t.Width * t.Height * 4, t.Pixels.Length));
        Assert.All(textures, t => Assert.Equal(TextureFormat.Rgba8, t.Format));
        Assert.Contains(textures, t => t.Name.Contains("sultan", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReadInto_StashesRawDictionaryForWriter()
    {
        if (!Available)
        {
            return;
        }

        var report = new Report();
        var vehicle = new Vehicle { Name = "sultan" };
        new YtdReader().ReadInto(vehicle, SultanYtd, report);

        Assert.NotEmpty(vehicle.Textures);
        Assert.True(vehicle.Extras.ContainsKey("rage.textures.raw"));
    }
}

public class YftRoundTripTests
{
    private static readonly string SultanYft = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.yft"));

    private static readonly string SultanYtd = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.ytd"));

    private static bool Available => File.Exists(SultanYft);

    [Fact]
    public void RoundTrip_ProducesFunctionallyEqualIr()
    {
        if (!Available)
        {
            return; // local sample absent; skipping.
        }

        var report = new Report();
        var original = new YftReader().Read(SultanYft, new ReadOptions(), report);
        if (File.Exists(SultanYtd))
        {
            new YtdReader().ReadInto(original, SultanYtd, report);
        }

        var outDir = Path.Combine(Path.GetTempPath(), "vehicleforge-rt-test");
        if (Directory.Exists(outDir))
        {
            Directory.Delete(outDir, recursive: true);
        }

        var written = new YftWriter().Write(original, outDir, new WriteOptions(), report);
        Assert.True(File.Exists(written.OutputPath));

        // Same-format round-trip: re-read must be functionally equal.
        var reread = new YftReader().Read(written.OutputPath, new ReadOptions(), report);
        Assert.Equal(original.Skeleton.Count, reread.Skeleton.Count);
        Assert.Equal(original.Parts.Count, reread.Parts.Count);
        Assert.Equal(original.Materials.Count, reread.Materials.Count);
        Assert.Equal(
            original.Parts.Sum(p => p.Meshes.Sum(m => m.Positions.Count)),
            reread.Parts.Sum(p => p.Meshes.Sum(m => m.Positions.Count)));
        Assert.Equal(
            original.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count)),
            reread.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count)));

        // Positions per part must not move (patch-in-place keeps vertex data).
        foreach (var part in original.Parts.Where(p => p.Meshes.Count > 0))
        {
            var counterpart = reread.Parts.FirstOrDefault(p => p.Name == part.Name && p.Meshes.Count > 0)
                ?? reread.Parts.First(p => p.Meshes.Count > 0);
            var oPos = part.Meshes.SelectMany(m => m.Positions).ToList();
            var rPos = counterpart.Meshes.SelectMany(m => m.Positions).ToList();
            Assert.Equal(oPos.Count, rPos.Count);
            for (var i = 0; i < oPos.Count; i++)
            {
                Assert.True((oPos[i] - rPos[i]).Length() < 1e-4f,
                    $"part '{part.Name}' vertex {i} moved by {(oPos[i] - rPos[i]).Length()}");
            }
        }

        Directory.Delete(outDir, recursive: true);
    }

    [Fact]
    public void RoundTrip_YtdPassesThrough()
    {
        if (!Available || !File.Exists(SultanYtd))
        {
            return;
        }

        var report = new Report();
        var vehicle = new YftReader().Read(SultanYft, new ReadOptions(), report);
        new YtdReader().ReadInto(vehicle, SultanYtd, report);

        var outDir = Path.Combine(Path.GetTempPath(), "vehicleforge-rt-test-ytd");
        if (Directory.Exists(outDir))
        {
            Directory.Delete(outDir, recursive: true);
        }

        var written = new YtdWriter().Write(vehicle, outDir, report);
        Assert.True(File.Exists(written));

        var reread = new YtdReader().Read(written, report);
        Assert.Equal(vehicle.Textures.Count, reread.Count);
        foreach (var texture in reread)
        {
            Assert.Equal(texture.Width * texture.Height * 4, texture.Pixels.Length);
        }

        Directory.Delete(outDir, recursive: true);
    }
}
