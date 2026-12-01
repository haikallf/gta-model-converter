using VehicleForge.Core.Ir;
using VehicleForge.Core.Packaging;
using VehicleForge.Core.Reporting;
using Xunit;

namespace VehicleForge.Tests.Packaging;

/// <summary>
/// M7 task 7: paint finishing. SA carcols.dat colour pairs parse (comment
/// handling), map to the authored V palette subset conservatively, and land
/// in the generated carvariations.meta (deterministic, validated).
/// </summary>
public class SaCarColsTests
{
    private static string TemplatesDir => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "templates"));

    private static string WriteCarcols(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), "vf-carcols-" + Guid.NewGuid().ToString("N") + ".dat");
        File.WriteAllText(path, content);
        return path;
    }

    private const string SampleCarcols = """
        # test carcols (col entries at their real positions: index = line order)
        col
        0,0,0				# 0 black
        245,245,245			# 1 white
        42,119,161			# 2 police blue
        10,10,10			# 3 filler
        11,11,11			# 4 filler
        12,12,12			# 5 filler
        13,13,13			# 6 filler
        14,14,14			# 7 filler
        15,15,15			# 8 filler
        16,16,16			# 9 filler
        70,89,122			# 10 saxony blue poly
        17,17,17			# 11 filler
        93,126,141			# 12 jasper green poly
        88,89,90			# 13 pewter gray poly
        214,218,214			# 14 frost white

        car
        banshee, 12,12, 13,13, 1,1, 14,14
        """;

    [Fact]
    public void ParsesColours_IgnoringComments()
    {
        var path = WriteCarcols(SampleCarcols);
        var report = new Report();
        var result = SaCarColsParser.Find(path, "banshee", report);

        Assert.NotNull(result);
        Assert.Equal(4, result!.Pairs.Count);
        Assert.True(result.Pairs.All(p => p.Primary == p.Secondary)); // same-colour pairs
        Assert.False(report.HasErrors);
    }

    [Fact]
    public void MissingVehicle_ReportsAndReturnsNull()
    {
        var path = WriteCarcols(SampleCarcols);
        var report = new Report();
        var result = SaCarColsParser.Find(path, "infernus", report);

        Assert.Null(result);
        Assert.Contains(report.Entries, e => e.Code == "VF-COL-302");
    }

    [Fact]
    public void MapToV_MapsCloseColours_RejectsFar()
    {
        var colours = new List<(int R, int G, int B)> { (0, 0, 0), (245, 245, 245), (214, 218, 214) };

        // White and frost white map to a white entry of the authored palette.
        var white = SaCarColsParser.MapToV(colours, 1);
        Assert.NotNull(white);
        Assert.Equal(white, SaCarColsParser.MapToV(colours, 2));
        // A colour far from every authored entry → null (conservative fallback).
        var far = new List<(int R, int G, int B)> { (137, 24, 168) };
        Assert.Null(SaCarColsParser.MapToV(far, 0));
    }

    [Fact]
    public void Generator_SubstitutesColours_IntoCarvariations()
    {
        var path = WriteCarcols(SampleCarcols);
        var report = new Report();
        var colours = SaCarColsParser.Find(path, "banshee", report)!;

        var vehicle = new Vehicle { Name = "vf_test" };
        var generator = new VehicleMetaGenerator(TemplatesDir);
        var metas = generator.Generate(vehicle, "vf_test", null, "car-2door", report, saColours: colours);

        Assert.False(report.HasErrors);
        var carvariations = metas["carvariations.meta"];

        // The substituted colour items carry V indices from the mapping
        // (the mapped white value appears in the file).
        Assert.Contains("111", carvariations);
        Assert.Contains("VF-MET-104", report.Entries.Select(e => e.Code));

        // No placeholder remains.
        Assert.DoesNotContain("{{", carvariations);
    }
}
