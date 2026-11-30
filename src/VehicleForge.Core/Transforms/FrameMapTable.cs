using System.Text.Json;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// Frame-name classification table (task 2): SA frame name → IR semantic tag + V bone name.
/// Sources, in precedence order: per-model overrides &gt; data\mappings\frames-sa-to-v.json &gt; built-in FrameNameMap.
/// Unclassified frames fall to Misc with a warning.
/// </summary>
public sealed class FrameMapTable
{
    private readonly Dictionary<string, FrameMapping> _entries = new(StringComparer.OrdinalIgnoreCase);

    public sealed record FrameMapping(SemanticTag Tag, string? Bone, string? SplitByX);

    public static FrameMapTable Load(string? overridesPath, Report report)
    {
        var table = new FrameMapTable();

        // 1. Data-driven table.
        var dataPath = Path.Combine(VehicleProfile.ResolveDataDir(string.Empty), "frames-sa-to-v.json");
        if (File.Exists(dataPath))
        {
            table.LoadJson(dataPath, report);
            report.Info("VF-FRM-310", $"Frame map loaded from '{dataPath}' ({table._entries.Count} entries).");
        }
        else
        {
            report.Warn("VF-FRM-300", $"Frame map '{dataPath}' not found; only the built-in frame names are classified.");
        }

        // 2. Per-model overrides win.
        var overrides = FrameOverrides.Load(overridesPath);
        if (overrides is { Frames.Count: > 0 })
        {
            foreach (var (name, entry) in overrides.Frames)
            {
                var tag = Enum.TryParse<SemanticTag>(entry.Tag, true, out var parsed) ? parsed : SemanticTag.None;
                table._entries[name] = new FrameMapping(tag, entry.Bone, entry.SplitByX);
            }

            report.Info("VF-FRM-311", $"Frame overrides loaded from '{overridesPath}' ({overrides.Frames.Count} entries).");
        }

        return table;
    }

    private void LoadJson(string path, Report report)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var prop in doc.RootElement.GetProperty("frames").EnumerateObject())
            {
                var entry = prop.Value;
                var tag = Enum.TryParse<SemanticTag>(entry.GetProperty("tag").GetString(), true, out var parsed)
                    ? parsed
                    : SemanticTag.None;
                var bone = entry.TryGetProperty("bone", out var b) ? b.GetString() : null;
                var split = entry.TryGetProperty("splitByX", out var s) ? s.GetString() : null;
                _entries[prop.Name] = new FrameMapping(tag, bone, split);
            }
        }
        catch (Exception ex)
        {
            report.Error("VF-FRM-100", $"Frame map '{path}' failed to parse: {ex.Message}");
        }
    }

    public bool TryGetMapping(string frameName, out FrameMapping mapping)
    {
        mapping = default!;
        var name = frameName.Trim();
        if (_entries.TryGetValue(name, out var direct))
        {
            mapping = direct;
            return true;
        }

        // Damaged/low-detail variants classify through their base frame name.
        var baseName = Mapping.FrameNameMap.VariantBaseName(name);
        if (!ReferenceEquals(baseName, name) && _entries.TryGetValue(baseName, out var viaBase))
        {
            mapping = viaBase;
            return true;
        }

        return false;
    }
}
