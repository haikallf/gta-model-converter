using System.Numerics;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using Xunit;

namespace VehicleForge.Tests.Core;

/// <summary>
/// M7 task 8: the quality report. Generated vs converted counts come from
/// the pipeline's Extras (generated.textures, v.glass, v.damagedChildren);
/// the markdown is deterministic and lists warnings.
/// </summary>
public class QualityReportTests
{
    private static Vehicle MakeVehicle()
    {
        var vehicle = new Vehicle { Name = "vf_test" };

        vehicle.AddMaterial(new Material { Name = "paint", Role = MaterialRole.PaintPrimary, Textures = { Diffuse = "diffuse" } });
        vehicle.AddTexture(new Texture { Name = "diffuse", Width = 8, Height = 8, Format = TextureFormat.Rgba8, Pixels = new byte[8 * 8 * 4] });
        vehicle.AddTexture(new Texture { Name = "diffuse_n", Width = 8, Height = 8, Format = TextureFormat.Rgba8, Pixels = new byte[8 * 8 * 4], IsGenerated = true });

        var mesh = new Mesh { Name = "body", Positions = [Vector3.Zero, Vector3.One, Vector3.UnitX], Indices = [0, 1, 2], MaterialIndex = 0 };
        vehicle.AddPart(new Part { Name = "chassis", Meshes = { mesh } });
        vehicle.AddPart(new Part { Name = "vf_seat_dside_f", Meshes = { mesh } });

        vehicle.Extras["generated.textures"] = new List<string> { "diffuse_n" };
        vehicle.Extras["v.glass"] = new List<Dictionary<string, object>>
        {
            new() { ["part"] = "windscreen", ["triangles"] = 4, ["state"] = "intact" },
        };
        vehicle.Extras["v.damagedChildren"] = 2;
        return vehicle;
    }

    [Fact]
    public void Collect_SeparatesGeneratedFromConverted()
    {
        var summary = VehicleForge.Core.Reporting.QualityReport.Collect(MakeVehicle());

        Assert.Equal("vf_test", summary.VehicleName);
        Assert.Equal(1, summary.GeneratedTextures);   // diffuse_n
        Assert.Equal(1, summary.ConvertedTextures);   // diffuse
        Assert.Equal(1, summary.GlassParts);
        Assert.Equal(4, summary.GlassTriangles);
        Assert.Equal(2, summary.DamagedParts);
        Assert.Equal(1, summary.InteriorParts);       // vf_seat_dside_f
        Assert.Equal(2, summary.TotalTriangles);      // 2 meshes × 1 triangle
    }

    [Fact]
    public void Markdown_IsDeterministic_AndIncludesWarnings()
    {
        var report = new Report();
        report.Warn("VF-TST-301", "a warning message");

        var vehicle = MakeVehicle();
        var md1 = VehicleForge.Core.Reporting.QualityReport.WriteMarkdown(VehicleForge.Core.Reporting.QualityReport.Collect(vehicle), report);
        var md2 = VehicleForge.Core.Reporting.QualityReport.WriteMarkdown(VehicleForge.Core.Reporting.QualityReport.Collect(vehicle), report);

        Assert.Equal(md1, md2);
        Assert.Contains("Generated textures | 1", md1);
        Assert.Contains("`diffuse_n`", md1);
        Assert.Contains("VF-TST-301", md1);
        Assert.Contains("a warning message", md1);
    }
}
