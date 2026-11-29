using System.Numerics;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Validation;
using VehicleForge.Formats.Rw.Dff;
using VehicleForge.Formats.Rw.Txd;
using VehicleForge.Tests.Fixtures;
using Xunit;namespace VehicleForge.Tests.Dff;

public class DffReaderTests
{
    private static Vehicle ReadSynthetic(Report report)
    {
        var dff = SyntheticVehicle.BuildCarDff();
        var path = Path.Combine(Path.GetTempPath(), $"vf-test-{Guid.NewGuid():N}.dff");
        File.WriteAllBytes(path, dff);
        try
        {
            return new DffReader().Read(path, new ReadOptions(), report);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Read_BuildsSkeletonFromFrames()
    {
        var vehicle = ReadSynthetic(new Report());
        Assert.Equal(6, vehicle.Skeleton.Count);
        Assert.Equal("chassis", vehicle.Skeleton[0].Name);
        Assert.Equal("wheel_lf_dummy", vehicle.Skeleton[1].Name);
        Assert.Equal(0, vehicle.Skeleton[1].ParentIndex);
    }

    [Fact]
    public void Read_AppliesSemanticTags()
    {
        var vehicle = ReadSynthetic(new Report());
        Assert.Equal(SemanticTag.Chassis, vehicle.Skeleton[0].SemanticTag);
        Assert.Equal(SemanticTag.WheelFrontLeft, vehicle.Skeleton[1].SemanticTag);
        Assert.Equal(SemanticTag.DoorFrontLeft, vehicle.Skeleton[5].SemanticTag);
    }

    [Fact]
    public void Read_ReadsVerticesNormalsUvs()
    {
        var vehicle = ReadSynthetic(new Report());
        var body = vehicle.Parts.First(p => p.Name == "chassis");
        var mesh = Assert.Single(body.Meshes);
        Assert.Equal(8, mesh.Positions.Count);
        Assert.Equal(8, mesh.Normals!.Count);
        Assert.Equal(8, mesh.UV0!.Count);
        Assert.Equal(36, mesh.Indices.Count); // 12 triangles

        // Asymmetry preserved: max X is 0.9, min X is -0.7 (R12 mirroring check).
        Assert.Equal(0.9f, mesh.Positions.Max(p => p.X), 5);
        Assert.Equal(-0.7f, mesh.Positions.Min(p => p.X), 5);
    }

    [Fact]
    public void Read_BindsAtomicsToFrames()
    {
        var vehicle = ReadSynthetic(new Report());
        // All six atomics reference geometry 0, so every part has one mesh.
        Assert.All(vehicle.Parts, p => Assert.Single(p.Meshes));
        var wheelLf = vehicle.Parts.First(p => p.Name == "wheel_lf_dummy");
        Assert.NotNull(wheelLf.Meshes[0]);
    }

    [Fact]
    public void Read_KeepsFrameTranslations()
    {
        var vehicle = ReadSynthetic(new Report());
        var wheelLf = vehicle.Skeleton.First(b => b.Name == "wheel_lf_dummy");
        Assert.Equal(new Vector3(-0.8f, 0, 1.3f), wheelLf.LocalTransform.Translation);
    }

    [Fact]
    public void Read_RecordsMaterialAndTextureName()
    {
        var vehicle = ReadSynthetic(new Report());
        var material = Assert.Single(vehicle.Materials);
        Assert.Equal("bodywork", material.Textures.Diffuse);
    }

    [Fact]
    public void Read_ProducesValidIr()
    {
        var report = new Report();
        var vehicle = ReadSynthetic(report);
        IrValidator.Validate(vehicle, report);
        Assert.False(report.HasErrors);
    }
}

public class TxdReaderTests
{
    [Fact]
    public void Read_DecodesRgba8888()
    {
        var txd = SyntheticVehicle.BuildCarTxd();
        var path = Path.Combine(Path.GetTempPath(), $"vf-test-{Guid.NewGuid():N}.txd");
        File.WriteAllBytes(path, txd);
        try
        {
            var report = new Report();
            var textures = new TxdReader().Read(path, report);
            var texture = Assert.Single(textures);
            Assert.Equal("bodywork", texture.Name);
            Assert.Equal(4, texture.Width);
            Assert.Equal(4, texture.Height);
            Assert.Equal(4 * 4 * 4, texture.Pixels.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
