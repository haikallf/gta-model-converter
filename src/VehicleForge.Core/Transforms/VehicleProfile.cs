using System.Text.Json;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>A vehicle profile (task 1): required/optional bones and default offsets.</summary>
public sealed record VehicleProfile
{
    public required string Name { get; init; }

    public string Kind { get; init; } = "car";

    /// <summary>"left" or "right" — which side the driver sits on (V dside/pside naming).</summary>
    public string DriverSide { get; init; } = "left";

    public Dictionary<string, string> Wheels { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> RequiredBones { get; init; } = [];

    public List<string> OptionalBones { get; init; } = [];

    public Dictionary<string, float> Defaults { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public float WheelRadius => Defaults.GetValueOrDefault("wheelRadius", 0.35f);

    /// <summary>Loads a profile by name from data\mappings\profiles\&lt;name&gt;.json (or the default 4-door).</summary>
    public static VehicleProfile Load(string? name, Reporting.Report report)
    {
        var dir = ResolveDataDir("profiles");
        name = string.IsNullOrWhiteSpace(name) ? "car-4door" : name;
        var path = Path.Combine(dir, name + ".json");
        if (!File.Exists(path))
        {
            report.Warn("VF-PRF-300", $"Profile '{name}' not found at '{path}'; falling back to car-4door.");
            path = Path.Combine(dir, "car-4door.json");
            if (!File.Exists(path))
            {
                return FallbackProfile(name);
            }
        }

        var profile = JsonSerializer.Deserialize<VehicleProfile>(File.ReadAllText(path), JsonOptions);
        if (profile is null)
        {
            report.Error("VF-PRF-100", $"Profile '{path}' could not be parsed.");
            return FallbackProfile(name);
        }

        report.Info("VF-PRF-310", $"Loaded profile '{profile.Name}' (kind {profile.Kind}, {profile.RequiredBones.Count} required bones).");
        return profile;
    }

    private static VehicleProfile FallbackProfile(string name) => new()
    {
        Name = name,
        RequiredBones = ["chassis", "wheel_lf", "wheel_rf", "wheel_lr", "wheel_rr"],
    };

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    internal static string ResolveDataDir(string sub)
    {
        // Three lookup locations: output layout (data copied next to the exe),
        // the current directory, and any parent of it (repo root when run from
        // a bin folder or a test host).
        var roots = new List<string> { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
        for (var dir = Directory.GetCurrentDirectory(); dir is not null; dir = Directory.GetParent(dir)?.FullName)
        {
            roots.Add(dir);
        }

        foreach (var root in roots)
        {
            var dir = Path.Combine(root, "data", "mappings", sub);
            if (Directory.Exists(dir))
            {
                return dir;
            }
        }

        return Path.Combine(Directory.GetCurrentDirectory(), "data", "mappings", sub);
    }
}

/// <summary>
/// Per-model overrides: extra frame-name → tag/bone entries layered over the built-in
/// and data-driven maps (documented schema, task 14).
/// </summary>
public sealed record FrameOverrides
{
    public Dictionary<string, FrameOverrideEntry> Frames { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public static FrameOverrides? Load(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        return JsonSerializer.Deserialize<FrameOverrides>(File.ReadAllText(path), VehicleProfile.JsonOptions);
    }
}

public sealed record FrameOverrideEntry
{
    public string? Tag { get; init; }

    public string? Bone { get; init; }

    public string? SplitByX { get; init; }
}
