using VehicleForge.Core.Ir;
using VehicleForge.Core.Packaging;
using VehicleForge.Core.Reporting;
using Xunit;

namespace VehicleForge.Tests.Packaging;

public class ModelNameRulesTests
{
    [Fact]
    public void ValidName_Passes()
    {
        Assert.Empty(ModelNameRules.Validate("vf_banshee_01"));
        Assert.Empty(ModelNameRules.Validate("mycar"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyName_Fails(string name)
    {
        Assert.NotEmpty(ModelNameRules.Validate(name));
    }

    [Fact]
    public void TooLongName_Fails()
    {
        Assert.NotEmpty(ModelNameRules.Validate("vehicle_with_a_way_too_long_name"));
    }

    [Theory]
    [InlineData("1car")]       // must start with a letter
    [InlineData("_car")]       // must start with a letter
    [InlineData("my car")]     // space not allowed
    [InlineData("my-car")]     // dash not allowed (breaks spawn-by-name)
    [InlineData("my.car")]     // dot not allowed
    public void InvalidNames_Fail(string name)
    {
        Assert.NotEmpty(ModelNameRules.Validate(name));
    }

    [Fact]
    public void ReservedName_Fails()
    {
        Assert.NotEmpty(ModelNameRules.Validate("dlcpacks"));
        Assert.NotEmpty(ModelNameRules.Validate("mods"));
    }

    [Fact]
    public void DuplicateName_Fails()
    {
        var existing = new[] { "vf_sultan_m5", "vf_banshee_m5" };
        Assert.NotEmpty(ModelNameRules.Validate("vf_banshee_m5", existing));
    }

    [Fact]
    public void HashCollision_IsDetected()
    {
        // A verified Jenkins one-at-a-time collision: 'c51200' and 'c55564'
        // both hash to 0x323C858E.
        Assert.Equal(ModelNameRules.JenkinsHash("c51200"), ModelNameRules.JenkinsHash("c55564"));

        var existing = new List<string> { "c51200" };
        Assert.NotEmpty(ModelNameRules.Validate("c55564", existing));
    }

    [Fact]
    public void ValidateAndReport_ReportsProblems()
    {
        var report = new Report();
        Assert.False(ModelNameRules.ValidateAndReport("my car", report));
        Assert.Contains(report.Entries, e => e.Code == "VF-NAM-301");
    }
}

public class SaHandlingParserTests
{
    /// <summary>The SA banshee line (from the install's handling.cfg), 36 columns.</summary>
    private const string BansheeLine =
        "BANSHEE      1400.0    3000.0   2.0    0.0 0.0 -0.20 70  0.75 0.89 0.50 \t5 200.0 33.0 10.0 R P \t8.0   0.52 0 34.0  \t1.6  0.10  5.0   0.30 -0.15 0.5  0.3\t\t0.15 0.49 45000 \t2004\t\t200000\t\t1  1\t1";

    [Fact]
    public void ParsesTheBansheeLine()
    {
        Assert.True(SaHandlingParser.TryParseLine(BansheeLine, out var entry, out _));
        Assert.NotNull(entry);
        Assert.Equal("BANSHEE", entry!.Name);
        Assert.Equal(1400.0m, entry.Mass);
        Assert.Equal(3000.0m, entry.TurnMass);
        Assert.Equal(2.0m, entry.DragMult);
        Assert.Equal(-0.20m, entry.ComZ);
        Assert.Equal(70m, entry.PercentSubmerged);
        Assert.Equal(5, entry.NumberOfGears);
        Assert.Equal(200.0m, entry.MaxVelocityKmh);
        Assert.Equal(33.0m, entry.EngineAcceleration);
        Assert.Equal(10.0m, entry.EngineInertia);
        Assert.Equal("R", entry.DriveType);
        Assert.Equal("P", entry.EngineType);
        Assert.Equal(8.0m, entry.BrakeDeceleration);
        Assert.Equal(0.52m, entry.BrakeBias);
        Assert.False(entry.Abs);
        Assert.Equal(34.0m, entry.SteeringLock);
        Assert.Equal(1.6m, entry.SuspensionForceLevel);
        Assert.Equal(0.10m, entry.SuspensionDamping);
        Assert.Equal(5.0m, entry.SuspensionHighSpdDamp);
        Assert.Equal(0.30m, entry.SuspensionUpperLimit);
        Assert.Equal(-0.15m, entry.SuspensionLowerLimit);
        Assert.Equal(0.5m, entry.SuspensionBias);
        Assert.Equal(0.3m, entry.SuspensionAntiDive);
        Assert.Equal(0.15m, entry.SeatOffset);
        Assert.Equal(0.49m, entry.CollisionDamageMult);
        Assert.Equal(45000, entry.MonetaryValue);
        Assert.Equal("2004", entry.ModelFlags);
        Assert.Equal("200000", entry.HandlingFlags);
    }

    [Fact]
    public void CommentsAndBlanks_AreSkipped()
    {
        var path = Path.Combine(Path.GetTempPath(), "vehicleforge-handling-test.cfg");
        File.WriteAllText(path, "; a comment\n\n" + BansheeLine + "\n");
        var report = new Report();
        var entries = SaHandlingParser.ParseFile(path, report);
        File.Delete(path);

        Assert.Single(entries);
        Assert.Equal("BANSHEE", entries[0].Name);
        Assert.False(report.HasErrors);
    }

    [Fact]
    public void ShortLine_IsReported()
    {
        Assert.False(SaHandlingParser.TryParseLine("BANSHEE 1400.0 2.0", out _, out var error));
        Assert.Contains("36 columns", error);
    }

    [Fact]
    public void RealHandlingCfg_Parses_WhenPresent()
    {
        var cfg = VehicleForge.Tests.TestPaths.SaHandlingCfg;
        if (!File.Exists(cfg))
        {
            return; // SA install absent; skipping.
        }

        var report = new Report();
        var entries = SaHandlingParser.ParseFile(cfg, report);
        Assert.True(entries.Count > 150, $"expected ~200 vehicle entries, found {entries.Count}");
        Assert.Contains(entries, e => e.Name == "BANSHEE");
        Assert.Contains(entries, e => e.Name == "SULTAN");
        Assert.Contains(entries, e => e.Name == "INFERNUS");
    }
}
