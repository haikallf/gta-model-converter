using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Packaging;

/// <summary>
/// Model/pack name rules for GTA V add-on vehicles: validated before anything
/// is written (milestone task 1). Rules (03-format-reference, game-tested):
/// - length 1..20 (engine model-name limit; pack names share it),
/// - letters, digits and underscore only, starting with a letter
///   (spawn-by-name and the loader's path handling expect plain names),
/// - uniqueness against a caller-supplied set (installed packs + stock names),
/// - hash-collision check against the same set (Jenkins one-at-a-time, the
///   hash the game keys its model dictionaries on).
/// </summary>
public static class ModelNameRules
{
    public const int MaxLength = 20;

    /// <summary>Reserved names that must never be used (loader-internal).</summary>
    public static readonly IReadOnlySet<string> ReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "dlcpacks", "patchday", "mpgraphics", "x64", "common", "levels", "mods",
    };

    /// <summary>Computes the GTA Jenkins one-at-a-time hash (lowercase input).</summary>
    public static uint JenkinsHash(string name)
    {
        var s = name.ToLowerInvariant();
        uint hash = 0;
        foreach (var c in s)
        {
            hash += c;
            hash += (hash << 10);
            hash ^= (hash >> 6);
        }

        hash += (hash << 3);
        hash ^= (hash >> 11);
        hash += (hash << 15);
        return hash;
    }

    /// <summary>
    /// Validates a model/pack name. Returns the list of problems; empty = valid.
    /// <paramref name="existing"/> carries names already in use (installed packs,
    /// stock vehicles) for uniqueness and hash-collision checks.
    /// </summary>
    public static List<string> Validate(string name, IEnumerable<string>? existing = null)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(name))
        {
            problems.Add("The name is empty.");
            return problems;
        }

        if (name.Length > MaxLength)
        {
            problems.Add($"The name is {name.Length} characters; the limit is {MaxLength}.");
        }

        if (!char.IsAsciiLetter(name[0]))
        {
            problems.Add("The name must start with a letter.");
        }

        foreach (var c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
            {
                problems.Add($"The character '{c}' is not allowed (letters, digits and underscore only).");
                break;
            }
        }

        if (ReservedNames.Contains(name))
        {
            problems.Add($"'{name}' is a reserved name.");
        }

        var taken = existing?.ToList() ?? new List<string>();
        if (taken.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            problems.Add($"'{name}' is already in use (pack or vehicle).");
        }

        var hash = JenkinsHash(name);
        foreach (var other in taken)
        {
            if (!string.Equals(other, name, StringComparison.OrdinalIgnoreCase) && JenkinsHash(other) == hash)
            {
                problems.Add($"'{name}' hash-collides with '{other}' (Jenkins 0x{hash:X8}); pick another name.");
            }
        }

        return problems;
    }

    /// <summary>Validates and reports; every problem becomes a report error (VF-NAM-301).</summary>
    public static bool ValidateAndReport(string name, Report report, IEnumerable<string>? existing = null)
    {
        var problems = Validate(name, existing);
        foreach (var problem in problems)
        {
            report.Error("VF-NAM-301", $"Model name '{name}': {problem}");
        }

        return problems.Count == 0;
    }
}
