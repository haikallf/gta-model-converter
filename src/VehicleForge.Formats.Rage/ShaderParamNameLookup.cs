using CodeWalker.GameFiles;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Resolves shader parameter hash names for the vehicle shader set. Only the
/// parameters our writers touch need names; everything else falls back to the
/// numeric hash (display-only concern).
/// </summary>
public static class ShaderParamNameLookup
{
    private static readonly Dictionary<uint, string> Names = new()
    {
        [JenkHash.GenHash("DiffuseSampler")] = "DiffuseSampler",
        [JenkHash.GenHash("BumpSampler")] = "BumpSampler",
        [JenkHash.GenHash("SpecSampler")] = "SpecSampler",
        [JenkHash.GenHash("DetailSampler")] = "DetailSampler",
        [JenkHash.GenHash("EnvironmentSampler")] = "EnvironmentSampler",
        [JenkHash.GenHash("diffuseTexture")] = "diffuseTexture",
        [JenkHash.GenHash("DiffuseTex")] = "DiffuseTex",
        [JenkHash.GenHash("specularSampler")] = "specularSampler",
        [JenkHash.GenHash("normalSampler")] = "normalSampler",
        [JenkHash.GenHash("detailSampler")] = "detailSampler",
    };

    public static string Resolve(uint hash) =>
        Names.TryGetValue(hash, out var name) ? name : hash.ToString();
}
