using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Mapping;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Validation;
using VehicleForge.Tests.Fixtures;
using Xunit;

namespace VehicleForge.Tests.Core;

public class IrValidatorTests
{
    private static Vehicle ValidVehicle()
    {
        var vehicle = new Vehicle { Name = "test" };
        vehicle.AddBone(new Bone { Name = "chassis", LocalTransform = System.Numerics.Matrix4x4.Identity });
        vehicle.AddBone(new Bone { Name = "wheel_lf_dummy", ParentIndex = 0, LocalTransform = System.Numerics.Matrix4x4.Identity });
        vehicle.AddMaterial(new Material { Name = "paint" });
        vehicle.AddTexture(new Texture { Name = "bodywork", Width = 2, Height = 2, Pixels = new byte[2 * 2 * 4] });
        var part = new Part { Name = "chassis", BoneIndex = 0 };
        part.Meshes.Add(new Mesh
        {
            Name = "m",
            Positions = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)],
            Indices = [0, 1, 2],
            MaterialIndex = 0,
        });
        vehicle.AddPart(part);
        return vehicle;
    }

    [Fact]
    public void Validate_PassesCleanVehicle()
    {
        var report = new Report();
        IrValidator.Validate(ValidVehicle(), report);
        Assert.False(report.HasErrors);
    }

    [Fact]
    public void Validate_FailsMeshWithOutOfRangeMaterial()
    {
        var vehicle = ValidVehicle();
        vehicle.Parts[0].Meshes[0].MaterialIndex = 99;
        var report = new Report();
        IrValidator.Validate(vehicle, report);
        Assert.True(report.HasErrors);
        Assert.Contains(report.Entries, e => e.Code == "VF-IR-111");
    }

    [Fact]
    public void Validate_FailsBoneParentAfterChild()
    {
        var vehicle = ValidVehicle();
        vehicle.Skeleton[1].ParentIndex = 1; // self-parent (>= own index)
        var report = new Report();
        IrValidator.Validate(vehicle, report);
        Assert.True(report.HasErrors);
        Assert.Contains(report.Entries, e => e.Code == "VF-IR-102");
    }

    [Fact]
    public void Validate_FailsMismatchedArrayLengths()
    {
        var vehicle = ValidVehicle();
        vehicle.Parts[0].Meshes[0].Normals = [new(0, 1, 0)];
        var report = new Report();
        IrValidator.Validate(vehicle, report);
        Assert.True(report.HasErrors);
        Assert.Contains(report.Entries, e => e.Code == "VF-IR-113");
    }

    [Fact]
    public void Validate_WarnsOnMissingTextureReference()
    {
        var vehicle = ValidVehicle();
        vehicle.Materials[0].Textures.Diffuse = "not_there";
        var report = new Report();
        IrValidator.Validate(vehicle, report);
        Assert.False(report.HasErrors);
        Assert.Contains(report.Entries, e => e.Code == "VF-IR-120");
    }
}

public class FrameNameMapTests
{
    [Theory]
    [InlineData("chassis", SemanticTag.Chassis)]
    [InlineData("wheel_lf_dummy", SemanticTag.WheelFrontLeft)]
    [InlineData("wheel_rb_dummy", SemanticTag.WheelRearRight)]
    [InlineData("door_lf_dummy", SemanticTag.DoorFrontLeft)]
    [InlineData("bonnet_dummy", SemanticTag.Bonnet)]
    [InlineData("windscreen_dummy", SemanticTag.Windscreen)]
    [InlineData("exhaust_ok", SemanticTag.Exhaust)]
    [InlineData("unknown_frame", SemanticTag.None)]
    public void Lookup_MapsKnownNames(string frameName, SemanticTag expected)
    {
        Assert.Equal(expected, FrameNameMap.Lookup(frameName));
    }

    [Theory]
    [InlineData("door_lf_dummy", PartState.Intact)]
    [InlineData("door_lf_dam", PartState.Damaged)]
    [InlineData("exhaust_ok", PartState.Intact)]
    public void StateOf_ReadsSuffix(string frameName, PartState expected)
    {
        Assert.Equal(expected, FrameNameMap.StateOf(frameName));
    }

    [Theory]
    [InlineData("chassis_vlo", true)]
    [InlineData("chassis", false)]
    public void IsLowDetail_ReadsVloSuffix(string frameName, bool expected)
    {
        Assert.Equal(expected, FrameNameMap.IsLowDetail(frameName));
    }
}

public class ReportTests
{
    [Fact]
    public void Counts_Severities()
    {
        var report = new Report();
        report.Info("VF-T-001", "info");
        report.Warn("VF-T-002", "warn");
        report.Error("VF-T-003", "error");
        Assert.Equal(1, report.ErrorCount);
        Assert.Equal(1, report.WarningCount);
        Assert.True(report.HasErrors);
    }

    [Fact]
    public void Markdown_ContainsTable()
    {
        var report = new Report();
        report.Warn("VF-T-002", "a warning with | pipe");
        var md = ReportFormat.ToMarkdown(report);
        Assert.Contains("VF-T-002", md);
        Assert.Contains("\\|", md); // pipe escaped
    }

    [Fact]
    public void Json_RoundTripsCounts()
    {
        var report = new Report();
        report.Warn("VF-T-002", "w");
        var json = ReportFormat.ToJson(report);
        Assert.Contains("\"warningCount\": 1", json);
    }
}
