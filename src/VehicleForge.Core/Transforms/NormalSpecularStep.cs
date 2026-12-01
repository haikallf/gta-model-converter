using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// M7 task 2: normal and specular map generation for the "Good" quality tier.
/// - Normal maps: derived from the diffuse texture's luminance as a height
///   heuristic (Sobel), with a tunable strength; conservative default.
/// - Specular maps: derived from the material role + a modulation from the
///   diffuse luminance, with sane per-role defaults (paint, chrome, plastic,
///   rubber, glass).
/// Generated maps are marked <c>IsGenerated</c> on the texture and reported
/// (VF-NSG-301/302/303) so the quality report can list generated vs converted.
/// </summary>
public sealed class NormalSpecularStep : ITransformStep
{
    /// <summary>Normal strength (z-bias): 1.0 is very conservative, 3.0 punchy.</summary>
    public float NormalStrength { get; init; } = 1.5f;

    public string Name => "NormalSpecular";

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        var normals = 0;
        var speculars = 0;

        foreach (var material in vehicle.Materials)
        {
            // Normal map: only when the material has a diffuse and no existing normal.
            if (material.Textures.Diffuse is { Length: > 0 } diffuseName
                && material.Textures.Normal is null
                && vehicle.Textures.FirstOrDefault(t => string.Equals(t.Name, diffuseName, StringComparison.OrdinalIgnoreCase)) is { } diffuse)
            {
                var normalName = diffuse.Name + "_n";
                if (vehicle.Textures.All(t => !string.Equals(t.Name, normalName, StringComparison.OrdinalIgnoreCase)))
                {
                    var normal = GenerateNormal(diffuse, NormalStrength);
                    normalName = normal.Name;
                    vehicle.AddTexture(normal);
                    material.Textures.Normal = normalName;
                    normals++;
                }
            }

            // Specular map: only when the material has a diffuse and no existing specular.
            if (material.Textures.Diffuse is { Length: > 0 } specDiffuseName
                && material.Textures.Specular is null
                && vehicle.Textures.FirstOrDefault(t => string.Equals(t.Name, specDiffuseName, StringComparison.OrdinalIgnoreCase)) is { } specDiffuse)
            {
                var specName = specDiffuse.Name + "_s";
                if (vehicle.Textures.All(t => !string.Equals(t.Name, specName, StringComparison.OrdinalIgnoreCase)))
                {
                    var specular = GenerateSpecular(specDiffuse, material.Role);
                    specName = specular.Name;
                    vehicle.AddTexture(specular);
                    material.Textures.Specular = specName;
                    speculars++;
                }
            }
        }

        // Track generation for the quality report (task 8).
        var generated = vehicle.Extras.TryGetValue("generated.textures", out var existing)
            && existing is List<string> names ? names : new List<string>();
        foreach (var texture in vehicle.Textures.Where(t => t.IsGenerated))
        {
            if (!generated.Contains(texture.Name))
            {
                generated.Add(texture.Name);
            }
        }

        vehicle.Extras["generated.textures"] = generated;

        report.Info("VF-NSG-301",
            $"Generated {normals} normal map(s) (strength {NormalStrength}) and {speculars} specular map(s).");
        return vehicle;
    }

    /// <summary>
    /// Sobel over the diffuse luminance as a height heuristic, converted to a
    /// tangent-space normal (RGB = XYZ, +Z out). Pure flat areas encode (128,128,255).
    /// </summary>
    internal static Texture GenerateNormal(Texture diffuse, float strength)
    {
        var w = diffuse.Width;
        var h = diffuse.Height;
        var pixels = new byte[w * h * 4];

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                // Luminance of the 3×3 neighbourhood (clamped sampling).
                var lum = LuminanceAt(diffuse, x, y);
                var lumXm = LuminanceAt(diffuse, x - 1, y);
                var lumXp = LuminanceAt(diffuse, x + 1, y);
                var lumYm = LuminanceAt(diffuse, x, y - 1);
                var lumYp = LuminanceAt(diffuse, x, y + 1);

                var gx = (lumXm - lumXp) * strength;
                var gy = (lumYm - lumYp) * strength;

                var len = MathF.Sqrt(gx * gx + gy * gy + 1f);
                var nx = gx / len;
                var ny = gy / len;
                var nz = 1f / len;

                var i = (y * w + x) * 4;
                pixels[i] = (byte)Math.Clamp((nx * 0.5f + 0.5f) * 255f, 0, 255);
                pixels[i + 1] = (byte)Math.Clamp((ny * 0.5f + 0.5f) * 255f, 0, 255);
                pixels[i + 2] = (byte)Math.Clamp((nz * 0.5f + 0.5f) * 255f, 0, 255);
                pixels[i + 3] = 255;

                _ = lum; // readability: keep the neighbourhood reads explicit above
            }
        }

        return new Texture
        {
            Name = diffuse.Name + "_n",
            Width = w,
            Height = h,
            Format = TextureFormat.Rgba8,
            Pixels = pixels,
            IsGenerated = true,
        };
    }

    /// <summary>
    /// Specular intensity from the role defaults modulated by the diffuse luminance
    /// (dark areas of a chrome part stay shiny, bright paint chips get a hotspot).
    /// Grayscale in R, G, B; alpha 255.
    /// </summary>
    internal static Texture GenerateSpecular(Texture diffuse, MaterialRole role)
    {
        var baseLevel = role switch
        {
            MaterialRole.Chrome => 230,       // near-mirror
            MaterialRole.Glass => 180,         // sharp, low-spread highlight
            MaterialRole.PaintPrimary => 140,  // clear-coat hotspot
            MaterialRole.PaintSecondary => 140,
            MaterialRole.Interior => 60,       // matte plastic
            MaterialRole.Tyre => 15,           // rubber: almost none
            MaterialRole.Light => 90,
            _ => 70,                           // generic plastic
        };

        var w = diffuse.Width;
        var h = diffuse.Height;
        var pixels = new byte[w * h * 4];

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                var lum = Luminance(diffuse.Pixels, i);
                var level = Math.Clamp(baseLevel + ((lum - 128) * 30) / 100, 0, 255);
                pixels[i] = (byte)level;
                pixels[i + 1] = (byte)level;
                pixels[i + 2] = (byte)level;
                pixels[i + 3] = 255;
            }
        }

        return new Texture
        {
            Name = diffuse.Name + "_s",
            Width = w,
            Height = h,
            Format = TextureFormat.Rgba8,
            Pixels = pixels,
            IsGenerated = true,
        };
    }

    private static byte LuminanceAt(Texture texture, int x, int y)
    {
        x = Math.Clamp(x, 0, texture.Width - 1);
        y = Math.Clamp(y, 0, texture.Height - 1);
        return Luminance(texture.Pixels, (y * texture.Width + x) * 4);
    }

    private static byte Luminance(byte[] rgba, int i) =>
        (byte)((rgba[i] * 299 + rgba[i + 1] * 587 + rgba[i + 2] * 114) / 1000);
}
