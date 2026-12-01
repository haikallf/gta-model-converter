using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Packaging;

/// <summary>One SA carcols colour pair for a vehicle (indices into the SA colour table).</summary>
public sealed record SaCarColours(string VehicleName, IReadOnlyList<(int Primary, int Secondary)> Pairs);

/// <summary>
/// M7 task 7 (paint finishing): parses the SA carcols.dat colour table and
/// per-vehicle colour pairs, and converts an SA RGB pair into the closest V
/// carcols palette indices using a small AUTHORED subset of the classic V
/// palette (values are common modding knowledge, encoded from scratch — no
/// game files copied). When no SA colours exist or no colour is close enough,
/// the caller keeps the game-proven template defaults.
/// </summary>
public static class SaCarColsParser
{
    /// <summary>
    /// Authored subset of the classic V carcols palette (index → RGB).
    /// Only well-known standard entries; anything else falls back.
    /// </summary>
    private static readonly (int Index, int R, int G, int B)[] VPalette =
    [
        (0, 0, 0, 0),        // black
        (4, 168, 14, 14),     // red
        (5, 60, 20, 220),     // blue-ish (dark blue)
        (6, 0, 70, 200),      // blue
        (11, 60, 255, 255),   // cyan-ish
        (13, 20, 20, 220),    // blue dark
        (21, 0, 0, 0),        // black gloss
        (27, 255, 255, 255),  // white
        (34, 80, 80, 80),     // graphite
        (35, 90, 90, 90),     // gray
        (37, 40, 40, 40),     // dark gray
        (38, 110, 110, 110),  // gray light
        (42, 110, 110, 110),  // gray
        (49, 255, 0, 0),      // red bright
        (50, 255, 0, 0),      // red
        (51, 102, 0, 102),    // purple-ish
        (53, 255, 0, 175),    // pink
        (54, 255, 0, 175),    // pink
        (55, 255, 0, 0),      // red
        (62, 255, 140, 0),    // orange
        (64, 255, 255, 0),    // yellow
        (65, 255, 255, 0),    // yellow
        (70, 255, 140, 0),    // orange
        (72, 0, 0, 0),        // black
        (74, 155, 155, 155),  // silver
        (87, 112, 112, 112),  // silver dark
        (89, 112, 112, 112),  // silver
        (92, 255, 255, 255),  // white
        (107, 28, 28, 28),    // black
        (111, 240, 240, 240), // pearl white
        (112, 240, 240, 240), // pearl white
        (135, 168, 14, 14),   // red
        (141, 227, 6, 6),     // red bright
    ];

    /// <summary>Parses the SA carcols.dat: the col table and the car section.</summary>
    public static SaCarColours? Find(string carcolsPath, string vehicleName, Report report)
    {
        if (!File.Exists(carcolsPath))
        {
            report.Warn("VF-COL-301", $"carcols.dat not found at '{carcolsPath}'; paint defaults stay the template's.", carcolsPath);
            return null;
        }

        var lines = File.ReadAllLines(carcolsPath);
        var colours = new List<(int R, int G, int B)>();
        var pairs = new List<(int Primary, int Secondary)>();
        var section = string.Empty;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.Equals("col", StringComparison.OrdinalIgnoreCase))
            {
                section = "col";
                continue;
            }

            if (line.Equals("car", StringComparison.OrdinalIgnoreCase))
            {
                section = "car";
                continue;
            }

            if (section == "col")
            {
                var parts = line.Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length >= 3
                    && TryParseLeading(parts[0], out var r)
                    && TryParseLeading(parts[1], out var g)
                    && TryParseLeading(parts[2], out var b))
                {
                    colours.Add((r, g, b));
                }
            }
            else if (section == "car" && line.StartsWith(vehicleName + ",", StringComparison.OrdinalIgnoreCase))
            {
                // "banshee, 12,12, 13,13, ..." — pairs of colour indices.
                var indices = line.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Skip(1)
                    .Select(s => int.TryParse(s, out var v) ? v : -1)
                    .Where(v => v >= 0)
                    .ToList();
                for (var i = 0; i + 1 < indices.Count; i += 2)
                {
                    pairs.Add((indices[i], indices[i + 1]));
                }
            }
        }

        if (pairs.Count == 0)
        {
            report.Info("VF-COL-302", $"No carcols entry for '{vehicleName}'; paint defaults stay the template's.");
            return null;
        }

        // Map the SA pair list to V indices; keep every pair that matches.
        var vPairs = new List<(int Primary, int Secondary)>();
        foreach (var (saPrimary, saSecondary) in pairs)
        {
            var vPrimary = MapToV(colours, saPrimary);
            var vSecondary = MapToV(colours, saSecondary);
            if (vPrimary is { } p && vSecondary is { } s)
            {
                vPairs.Add((p, s));
            }
        }

        report.Info("VF-COL-303",
            $"Parsed {pairs.Count} SA colour pair(s) for '{vehicleName}'; {vPairs.Count} mapped to V palette indices.");
        return vPairs.Count == 0 ? null : new SaCarColours(vehicleName, vPairs);
    }

    /// <summary>carcols.dat entries carry trailing comments ("245,245,245\t\t# 1 white"): parse the leading integer only.</summary>
    private static bool TryParseLeading(string text, out int value)
    {
        value = 0;
        var end = 0;
        while (end < text.Length && char.IsDigit(text[end]))
        {
            end++;
        }

        return end > 0 && int.TryParse(text[..end], out value);
    }

    /// <summary>SA table index → closest authored V palette entry (null when too far).</summary>
    public static int? MapToV(IReadOnlyList<(int R, int G, int B)> saColours, int saIndex)
    {
        if (saIndex < 0 || saIndex >= saColours.Count)
        {
            return null;
        }

        var (r, g, b) = saColours[saIndex];
        int? best = null;
        var bestDistance = int.MaxValue;
        foreach (var (index, vr, vg, vb) in VPalette)
        {
            var distance = (r - vr) * (r - vr) + (g - vg) * (g - vg) + (b - vb) * (b - vb);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = index;
            }
        }

        // Conservative: only accept a close match (below ~3600 RGB distance² ≈
        // per-channel under ~34: visibly the same colour).
        return bestDistance < 3600 ? best : null;
    }
}
