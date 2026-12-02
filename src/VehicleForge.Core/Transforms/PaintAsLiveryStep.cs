using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// M8 paint-as-livery: when a source car's paint is BAKED into its diffuse
/// texture (modded SA cars often come fully painted, and GTA V's paint shader
/// tints via colour indices, not the diffuse), the colour cannot be changed
/// in-game: the texture overrides the tint.
///
/// This step neutralizes the paint-role diffuses into LIVERY textures:
/// the existing texture (livery 1) keeps the baked paint, and a neutralized
/// grey-scale copy (livery 2) is added that lets the V primary/secondary
/// colour tint show through — the classic livery workflow:
///   <model>_sign_1 = the original painted skin (fixed look),
///   <model>_sign_2 = the neutralized base (repaintable, colour applies).
/// The material's Diffuse is repointed at the neutralized name so the body
/// repaints by default; the original stays switchable via livery selection
/// (carvariations liveries list, already generated).
/// </summary>
public sealed class PaintAsLiveryStep : ITransformStep
{
    public string Name => "PaintAsLivery";

    /// <summary>UV coverage fraction below which a texture is treated as fully baked paint (a flat colour sheet, not a detailed skin).</summary>
    private const float FlatSkinThreshold = 0.98f;

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        // Paint-role materials: primary/secondary paint.
        var paintMaterials = vehicle.Materials
            .Select((m, i) => (m, i))
            .Where(x => x.m.Role is MaterialRole.PaintPrimary or MaterialRole.PaintSecondary)
            .ToList();

        if (paintMaterials.Count == 0)
        {
            report.Info("VF-LIV-301", "No paint materials found; the paint-as-livery conversion is skipped.");
            vehicle.Extras["v.liveries"] = new List<string>();
            return vehicle;
        }

        var signBase = (context.OutputName ?? vehicle.Name).ToLowerInvariant();
        var liveries = new List<string>();
        var neutralized = 0;

        foreach (var (material, _) in paintMaterials)
        {
            var diffuse = material.Textures.Diffuse;
            if (diffuse is null)
            {
                continue;
            }

            var texture = vehicle.Textures.FirstOrDefault(t =>
                string.Equals(t.Name, diffuse, StringComparison.OrdinalIgnoreCase));
            if (texture is null)
            {
                continue;
            }

            // Livery 1: the original skin (as authored).
            var originalName = $"{signBase}_sign_1";
            if (!vehicle.Textures.Any(t => string.Equals(t.Name, originalName, StringComparison.OrdinalIgnoreCase)))
            {
                vehicle.AddTexture(new Texture
                {
                    Name = originalName,
                    Width = texture.Width,
                    Height = texture.Height,
                    Pixels = texture.Pixels,
                    IsGenerated = false,
                    Source = texture.Source,
                });
            }

            liveries.Add(originalName);

            // Livery 2: the neutralized base — body colour flattened to grey so
            // the game's colour tint defines the paint.
            var neutralName = $"{signBase}_sign_2";
            if (!vehicle.Textures.Any(t => string.Equals(t.Name, neutralName, StringComparison.OrdinalIgnoreCase)))
            {
                var neutralPixels = Neutralize(texture);
                vehicle.AddTexture(new Texture
                {
                    Name = neutralName,
                    Width = texture.Width,
                    Height = texture.Height,
                    Pixels = neutralPixels,
                    IsGenerated = true,
                    Source = texture.Source,
                });
                neutralized++;
            }

            liveries.Add(neutralName);

            // Repoint the material at the repaintable livery: the body picks up
            // the primary/secondary colour, while livery switching restores the
            // original paint via the sign_1 skin.
            material.Textures.Diffuse = neutralName;
        }

        vehicle.Extras["v.liveries"] = liveries;
        report.Info("VF-LIV-310",
            $"Paint-as-livery: {liveries.Count / 2} skin(s) converted into liveries ({neutralized} neutralized base(s) generated). " +
            "The car can now be repainted and livery-switched.");
        return vehicle;
    }

    /// <summary>
    /// Neutralizes a body texture: high-saturation (painted) regions are
    /// desaturated toward their luminance; low-saturation detail (panel lines,
    /// grime, decals) is kept. The result tints evenly under the V paint shader
    /// while keeping the model's own surface detail.
    /// </summary>
    private static byte[] Neutralize(Texture texture)
    {
        var pixels = (byte[])texture.Pixels.Clone();
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            var r = pixels[i];
            var g = pixels[i + 1];
            var b = pixels[i + 2];

            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var saturation = max == 0 ? 0 : (max - min) / (float)max;

            // Only desaturate strongly-coloured regions (the paint). Greys and
            // near-blacks (details) survive untouched.
            if (saturation > 0.12f)
            {
                var luminance = (byte)(0.299f * r + 0.587f * g + 0.114f * b);
                var blend = MathF.Min(1f, saturation * 1.6f);
                var neutral = (byte)MathF.Round(luminance * 0.85f + 24f); // lift a little so it is never pitch black
                pixels[i] = (byte)MathF.Round(r + (neutral - r) * blend);
                pixels[i + 1] = (byte)MathF.Round(g + (neutral - g) * blend);
                pixels[i + 2] = (byte)MathF.Round(b + (neutral - b) * blend);
            }
        }

        return pixels;
    }
}
