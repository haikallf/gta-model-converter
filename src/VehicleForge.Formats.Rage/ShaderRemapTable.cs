#if RAGE_SUPPORT && RAGE_GEN9
using System.Xml;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// The Legacy → Enhanced shader mapping, read from CodeWalker's
/// ShadersGen9Conversion.xml (the authoritative remap table). The app keeps its
/// own overrides in data\mappings\shaders-legacy-to-enhanced.json for shaders
/// that CodeWalker does not map.
/// </summary>
public sealed class ShaderRemapTable
{
    private readonly Dictionary<string, string> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);

    private ShaderRemapTable()
    {
    }

    /// <summary>Loads the mapping table from the XML next to CodeWalker.Core.dll.</summary>
    public static ShaderRemapTable Load(Report report)
    {
        var table = new ShaderRemapTable();
        var path = FindXml();
        if (path is null)
        {
            report.Warn("VF-SHD-100",
                "ShadersGen9Conversion.xml was not found next to CodeWalker.Core.dll; " +
                "shader remap checking is limited.");
            return table;
        }

        try
        {
            var doc = new XmlDocument();
            doc.Load(path);
            var items = doc.DocumentElement?.ChildNodes;
            if (items is null)
            {
                return table;
            }

            foreach (XmlNode node in items)
            {
                var name = node.SelectSingleNode("Name")?.InnerText;
                var file = node.SelectSingleNode("FileName")?.InnerText;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                table._byName[name] = file ?? name;
            }

            report.Info("VF-SHD-101", $"Loaded {table._byName.Count} shader mappings from CodeWalker's conversion table.", path);
        }
        catch (Exception ex)
        {
            report.Warn("VF-SHD-102", $"Could not read '{path}': {ex.Message}", path);
        }

        return table;
    }

    private static string? FindXml()
    {
        var candidates = new List<string>();
        var appDir = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(appDir))
        {
            candidates.Add(Path.Combine(appDir, "ShadersGen9Conversion.xml"));
        }

        var location = CodeWalkerRuntime.Location;
        if (location is not null)
        {
            var dir = Path.GetDirectoryName(location);
            if (dir is not null)
            {
                candidates.Add(Path.Combine(dir, "ShadersGen9Conversion.xml"));
            }
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>True when the shader has an Enhanced mapping.</summary>
    public bool HasMapping(string shaderName) => _byName.ContainsKey(shaderName);

    /// <summary>The Enhanced shader file for a Legacy shader, when known.</summary>
    public string? MapTo(string shaderName) => _byName.GetValueOrDefault(shaderName);

    /// <summary>Shaders of the source vehicle that have no Enhanced mapping.</summary>
    public IReadOnlyList<string> FindUnmapped(IEnumerable<string> shaderNames)
    {
        var result = new List<string>();
        foreach (var name in shaderNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!HasMapping(name) && !_missing.Contains(name))
            {
                _missing.Add(name);
                result.Add(name);
            }
        }

        return result;
    }

    /// <summary>All mapped shader names (for diagnostics and golden tests).</summary>
    public IReadOnlyCollection<string> MappedShaders => _byName.Keys;
}
#else
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>Stub used when the build has no Gen9-capable CodeWalker reference.</summary>
public sealed class ShaderRemapTable
{
    public static ShaderRemapTable Load(Report report) => new();

    public bool HasMapping(string shaderName) => false;

    public string? MapTo(string shaderName) => null;

    public IReadOnlyList<string> FindUnmapped(IEnumerable<string> shaderNames) => [];

    public IReadOnlyCollection<string> MappedShaders => [];
}
#endif
