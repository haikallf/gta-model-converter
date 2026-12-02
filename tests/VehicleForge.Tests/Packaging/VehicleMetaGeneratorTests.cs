using System.Xml.Linq;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Packaging;
using VehicleForge.Core.Reporting;
using Xunit;

namespace VehicleForge.Tests.Packaging;

public class VehicleMetaGeneratorTests
{
    private static string TemplatesDir => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "templates"));

    private static bool TemplatesAvailable => Directory.Exists(TemplatesDir);

    private static Vehicle SampleVehicle() => new()
    {
        Name = "vf_test_car",
        Kind = VehicleKind.Car,
    };

    private static readonly string[] ExpectedMetas =
    {
        "vehicles.meta", "handling.meta", "carvariations.meta", "carcols.meta",
        "vehiclelayouts.meta", "dlctext.meta", "contentunlocks.meta", "shop_vehicle.meta",
    };

    [Fact]
    public void GeneratesTheFullMetaSet()
    {
        if (!TemplatesAvailable)
        {
            return; // templates absent; skipping.
        }

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_test_car", SaHandlingSample(), "car-2door", report);

        Assert.Equal(ExpectedMetas.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray(),
            metas.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    [Fact]
    public void AllMetas_AreWellFormedAndSubstituted()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_test_car", SaHandlingSample(), "car-2door", report);

        foreach (var (name, text) in metas)
        {
            Assert.DoesNotContain("{{", text);
            var doc = XDocument.Parse(text); // throws when malformed
            Assert.NotNull(doc.Root);
        }
    }

    /// <summary>Golden snapshot: the vehicles.meta of a 2-door add-on (layout/seat selection).</summary>
    [Fact]
    public void VehiclesMeta_2Door_UsesStandardLayout()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_test_car", null, "car-2door", report);

        var vehicles = XDocument.Parse(metas["vehicles.meta"]);
        var item = vehicles.Descendants("InitDatas").Elements("Item").Single();
        Assert.Equal("vf_test_car", (string?)item.Element("modelName"));
        Assert.Equal("vf_test_car", (string?)item.Element("txdName"));
        Assert.Equal("vf_test_car", (string?)item.Element("handlingId"));
        Assert.Equal("Vf_test_car", (string?)item.Element("gameName"));
        Assert.Equal("LAYOUT_STANDARD", (string?)item.Element("layout"));

        // txdRelationships binds the model texture dictionary to vehshare.
        Assert.Equal("vehshare", (string?)vehicles.Descendants("parent").First());
        Assert.Equal("vf_test_car", (string?)vehicles.Descendants("child").First());
    }

    /// <summary>
    /// Golden snapshot: the 4-door profile also uses LAYOUT_STANDARD — the
    /// 4-door layout left the vehicle un-enterable in-game (2026-12-02) until a
    /// 4-door layout is authored and verified.
    /// </summary>
    [Fact]
    public void VehiclesMeta_4Door_UsesStandardLayout()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_test_car", null, "car-4door", report);

        var vehicles = XDocument.Parse(metas["vehicles.meta"]);
        Assert.Equal("LAYOUT_STANDARD", (string?)vehicles.Descendants("layout").First());
    }

    [Fact]
    public void CarvariationsMeta_ReferencesTheModel()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_test_car", null, "car-2door", report);

        var variations = XDocument.Parse(metas["carvariations.meta"]);
        Assert.Equal("vf_test_car", (string?)variations.Descendants("modelName").First());
        Assert.NotEmpty(variations.Descendants("Item").Where(e => e.Name == "Item"));
    }

    /// <summary>Handling conversion table (checkpoint C6.2): direct/converted fields.</summary>
    [Fact]
    public void HandlingMeta_ConvertsTheSaEntry()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_test_car", SaHandlingSample(), "car-2door", report);

        var handling = XDocument.Parse(metas["handling.meta"]);
        var item = handling.Descendants("Item").First(e => e.Element("handlingName")?.Value == "vf_test_car");

        // Direct: mass, drag, brake bias, steering lock.
        Assert.Equal("1400.000000", (string?)item.Element("fMass")?.Attribute("value"));
        Assert.Equal("2.000000", (string?)item.Element("fInitialDragCoeff")?.Attribute("value"));
        Assert.Equal("0.520000", (string?)item.Element("fBrakeBiasFront")?.Attribute("value"));
        Assert.Equal("34.000000", (string?)item.Element("fSteeringLock")?.Attribute("value"));

        // Converted: SA max velocity 200 km/h -> 55.556 m/s drive velocity.
        Assert.Equal("55.555556", (string?)item.Element("fDriveMaxFlatVelocity")?.Attribute("value"));

        // Converted: SA engine acceleration 33.0 -> drive force 3.3.
        Assert.Equal("3.300000", (string?)item.Element("fInitialDriveForce")?.Attribute("value"));

        // Drive type R -> rear drive bias 0.2.
        Assert.Equal("0.200000", (string?)item.Element("fDriveBiasFront")?.Attribute("value"));

        // Gears direct.
        Assert.Equal("5", (string?)item.Element("nInitialDriveGears")?.Attribute("value"));

        // Suspension direct (SA values are already in the V range).
        Assert.Equal("0.300000", (string?)item.Element("fSuspensionUpperLimit")?.Attribute("value"));
        Assert.Equal("-0.150000", (string?)item.Element("fSuspensionLowerLimit")?.Attribute("value"));
    }

    [Fact]
    public void HandlingMeta_NoSaEntry_UsesTemplateDefaults()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_test_car", null, "car-2door", report);

        // The default item is emitted with the model name, and a warning is logged.
        var handling = XDocument.Parse(metas["handling.meta"]);
        Assert.Contains(handling.Descendants("handlingName"), e => e.Value == "vf_test_car");
        Assert.Contains(report.Entries, e => e.Code == "VF-HND-302");
    }

    /// <summary>
    /// The game-proven route (D42): the add-on reuses the stock handling of the
    /// template vehicle — vehicles.meta names the stock handling id and
    /// handling.meta stays empty (no custom entry).
    /// </summary>
    [Fact]
    public void StockHandlingRoute_UsesTheStockIdAndAnEmptyHandlingFile()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_test_car", null, "car-2door", report,
                stockHandlingId: "banshee", stockMakeName: "banshee");

        var vehicles = XDocument.Parse(metas["vehicles.meta"]);
        var item = vehicles.Descendants("InitDatas").Elements("Item").Single();
        Assert.Equal("banshee", (string?)item.Element("handlingId"));
        Assert.Equal("banshee", (string?)item.Element("vehicleMakeName"));
        Assert.Equal("banshee_COVER_OFFSET_INFO", (string?)item.Element("coverBoundOffsets"));

        // handling.meta carries no handling item (the stock entry is used).
        var handling = XDocument.Parse(metas["handling.meta"]);
        Assert.Empty(handling.Descendants("handlingName"));
        Assert.False(metas["handling.meta"].Contains("{{", StringComparison.Ordinal));
    }

    /// <summary>The full set must pass MetaValidator (checkpoint C6.1).</summary>
    [Fact]
    public void GeneratedMetas_PassValidation()
    {
        if (!TemplatesAvailable)
        {
            return;
        }

        var report = new Report();
        var metas = new VehicleMetaGenerator(TemplatesDir)
            .Generate(SampleVehicle(), "vf_test_car", SaHandlingSample(), "car-2door", report);

        Assert.True(MetaValidator.Validate(metas, "vf_test_car", report),
            string.Join("\n", report.Entries.Where(e => e.Severity == Severity.Error).Select(e => $"{e.Code}: {e.Message}")));
        Assert.False(report.HasErrors);
    }

    private static SaHandlingEntry SaHandlingSample() => new(
        Name: "BANSHEE",
        Mass: 1400.0m, TurnMass: 3000.0m, DragMult: 2.0m,
        ComX: 0.0m, ComY: 0.0m, ComZ: -0.20m, PercentSubmerged: 70m,
        TractionMultiplier: 0.75m, TractionLoss: 0.89m, TractionBias: 0.50m,
        NumberOfGears: 5, MaxVelocityKmh: 200.0m, EngineAcceleration: 33.0m, EngineInertia: 10.0m,
        DriveType: "R", EngineType: "P",
        BrakeDeceleration: 8.0m, BrakeBias: 0.52m, Abs: false, SteeringLock: 34.0m,
        SuspensionForceLevel: 1.6m, SuspensionDamping: 0.10m, SuspensionHighSpdDamp: 5.0m,
        SuspensionUpperLimit: 0.30m, SuspensionLowerLimit: -0.15m, SuspensionBias: 0.5m,
        SuspensionAntiDive: 0.3m, SeatOffset: 0.15m, CollisionDamageMult: 0.49m,
        MonetaryValue: 45000, ModelFlags: "2004", HandlingFlags: "200000",
        FrontLights: 1, RearLights: 1, AnimGroup: 1);
}

public class MetaValidatorTests
{
    [Fact]
    public void MalformedXml_IsReported()
    {
        var report = new Report();
        var metas = new Dictionary<string, string> { ["vehicles.meta"] = "<not-closed" };

        Assert.False(MetaValidator.Validate(metas, "vf_test_car", report));
        Assert.Contains(report.Entries, e => e.Code == "VF-VAL-310");
    }

    [Fact]
    public void UnsubstitutedPlaceholder_IsReported()
    {
        var report = new Report();
        var vehicles =
            "<CVehicleModelInfo__InitDataList><InitDatas><Item><modelName>{{MODEL}}</modelName>" +
            "<txdName>x</txdName><handlingId>x</handlingId><layout>LAYOUT_STANDARD</layout></Item></InitDatas></CVehicleModelInfo__InitDataList>";
        var metas = new Dictionary<string, string> { ["vehicles.meta"] = vehicles };

        Assert.False(MetaValidator.Validate(metas, "vf_test_car", report));
        Assert.Contains(report.Entries, e => e.Code == "VF-VAL-311");
    }

    [Fact]
    public void MismatchedModelName_IsReported()
    {
        var report = new Report();
        var vehicles =
            "<CVehicleModelInfo__InitDataList><InitDatas><Item><modelName>other_car</modelName>" +
            "<txdName>other_car</txdName><handlingId>other_car</handlingId><layout>LAYOUT_STANDARD</layout></Item></InitDatas></CVehicleModelInfo__InitDataList>";
        var metas = new Dictionary<string, string> { ["vehicles.meta"] = vehicles };

        Assert.False(MetaValidator.Validate(metas, "vf_test_car", report));
        Assert.Contains(report.Entries, e => e.Code == "VF-VAL-313");
    }

    [Fact]
    public void CleanSet_Passes()
    {
        var report = new Report();
        var vehicles =
            "<CVehicleModelInfo__InitDataList><InitDatas><Item><modelName>vf_test_car</modelName>" +
            "<txdName>vf_test_car</txdName><handlingId>vf_test_car</handlingId><layout>LAYOUT_STANDARD</layout></Item></InitDatas></CVehicleModelInfo__InitDataList>";
        var variations = "<CVehicleModelInfoVariation><variationData><Item><modelName>vf_test_car</modelName></Item></variationData></CVehicleModelInfoVariation>";
        var carcols = "<CVehicleModelInfoVarGlobal><Kits><Item><liveryNames><Item>vf_test_car_LV1</Item></liveryNames></Item></Kits></CVehicleModelInfoVarGlobal>";
        var handling = "<CHandlingDataMgr><HandlingData><Item><handlingName>vf_test_car</handlingName></Item></HandlingData></CHandlingDataMgr>";
        var metas = new Dictionary<string, string>
        {
            ["vehicles.meta"] = vehicles,
            ["carvariations.meta"] = variations,
            ["carcols.meta"] = carcols,
            ["handling.meta"] = handling,
        };

        Assert.True(MetaValidator.Validate(metas, "vf_test_car", report));
        Assert.False(report.HasErrors);
    }

    [Fact]
    public void WrongRootElement_IsReported()
    {
        var report = new Report();
        var dlctext = "<CVehicleLayouts></CVehicleLayouts>"; // wrong root (game expects CExtraTextMetaFile)
        var metas = new Dictionary<string, string> { ["dlctext.meta"] = dlctext };

        Assert.False(MetaValidator.Validate(metas, "vf_test_car", report));
        Assert.Contains(report.Entries, e => e.Code == "VF-VAL-318");
    }
}

public class InstallGuideTests
{
    private static readonly string[] GuideContents =
        { "content.xml", "setup2.xml", "x64\\levels\\gta5\\vehicles.rpf\\vf_test_car.yft" };

    [Fact]
    public void Build_HasTheExactPathsAndRemovalSteps()
    {
        var guide = InstallGuide.Build(
            "vf_test_car", "vf_test_car", @"D:\Games\GTAV Enhanced", GuideContents);

        Assert.Contains("onigiri\\dlcpacks\\vf_test_car\\dlc.rpf", guide);
        Assert.Contains("onigiri\\common\\data\\dlclist.xml", guide);
        Assert.Contains("<Item>dlcpacks:/vf_test_car/</Item>", guide);
        Assert.Contains("vf_test_car.yft", guide);
        Assert.Contains("0x80000003", guide); // the mods.rpf crash note
        Assert.Contains("Removal", guide);
        Assert.Contains("No stock vehicle is replaced", guide);
    }
}
