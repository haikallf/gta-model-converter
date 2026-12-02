using System.Xml.Linq;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Packaging;
using VehicleForge.Core.Reporting;
using Xunit;

namespace VehicleForge.Tests.Packaging;

public class CarcolsModKitTests
{
    private static string TemplatesDir => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "templates"));

    private static bool TemplatesAvailable => Directory.Exists(TemplatesDir);

    private static Vehicle SampleVehicle() => new()
    {
        Name = "vf_mod_car",
        Kind = VehicleKind.Car,
    };

    [Fact]
    public void WritesVisibleMods_FromModParts()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var options = new AddonOptions
        {
            ModParts =
            [
                new Dictionary<string, object> { ["name"] = "vfmod_spoiler", ["slot"] = "Spoiler", ["bone"] = "boot", ["synthesized"] = true },
                new Dictionary<string, object> { ["name"] = "vfmod_exhaust", ["slot"] = "Exhaust", ["bone"] = "chassis", ["synthesized"] = true },
            ],
        };

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_mod_car", null, "car-2door", report, options: options);

        var carcols = XDocument.Parse(metas["carcols.meta"]);
        var mods = carcols.Descendants("visibleMods").Elements("Item").ToList();
        Assert.Equal(2, mods.Count);

        var spoiler = mods[0];
        Assert.Equal("vfmod_spoiler", (string?)spoiler.Element("modelName"));
        Assert.Equal("VMT_SPOILER", (string?)spoiler.Element("type"));
        Assert.Equal("boot", (string?)spoiler.Element("bone"));

        var exhaust = mods[1];
        Assert.Equal("VMT_EXHAUST", (string?)exhaust.Element("type"));
        Assert.Equal("chassis", (string?)exhaust.Element("bone"));
    }

    [Fact]
    public void WritesLiveryNames_FromThePaintAsLiverySet()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var options = new AddonOptions
        {
            Liveries = ["vf_mod_car_sign_1", "vf_mod_car_sign_2"],
        };

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_mod_car", null, "car-2door", report, options: options);

        var carcols = XDocument.Parse(metas["carcols.meta"]);
        var liveries = carcols.Descendants("liveryNames").Elements("Item").Select(e => (string?)e).ToList();
        Assert.Equal(2, liveries.Count);
        Assert.Contains("vf_mod_car_sign_1", liveries);
        Assert.Contains("vf_mod_car_sign_2", liveries);
    }

    [Fact]
    public void DefaultCarcols_KeepsTheTemplateModkit()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_mod_car", null, "car-2door", report);

        var carcols = XDocument.Parse(metas["carcols.meta"]);
        var liveries = carcols.Descendants("liveryNames").Elements("Item").Select(e => (string?)e).ToList();
        Assert.Equal(6, liveries.Count);
        Assert.Equal("vf_mod_car_LV1", liveries[0]);
    }

    /// <summary>M8 carcols with mods/liveries must still pass the meta validator.</summary>
    [Fact]
    public void CarcolsWithModsAndLiveries_PassesValidation()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var options = new AddonOptions
        {
            ModParts = [new Dictionary<string, object> { ["name"] = "vfmod_spoiler", ["slot"] = "Spoiler", ["bone"] = "boot", ["synthesized"] = true }],
            Liveries = ["vf_mod_car_sign_1", "vf_mod_car_sign_2"],
        };

        var report = new Report();
        var generator = new VehicleMetaGenerator(TemplatesDir);
        var metas = generator.Generate(SampleVehicle(), "vf_mod_car", null, "car-2door", report, options: options);

        Assert.True(MetaValidator.Validate(metas, "vf_mod_car", report), "the modded carcols must validate");
    }
}
