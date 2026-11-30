#if RAGE_SUPPORT && RAGE_GEN9
using System.Reflection;
using CodeWalker.Core.Utils;
using CodeWalker.GameFiles;
using VehicleForge.Core;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Legacy → Enhanced conversion, wrapped around CodeWalker's Gen9Converter
/// (milestone task 2). The wrapper owns the details so the rest of the app
/// never sees CodeWalker types:
///  - input/output are compressed RSC7 resource files (what the converter needs);
///  - the converter's global state (RpfManager.IsGen9) is set and restored, and
///    all calls are serialized because it is process-wide state;
///  - the converter's log lines become report entries.
/// </summary>
public static class EnhancedConverter
{
    private static readonly object Gate = new();

    /// <summary>Enhanced resource versions (verified M0/M4).</summary>
    public const int EnhancedYftVersion = 171;

    public const int EnhancedYtdVersion = 5;

    /// <summary>True when the loaded CodeWalker build can convert to Enhanced.</summary>
    public static bool IsAvailable => CodeWalkerRuntime.IsGen9Available;

    /// <summary>Converts a Legacy resource file to its Enhanced equivalent.</summary>
    /// <param name="resourceBytes">Compressed RSC7 resource bytes (yft/ytd).</param>
    /// <param name="extension">".yft" or ".ytd" (also ydr/ydd/ypt).</param>
    /// <param name="log">Receives the converter's log lines.</param>
    /// <returns>The converted bytes, or null when the converter refused.</returns>
    public static byte[]? TryConvert(byte[] resourceBytes, string extension, Action<string>? log = null)
    {
        lock (Gate)
        {
            CodeWalkerRuntime.EnsureGen9Loaded();

            // The converter sets the global flag itself, but it is restored from
            // the previous value afterwards; do it explicitly so a failure cannot
            // leave the process in Enhanced mode.
            var previous = RpfManager.IsGen9;
            RpfManager.IsGen9 = true;
            try
            {
                var lines = new List<string>();
                var converted = Gen9Converter.TryConvert(
                    resourceBytes,
                    extension,
                    str => lines.Add(str),
                    extension,
                    false,
                    out var ok);

                if (log is not null)
                {
                    foreach (var line in lines)
                    {
                        log(line);
                    }
                }

                return ok ? converted : null;
            }
            finally
            {
                RpfManager.IsGen9 = previous;
            }
        }
    }

    /// <summary>
    /// Converts a loose file in either flavour (RSC7-compressed or the headerless
    /// decompressed bytes CodeWalker's ExtractFile produces) to Enhanced.
    /// </summary>
    /// <remarks>
    /// Both paths go through CodeWalker's Gen9Converter, because only it performs the
    /// full Gen9 parameter remap (CBuffer reorder/insert per ShadersGen9Conversion.xml).
    /// Re-serialising a parsed fragment with IsGen9=true alone loses the lens/emissive
    /// colour slots (game-tested: the taillight lens rendered invisible).
    /// Headerless input: recompress and re-add the RSC7 header first — the same steps
    /// Gen9Converter itself uses when converting inside an RPF.
    /// </remarks>
    public static byte[]? ConvertFile(string path, string extension, Action<string>? log = null)
    {
        var bytes = File.ReadAllBytes(path);

        var hasRsc7 = bytes.Length >= 16 && bytes.AsSpan(0, 4).SequenceEqual("RSC7"u8);
        byte[] input;
        lock (Gate)
        {
            CodeWalkerRuntime.EnsureGen9Loaded();

            if (hasRsc7)
            {
                input = bytes;
            }
            else
            {
                // Headerless decompressed resource data: rebuild the compressed
                // resource file the converter expects (the page flags of a file that
                // was already a valid resource are recomputed by the load path below).
                var version = LegacyVersionFor(extension);
                var (entry, data) = ResourceFile.Read(bytes, version);
                input = ResourceBuilder.AddResourceHeader(entry, ResourceBuilder.Compress(data));
            }

            // Gen9Converter.TryConvert relies on the process-global Gen9 flag being
            // true during the load+save (the folder-based Convert() sets it itself;
            // the static entry point does not). Set and restore it under the lock.
            var previous = RpfManager.IsGen9;
            RpfManager.IsGen9 = true;
            byte[]? converted;
            try
            {
                var lines = new List<string>();
                converted = Gen9Converter.TryConvert(
                    input,
                    extension,
                    str => lines.Add(str),
                    Path.GetFileName(path),
                    false,
                    out var ok);

                if (log is not null)
                {
                    foreach (var line in lines)
                    {
                        log(line);
                    }
                }

                if (!ok)
                {
                    converted = null;
                }
                else
                {
                    // Post-fix: CodeWalker zeroes Gen9-only CBuffer params (no legacy
                    // source), which the game's own converter fills with defaults
                    // (e.g. diffusecolor2 - a zeroed alpha makes glass invisible).
                    converted = ApplyParamDefaults(converted!, extension, report: null);
                }
            }
            finally
            {
                RpfManager.IsGen9 = previous;
            }

            return converted;
        }
    }

    /// <summary>Re-serialises the converted resource with the Gen9-only param defaults applied.</summary>
    private static byte[] ApplyParamDefaults(byte[] converted, string extension, Report? report)
    {
        if (report is null)
        {
            // The report is optional here; the caller logs the overall result.
            report = new Report();
        }

        return extension.ToLowerInvariant() switch
        {
            ".yft" => LoadAndSave(converted, (yft, r) =>
            {
                Gen9ParamDefaults.Apply(yft.Fragment!, r);
                return yft.Save();
            }, report),
            _ => converted,
        };
    }

    private static byte[] LoadAndSave(
        byte[] resourceBytes,
        Func<YftFile, Report, byte[]> mutate,
        Report report)
    {
        var yft = new YftFile();
        RpfFile.LoadResourceFile(yft, resourceBytes, EnhancedYftVersion);
        return mutate(yft, report);
    }

    private static int LegacyVersionFor(string extension) => extension.ToLowerInvariant() switch
    {
        ".ytd" => YtdReader.LegacyVersion,
        ".ydr" or ".ydd" => 165,
        ".ypt" => 68,
        _ => YftReader.LegacyVersion,
    };

    /// <summary>Reads the resource version from an RSC7-headered file.</summary>
    public static int? ReadVersion(byte[] resourceBytes) =>
        resourceBytes.Length >= 8 && resourceBytes.AsSpan(0, 4).SequenceEqual("RSC7"u8)
            ? BitConverter.ToInt32(resourceBytes, 4)
            : null;

    /// <summary>True when the file is already in the Enhanced format.</summary>
    public static bool IsEnhanced(byte[] resourceBytes) => ReadVersion(resourceBytes) switch
    {
        EnhancedYftVersion or EnhancedYtdVersion or 159 or 71 => true,
        _ => false,
    };

    /// <summary>True when the loaded build exposes the Gen9 converter (diagnostics).</summary>
    public static bool HasGen9Converter =>
        typeof(Gen9Converter).GetMethod("TryConvert", BindingFlags.Public | BindingFlags.Static) is not null;
}
#else
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>Stub used when the build has no local CodeWalker reference (or no Gen9 support).</summary>
public static class EnhancedConverter
{
    public const int EnhancedYftVersion = 171;

    public const int EnhancedYtdVersion = 5;

    public static bool IsAvailable => false;

    public static byte[]? TryConvert(byte[] resourceBytes, string extension, Action<string>? log = null) => null;

    public static byte[]? ConvertFile(string path, string extension, Action<string>? log = null) => null;

    public static int? ReadVersion(byte[] resourceBytes) => null;

    public static bool IsEnhanced(byte[] resourceBytes) => false;

    public static bool HasGen9Converter => false;
}
#endif
