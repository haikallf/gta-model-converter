#if RAGE_SUPPORT
using CodeWalker.Utils;
using CodeWalker.GameFiles;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using IrTexture = VehicleForge.Core.Ir.Texture;
using IrTextureFormat = VehicleForge.Core.Ir.TextureFormat;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Reads a GTA V Legacy .ytd texture dictionary into IR textures (decoded to
/// RGBA8 for the preview) and keeps the original compressed block data so the
/// writer can pass it through losslessly.
/// </summary>
public sealed class YtdReader
{
    /// <summary>Legacy YTD resource version (verified: 13 legacy, 5 enhanced).</summary>
    public const int LegacyVersion = 13;

    public List<IrTexture> Read(string path, Report report)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(report);

        CodeWalkerRuntime.EnsureLoaded(report);

        var fileBytes = File.ReadAllBytes(path);
        var (entry, data, version) = ResourceFile.ReadVersioned(fileBytes, LegacyVersion);

        // Enhanced YTDs (version 5) are read with the Gen9 reader enabled.
        var isEnhanced = version == EnhancedConverter.EnhancedYtdVersion;
        var previousGen9 = YftReader.ReadGen9Flag();
        if (isEnhanced)
        {
            YftReader.SetGen9Flag(true);
        }

        var ytd = new YtdFile();
        try
        {
            ytd.Load(data, entry);
        }
        finally
        {
            YftReader.SetGen9Flag(previousGen9);
        }

        if (ytd.TextureDict is null)
        {
            report.Error("VF-YTD-100", $"'{path}' is not a texture dictionary resource.", path);
            throw new InvalidDataException($"'{path}' is not a YTD texture dictionary.");
        }

        LastDictionary = ytd.TextureDict;
        LastVersion = version ?? entry.Version;
        LastIsEnhanced = isEnhanced;

        var textures = new List<IrTexture>();
        var items = ytd.TextureDict.Textures?.data_items ?? [];
        foreach (var tex in items)
        {
            if (tex is null)
            {
                continue;
            }

            textures.Add(ReadTexture(tex, path, report));
        }

        report.Info("VF-YTD-110", $"Read {textures.Count} textures from '{Path.GetFileName(path)}'.", path);
        return textures;
    }

    /// <summary>Parsed dictionary from the last Read (internal: pass-through payload).</summary>
    internal TextureDictionary LastDictionary { get; private set; } = new();

    /// <summary>Resource version of the last Read (13 legacy, 5 enhanced).</summary>
    public int LastVersion { get; private set; }

    /// <summary>True when the last Read file was in the Enhanced (Gen9) format.</summary>
    public bool LastIsEnhanced { get; private set; }

    /// <summary>Reads and also stashes the parsed dictionary on the vehicle for pass-through.</summary>
    public void ReadInto(Vehicle vehicle, string path, Report report)
    {
        var textures = Read(path, report);
        foreach (var texture in textures)
        {
            vehicle.AddTexture(texture);
        }

        // The writer consumes this behind the Rage wrapper boundary.
        vehicle.Extras["rage.textures.raw"] = new RageOpaqueDictionary(LastDictionary);
    }

    /// <summary>Hides the CodeWalker dictionary type from wrapper callers.</summary>
    public sealed class RageOpaqueDictionary
    {
        internal object Dictionary { get; }

        internal RageOpaqueDictionary(object dictionary) => Dictionary = dictionary;
    }

    private static IrTexture ReadTexture(CodeWalker.GameFiles.Texture tex, string path, Report report)
    {
        // DDSIO.GetPixels decodes any supported format (BC1-7, uncompressed) to
        // BGRA rows; the IR wants RGBA8.
        byte[] bgra;
        try
        {
            bgra = DDSIO.GetPixels(tex, 0);
        }
        catch (Exception ex)
        {
            report.Warn("VF-YTD-300", $"Could not decode texture '{tex.Name}' ({tex.Format}): {ex.Message}", path);
            bgra = new byte[tex.Width * tex.Height * 4];
        }

        var rgba = new byte[bgra.Length];
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            rgba[i] = bgra[i + 2];
            rgba[i + 1] = bgra[i + 1];
            rgba[i + 2] = bgra[i];
            rgba[i + 3] = bgra[i + 3];
        }

        return new IrTexture
        {
            Name = tex.Name,
            Width = tex.Width,
            Height = tex.Height,
            Format = IrTextureFormat.Rgba8,
            Pixels = rgba,
            Source = new SourceInfo(path, tex.Name),
        };
    }

    /// <summary>Reads the raw texture data (compressed blocks) for lossless pass-through.</summary>
    public List<RageTextureData> ReadRaw(string path, Report report)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(report);

        CodeWalkerRuntime.EnsureLoaded(report);

        var fileBytes = File.ReadAllBytes(path);
        var (entry, data) = ResourceFile.Read(fileBytes, LegacyVersion);

        var ytd = new YtdFile();
        ytd.Load(data, entry);

        var result = new List<RageTextureData>();
        var items = ytd.TextureDict?.Textures?.data_items ?? [];
        foreach (var tex in items)
        {
            if (tex is null)
            {
                continue;
            }

            result.Add(new RageTextureData(
                tex.Name, tex.Width, tex.Height, tex.Stride, tex.Levels,
                MapFormat(tex.Format), tex.Data?.FullData ?? []));
        }

        return result;
    }

    private static IrTextureFormat MapFormat(CodeWalker.GameFiles.TextureFormat format) => format switch
    {
        CodeWalker.GameFiles.TextureFormat.D3DFMT_DXT1 => IrTextureFormat.Bc1,
        CodeWalker.GameFiles.TextureFormat.D3DFMT_DXT3 => IrTextureFormat.Bc2,
        CodeWalker.GameFiles.TextureFormat.D3DFMT_DXT5 => IrTextureFormat.Bc3,
        _ => IrTextureFormat.Rgba8,
    };
}

/// <summary>Raw texture payload for lossless same-format pass-through.</summary>
public sealed record RageTextureData(
    string Name,
    int Width,
    int Height,
    int Stride,
    int Levels,
    IrTextureFormat Format,
    byte[] FullData);
#else
using VehicleForge.Core.Reporting;
using IrTexture = VehicleForge.Core.Ir.Texture;

namespace VehicleForge.Formats.Rage;

/// <summary>Stub used when the build has no local CodeWalker reference.</summary>
public sealed class YtdReader
{
    public List<IrTexture> Read(string path, Report report)
    {
        report.Error("VF-RAGE-210", "This build has no CodeWalker reference (.ytd reading is unavailable).", path);
        throw new NotSupportedException(
            "YTD reading requires the local CodeWalker.Core reference, which is not part of this build.");
    }

    public List<RageTextureData> ReadRaw(string path, Report report) => [];
}

public sealed record RageTextureData(
    string Name,
    int Width,
    int Height,
    int Stride,
    int Levels,
    IrTextureFormat Format,
    byte[] FullData);
#endif
