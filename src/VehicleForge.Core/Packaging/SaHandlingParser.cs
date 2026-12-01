using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Packaging;

/// <summary>One SA handling.cfg entry, positional columns A..aj.</summary>
public sealed record SaHandlingEntry(
    string Name,
    decimal Mass,
    decimal TurnMass,
    decimal DragMult,
    decimal ComX,
    decimal ComY,
    decimal ComZ,
    decimal PercentSubmerged,
    decimal TractionMultiplier,
    decimal TractionLoss,
    decimal TractionBias,
    int NumberOfGears,
    decimal MaxVelocityKmh,
    decimal EngineAcceleration,
    decimal EngineInertia,
    string DriveType,      // F / R / 4
    string EngineType,     // P / D / E
    decimal BrakeDeceleration,
    decimal BrakeBias,
    bool Abs,
    decimal SteeringLock,
    decimal SuspensionForceLevel,
    decimal SuspensionDamping,
    decimal SuspensionHighSpdDamp,
    decimal SuspensionUpperLimit,
    decimal SuspensionLowerLimit,
    decimal SuspensionBias,
    decimal SuspensionAntiDive,
    decimal SeatOffset,
    decimal CollisionDamageMult,
    int MonetaryValue,
    string ModelFlags,
    string HandlingFlags,
    int FrontLights,
    int RearLights,
    int AnimGroup);

/// <summary>
/// Parses San Andreas <c>handling.cfg</c> data lines (fixed positional
/// columns; comments and blanks ignored) into <see cref="SaHandlingEntry"/>.
/// </summary>
public static class SaHandlingParser
{
    /// <summary>Parses the whole file; unparseable lines are reported (VF-HND-301) and skipped.</summary>
    public static List<SaHandlingEntry> ParseFile(string path, Report report)
    {
        var entries = new List<SaHandlingEntry>();
        foreach (var (line, number) in ReadDataLines(path))
        {
            if (TryParseLine(line, out var entry, out var error) && entry is not null)
            {
                entries.Add(entry);
            }
            else
            {
                report.Warn("VF-HND-301", $"handling.cfg line {number}: {error}");
            }
        }

        return entries;
    }

    /// <summary>Finds one vehicle's entry by name (case-insensitive).</summary>
    public static SaHandlingEntry? Find(string path, string vehicleName, Report report) =>
        ParseFile(path, report).FirstOrDefault(e => string.Equals(e.Name, vehicleName, StringComparison.OrdinalIgnoreCase));

    private static readonly char[] Separators = { ' ', '\t' };

    /// <summary>Parses one data line; returns null with a reason when it does not fit.</summary>
    public static bool TryParseLine(string line, out SaHandlingEntry? entry, out string error)
    {
        entry = null;
        var parts = line.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 36)
        {
            error = $"expected 36 columns, found {parts.Length}";
            return false;
        }

        var p = parts;
        try
        {
            entry = new SaHandlingEntry(
                Name: p[0],
                Mass: decimal.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture),
                TurnMass: decimal.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture),
                DragMult: decimal.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture),
                ComX: decimal.Parse(p[4], System.Globalization.CultureInfo.InvariantCulture),
                ComY: decimal.Parse(p[5], System.Globalization.CultureInfo.InvariantCulture),
                ComZ: decimal.Parse(p[6], System.Globalization.CultureInfo.InvariantCulture),
                PercentSubmerged: decimal.Parse(p[7], System.Globalization.CultureInfo.InvariantCulture),
                TractionMultiplier: decimal.Parse(p[8], System.Globalization.CultureInfo.InvariantCulture),
                TractionLoss: decimal.Parse(p[9], System.Globalization.CultureInfo.InvariantCulture),
                TractionBias: decimal.Parse(p[10], System.Globalization.CultureInfo.InvariantCulture),
                NumberOfGears: int.Parse(p[11], System.Globalization.CultureInfo.InvariantCulture),
                MaxVelocityKmh: decimal.Parse(p[12], System.Globalization.CultureInfo.InvariantCulture),
                EngineAcceleration: decimal.Parse(p[13], System.Globalization.CultureInfo.InvariantCulture),
                EngineInertia: decimal.Parse(p[14], System.Globalization.CultureInfo.InvariantCulture),
                DriveType: p[15],
                EngineType: p[16],
                BrakeDeceleration: decimal.Parse(p[17], System.Globalization.CultureInfo.InvariantCulture),
                BrakeBias: decimal.Parse(p[18], System.Globalization.CultureInfo.InvariantCulture),
                Abs: p[19] != "0",
                SteeringLock: decimal.Parse(p[20], System.Globalization.CultureInfo.InvariantCulture),
                SuspensionForceLevel: decimal.Parse(p[21], System.Globalization.CultureInfo.InvariantCulture),
                SuspensionDamping: decimal.Parse(p[22], System.Globalization.CultureInfo.InvariantCulture),
                SuspensionHighSpdDamp: decimal.Parse(p[23], System.Globalization.CultureInfo.InvariantCulture),
                SuspensionUpperLimit: decimal.Parse(p[24], System.Globalization.CultureInfo.InvariantCulture),
                SuspensionLowerLimit: decimal.Parse(p[25], System.Globalization.CultureInfo.InvariantCulture),
                SuspensionBias: decimal.Parse(p[26], System.Globalization.CultureInfo.InvariantCulture),
                SuspensionAntiDive: decimal.Parse(p[27], System.Globalization.CultureInfo.InvariantCulture),
                SeatOffset: decimal.Parse(p[28], System.Globalization.CultureInfo.InvariantCulture),
                CollisionDamageMult: decimal.Parse(p[29], System.Globalization.CultureInfo.InvariantCulture),
                MonetaryValue: int.Parse(p[30], System.Globalization.CultureInfo.InvariantCulture),
                ModelFlags: p[31],
                HandlingFlags: p.Length > 32 ? p[32] : "0",
                FrontLights: p.Length > 33 ? int.Parse(p[33], System.Globalization.CultureInfo.InvariantCulture) : 0,
                RearLights: p.Length > 34 ? int.Parse(p[34], System.Globalization.CultureInfo.InvariantCulture) : 0,
                AnimGroup: p.Length > 35 ? int.Parse(p[35], System.Globalization.CultureInfo.InvariantCulture) : 0);
            error = string.Empty;
            return true;
        }
        catch (FormatException ex)
        {
            error = $"numeric parse failed: {ex.Message}";
            return false;
        }
    }

    private static IEnumerable<(string Line, int Number)> ReadDataLines(string path)
    {
        var number = 0;
        foreach (var raw in File.ReadAllLines(path))
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';'))
            {
                continue;
            }

            // '%' (boat) and '!' (bike/plane/heli) sections use different,
            // incompatible record layouts; skip them silently (cars only).
            if (line.StartsWith('%') || line.StartsWith('!'))
            {
                continue;
            }

            yield return (line, number);
        }
    }
}
