#if RAGE_SUPPORT && RAGE_GEN9
using CodeWalker.GameFiles;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Post-fixes Gen9 conversions for CBuffer params that have no Legacy source.
///
/// CodeWalker's converter maps a Legacy param to its Gen9 name via the XML's "old"
/// attribute. Params with an empty "old" (Gen9-only, e.g. "diffusecolor2") get zeroed
/// by CodeWalker's write. The game's own converter fills them with defaults; a zeroed
/// alpha makes the taillight lens invisible (game-tested, 08 §26).
/// </summary>
public static class Gen9ParamDefaults
{
    /// <summary>
    /// Gen9-only CBuffer params (empty "old" in ShadersGen9Conversion.xml) and the
    /// default the stock Enhanced files carry. Keys: shader name → param name → value.
    /// </summary>
    private static readonly Dictionary<string, Dictionary<string, SharpDX.Vector4>> Defaults =
        new(StringComparer.OrdinalIgnoreCase)
    {
        ["vehicle_lightsemissive"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["diffusecolor2"] = new(1, 1, 1, 1),
        },
        ["vehicle_vehglass"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["diffusecolor2"] = new(1, 1, 1, 1),
        },
        ["vehicle_vehglass_inner"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["diffusecolor2"] = new(1, 1, 1, 1),
        },
        ["vehicle_paint1"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["diffusecolor2"] = new(1, 1, 1, 1),
        },
    };

    /// <summary>
    /// Applies the defaults to every shader of the fragment that has a zeroed
    /// Gen9-only param. Returns the number of patched values.
    /// </summary>
    public static int Apply(FragType fragment, Report report)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        ArgumentNullException.ThrowIfNull(report);

        var patched = 0;
        var shaders = fragment.Drawable?.ShaderGroup?.Shaders?.data_items;
        if (shaders is null)
        {
            return 0;
        }

        foreach (var shader in shaders)
        {
            if (shader is null || !YftReader.ResolveShaderName(shader.Name).Contains("vehicle_", StringComparison.Ordinal))
            {
                continue;
            }

            var shaderName = YftReader.ResolveShaderName(shader.Name);
            if (!Defaults.TryGetValue(shaderName, out var shaderDefaults))
            {
                continue;
            }

            var hashes = shader.ParametersList?.Hashes;
            var parameters = shader.ParametersList?.Parameters;
            if (hashes is null || parameters is null)
            {
                continue;
            }

            for (var i = 0; i < parameters.Length && i < hashes.Length; i++)
            {
                var hashName = MetaNames.TryGetString((uint)hashes[i], out var s) && !string.IsNullOrEmpty(s)
                    ? s
                    : null;
                if (hashName is null || !shaderDefaults.TryGetValue(hashName, out var value))
                {
                    continue;
                }

                if (parameters[i].Data is SharpDX.Vector4 v && v.X == 0 && v.Y == 0 && v.Z == 0 && v.W == 0)
                {
                    parameters[i].Data = value;
                    patched++;
                    report.Info("VF-ENH-310",
                        $"Shader '{shaderName}': filled Gen9-only param '{hashName}' with the stock default " +
                        $"({value.X},{value.Y},{value.Z},{value.W}); CodeWalker's converter zeroed it.",
                        shaderName);
                }
            }
        }

        return patched;
    }
}
#else
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

public static class Gen9ParamDefaults
{
    public static int Apply(object fragment, Report report) => 0;
}
#endif
