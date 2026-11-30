#if RAGE_SUPPORT
using CodeWalker.GameFiles;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Loads loose .yft/.ytd resource files, both flavours found on disk:
/// RSC7-headered compressed (OpenIV-style export) and the headerless
/// decompressed bytes CodeWalker's ExtractFile produces (M0 spikes).
/// </summary>
internal static class ResourceFile
{
    /// <summary>Reads a resource file and returns the loaded entry + decompressed data.</summary>
    public static (RpfResourceFileEntry Entry, byte[] Data) Read(byte[] fileBytes, int legacyVersion)
    {
        if (fileBytes.Length >= 16 && fileBytes.AsSpan(0, 4).SequenceEqual("RSC7"u8))
        {
            // Compressed OpenIV-style resource: strip the header, decompress the rest.
            var entry = new RpfResourceFileEntry
            {
                SystemFlags = BitConverter.ToUInt32(fileBytes, 8),
                GraphicsFlags = BitConverter.ToUInt32(fileBytes, 12),
            };
            var body = new byte[fileBytes.Length - 16];
            Buffer.BlockCopy(fileBytes, 16, body, 0, body.Length);
            var data = ResourceBuilder.Decompress(body) ?? body;
            return (entry, data);
        }

        // Headerless decompressed resource data (CodeWalker ExtractFile output).
        // Build page flags from the size. The version is split across both flag
        // values (sv << 28 in SystemFlags, gv << 28 in GraphicsFlags), so each
        // side needs its own nibble or Version() derives garbage (e.g. 2 instead
        // of 162) and Gen9-aware loads misparse the resource.
        var sysVersion = (uint)(legacyVersion >> 4); // high nibble (10 for 162)
        var gfxVersion = (uint)(legacyVersion & 0xF); // low nibble (2 for 162)
        var legacy = new RpfResourceFileEntry
        {
            SystemFlags = RpfResourceFileEntry.GetFlagsFromSize(fileBytes.Length, sysVersion),
            GraphicsFlags = RpfResourceFileEntry.GetFlagsFromSize(0, gfxVersion),
        };
        return (legacy, fileBytes);
    }

    /// <summary>
    /// Reads a resource file and reports the resource version, so the caller can
    /// decide whether it is Legacy or Enhanced (versions: yft 162/171, ytd 13/5).
    /// </summary>
    public static (RpfResourceFileEntry Entry, byte[] Data, int? Version) ReadVersioned(
        byte[] fileBytes, int legacyVersion)
    {
        var (entry, data) = Read(fileBytes, legacyVersion);
        int? version = null;

        if (fileBytes.Length >= 8 && fileBytes.AsSpan(0, 4).SequenceEqual("RSC7"u8))
        {
            version = BitConverter.ToInt32(fileBytes, 4);
        }
        else
        {
            // The headerless flavour carries no version; the caller knows which
            // format it asked for.
            version = legacyVersion;
        }

        return (entry, data, version);
    }
}
#else
namespace VehicleForge.Formats.Rage;

internal static class ResourceFile
{
}
#endif
