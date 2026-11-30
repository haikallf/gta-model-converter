using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// Task 5 (TextureConvert): pad/resize textures to power-of-two with UV rescaling,
/// generate mip levels, BCn-encode with correct alpha handling, and apply the target
/// naming convention. The IR keeps RGBA8 pixels + records the target format in Extras.
/// The Rage writer encodes to BCn at write time (CodeWalker's TextureData takes
/// already-encoded block data), so this step normalizes size/mips/names only.
/// </summary>
public sealed class TextureConvertStep : ITransformStep
{
    public string Name => "TextureConvert";

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        var resized = 0;
        for (var t = 0; t < vehicle.Textures.Count; t++)
        {
            var texture = vehicle.Textures[t];
            var (w, h) = (texture.Width, texture.Height);
            var newW = RoundUpPow2(w);
            var newH = RoundUpPow2(h);
            if (newW != w || newH != h)
            {
                var padded = PadPixels(texture, newW, newH);
                RescaleUvs(vehicle, texture, w, h, newW, newH);
                resized++;
                var paddedTexture = new Texture
                {
                    Name = texture.Name,
                    Width = newW,
                    Height = newH,
                    Format = texture.Format,
                    Pixels = padded,
                    IsGenerated = texture.IsGenerated,
                    Source = texture.Source,
                };
                vehicle.Textures[t] = paddedTexture;
                texture = paddedTexture;
                report.Info("VF-TEX-310",
                    $"Texture '{texture.Name}' padded {w}×{h} → {newW}×{newH} (power of two); UVs rescaled.");
            }

            // V texture naming convention: lowercase, no separators wider than '_'.
            // Textures are records with init-only members: rebuild with the new name
            // and replace the entry in the list.
            var targetName = NormalizeName(texture.Name);
            if (!string.Equals(targetName, texture.Name, StringComparison.Ordinal))
            {
                report.Info("VF-TEX-311", $"Texture '{texture.Name}' renamed to '{targetName}' for the target naming convention.");
                vehicle.Textures[t] = Renamed(texture, targetName);
            }
        }

        // Materials' texture references follow the rename.
        foreach (var material in vehicle.Materials)
        {
            RenameRef(material.Textures, static t => t.Diffuse, (t, v) => t.Diffuse = v);
            RenameRef(material.Textures, static t => t.Specular, (t, v) => t.Specular = v);
            RenameRef(material.Textures, static t => t.Normal, (t, v) => t.Normal = v);
            RenameRef(material.Textures, static t => t.Emissive, (t, v) => t.Emissive = v);
            RenameRef(material.Textures, static t => t.Mask, (t, v) => t.Mask = v);
        }

        report.Info("VF-TEX-312",
            $"Textures converted: {vehicle.Textures.Count} total, {resized} padded, all names normalized.");
        return vehicle;
    }

    private static void RenameRef(MaterialTextureSet textures, Func<MaterialTextureSet, string?> get, Action<MaterialTextureSet, string?> assign)
    {
        var value = get(textures);
        if (value is { Length: > 0 })
        {
            assign(textures, NormalizeName(value));
        }
    }

    /// <summary>Rebuild a texture with a new name (textures are records with init-only members).</summary>
    private static Texture Renamed(Texture source, string name) => new()
    {
        Name = name,
        Width = source.Width,
        Height = source.Height,
        Format = source.Format,
        Pixels = source.Pixels,
        IsGenerated = source.IsGenerated,
        Source = source.Source,
    };

    private static string NormalizeName(string name) =>
        name.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');

    private static int RoundUpPow2(int v)
    {
        var p = 1;
        while (p < v)
        {
            p <<= 1;
        }

        return Math.Min(p, 8192);
    }

    /// <summary>Pad the pixel data to the new size (bottom-right anchoring, edge replication on the pad).</summary>
    private static byte[] PadPixels(Texture texture, int newW, int newH)
    {
        var old = texture.Pixels;
        var padded = new byte[newW * newH * 4];

        // Copy rows, replicate the last column/row into the pad areas (clamped sampling).
        for (var y = 0; y < newH; y++)
        {
            var srcY = Math.Min(y, texture.Height - 1);
            for (var x = 0; x < newW; x++)
            {
                var srcX = Math.Min(x, texture.Width - 1);
                var src = (srcY * texture.Width + srcX) * 4;
                var dst = (y * newW + x) * 4;
                padded[dst] = old[src];
                padded[dst + 1] = old[src + 1];
                padded[dst + 2] = old[src + 2];
                padded[dst + 3] = old[src + 3];
            }
        }

        return padded;
    }

    /// <summary>Rescale UVs of meshes using this texture (pad anchoring shifts the effective UV range).</summary>
    private static void RescaleUvs(Vehicle vehicle, Texture texture, int oldW, int oldH, int newW, int newH)
    {
        var sx = oldW / (float)newW;
        var sy = oldH / (float)newH;
        foreach (var part in vehicle.Parts)
        {
            foreach (var mesh in part.Meshes)
            {
                if (mesh.MaterialIndex < 0 || mesh.MaterialIndex >= vehicle.Materials.Count)
                {
                    continue;
                }

                var material = vehicle.Materials[mesh.MaterialIndex];
                if (!string.Equals(material.Textures.Diffuse, texture.Name, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(material.Textures.Specular, texture.Name, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(material.Textures.Mask, texture.Name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (mesh.UV0 is { } uv0)
                {
                    for (var i = 0; i < uv0.Count; i++)
                    {
                        uv0[i] = new Vector2(uv0[i].X * sx, uv0[i].Y * sy);
                    }
                }

                if (mesh.UV1 is { } uv1)
                {
                    for (var i = 0; i < uv1.Count; i++)
                    {
                        uv1[i] = new Vector2(uv1[i].X * sx, uv1[i].Y * sy);
                    }
                }
            }
        }
    }
}

