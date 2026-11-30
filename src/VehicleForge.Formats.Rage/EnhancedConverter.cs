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
    /// Two paths, because the converter needs different inputs:
    ///  - RSC7-compressed input: CodeWalker's Gen9Converter handles it directly
    ///    (it parses the resource, flips the Gen9 flag and re-serialises).
    ///  - headerless decompressed input (what the M0 spike files are): the
    ///    converter cannot read it, so the resource is parsed with the Legacy
    ///    reader and re-serialised through YftFile.Save()/YtdFile.Save() with
    ///    RpfManager.IsGen9 = true — the same path CodeWalker uses inside an RPF.
    /// </remarks>
    public static byte[]? ConvertFile(string path, string extension, Action<string>? log = null)
    {
        var bytes = File.ReadAllBytes(path);

        if (bytes.Length >= 16 && bytes.AsSpan(0, 4).SequenceEqual("RSC7"u8))
        {
            return TryConvert(bytes, extension, log);
        }

        // Headerless decompressed resource data: parse it as Legacy, then
        // re-serialise in the Enhanced format.
        var version = LegacyVersionFor(extension);
        var (entry, data) = ResourceFile.Read(bytes, version);

        FragType fragment;
        TextureDictionary dictionary;
        var previous = RpfManager.IsGen9;
        RpfManager.IsGen9 = false; // the source is Legacy
        try
        {
            var isYtd = string.Equals(extension, ".ytd", StringComparison.OrdinalIgnoreCase);
            fragment = isYtd ? null! : LoadYft(data, entry);
            dictionary = isYtd ? LoadYtdDict(data, entry) : null!;
        }
        finally
        {
            RpfManager.IsGen9 = previous;
        }

        RpfManager.IsGen9 = true; // the output is Enhanced
        try
        {
            byte[] output = string.Equals(extension, ".ytd", StringComparison.OrdinalIgnoreCase)
                ? new YtdFile { TextureDict = dictionary }.Save()
                : string.Equals(extension, ".yft", StringComparison.OrdinalIgnoreCase)
                    ? new YftFile { Fragment = fragment }.Save()
                    : throw new NotSupportedException(
                        $"Conversion of '{extension}' files is not supported (only .yft and .ytd).");

            log?.Invoke($"{Path.GetFileName(path)} - converting... (re-serialised as Enhanced)");
            return output;
        }
        finally
        {
            RpfManager.IsGen9 = previous;
        }
    }

    private static FragType LoadYft(byte[] data, RpfResourceFileEntry entry)
    {
        var yft = new YftFile();
        yft.Load(data, entry);
        if (yft.Fragment is null)
        {
            throw new InvalidDataException("The file is not a YFT fragment resource.");
        }

        return yft.Fragment;
    }

    private static TextureDictionary LoadYtdDict(byte[] data, RpfResourceFileEntry entry)
    {
        var ytd = new YtdFile();
        ytd.Load(data, entry);
        return ytd.TextureDict ?? throw new InvalidDataException("The file is not a YTD texture dictionary.");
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
