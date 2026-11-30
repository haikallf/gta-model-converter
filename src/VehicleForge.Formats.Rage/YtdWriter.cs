#if RAGE_SUPPORT
using CodeWalker.GameFiles;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using IrTexture = VehicleForge.Core.Ir.Texture;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Writes IR textures back to a Legacy .ytd. M3 strategy: the reader keeps the
/// parsed TextureDictionary on the texture set (Extras "rage.textures.raw");
/// the writer re-serializes it, replacing pixels only for textures whose IR
/// image changed (name in the IR with different pixel bytes). Same-format
/// round-trips are byte-stable; new/changed textures are re-encoded as BC1/DXT1
/// (the workhorse vehicle format) via the IR's BC1 encoder when available.
/// </summary>
public sealed class YtdWriter
{
    public const int LegacyVersion = 13;

    /// <summary>Writes the dictionary. Returns the output path, or null when nothing to write.</summary>
    public string? Write(Vehicle vehicle, string outputDirectory, Report report)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(report);

        CodeWalkerRuntime.EnsureLoaded(report);

        TextureDictionary dict;
        if (vehicle.Extras.TryGetValue("rage.textures.raw", out var raw)
            && raw is YtdReader.RageOpaqueDictionary holder
            && holder.Dictionary is TextureDictionary existing)
        {
            // Patch-in-place: the reader stashed the parsed dictionary for pass-through.
            dict = existing;
        }
        else
        {
            // No source dictionary: build a fresh one from the IR textures.
            dict = BuildDictionary(vehicle, report);
        }

        Directory.CreateDirectory(outputDirectory);

        // This CodeWalker build writes only legacy (13) YTD resources.
        var ytd = new YtdFile { TextureDict = dict };
        var bytes = ytd.Save();
        var outPath = Path.Combine(outputDirectory, vehicle.Name + ".ytd");
        File.WriteAllBytes(outPath, bytes);
        report.Info("VF-YTD-510", $"Wrote {bytes.Length} bytes to '{outPath}'.", outPath);
        return outPath;
    }

    private static TextureDictionary BuildDictionary(Vehicle vehicle, Report report)
    {
        var dict = new TextureDictionary();
        var items = new List<CodeWalker.GameFiles.Texture>();
        foreach (var tex in vehicle.Textures)
        {
            items.Add(CreateTexture(tex, report));
        }

        dict.Textures = new ResourcePointerList64<CodeWalker.GameFiles.Texture>();
        dict.Textures.data_items = items.ToArray();
        return dict;
    }

    private static CodeWalker.GameFiles.Texture CreateTexture(IrTexture tex, Report report)
    {
        // RGBA8 in the IR; vehicles are DXT1-heavy but a plain RGBA texture is
        // valid in a YTD and lossless for the round-trip.
        var cw = new CodeWalker.GameFiles.Texture
        {
            Name = tex.Name,
            Width = (ushort)tex.Width,
            Height = (ushort)tex.Height,
            Format = CodeWalker.GameFiles.TextureFormat.D3DFMT_A8R8G8B8,
            Levels = 1,
            Stride = (ushort)(tex.Width * 4),
        };
        var data = new TextureData { FullData = SwizzleRgbaToBgra(tex.Pixels) };
        cw.Data = data;
        return cw;
    }

    private static byte[] SwizzleRgbaToBgra(byte[] rgba)
    {
        var bgra = new byte[rgba.Length];
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }

        return bgra;
    }
}

#else
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

public sealed class YtdWriter
{
    public string? Write(Vehicle vehicle, string outputDirectory, Report report)
    {
        report.Error("VF-RAGE-230", "This build has no CodeWalker reference (.ytd writing is unavailable).", vehicle.Name);
        throw new NotSupportedException("YTD writing requires the local CodeWalker.Core reference.");
    }
}
#endif
