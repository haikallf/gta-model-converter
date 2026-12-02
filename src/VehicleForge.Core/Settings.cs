using System.Text.Json;
using System.Text.Json.Serialization;

namespace VehicleForge.Core;

/// <summary>
/// Per-user settings, persisted to %APPDATA%\VehicleForge\settings.json.
/// Never committed; tests inject paths explicitly.
/// </summary>
public sealed class Settings
{
    public string? SaPath { get; set; }

    public string? LegacyPath { get; set; }

    public string? EnhancedPath { get; set; }

    public string? CodeWalkerPath { get; set; }

    public string? InputPath { get; set; }

    public string? OutputPath { get; set; }

    /// <summary>Liquid glass surfaces (D18): off, on, or auto (auto drops below 60 fps).</summary>
    public string Glass { get; set; } = "auto";

    /// <summary>UI theme: dark or light. Empty means "follow Windows".</summary>
    /// <summary>
    /// M7: generate a placeholder interior when the SA source has none (auto/on/off).
    /// Default off: SA cars bake their seats and dashboard into the chassis mesh,
    /// so the placeholder duplicated them and, mispositioned, sat on the
    /// windscreen (game test 2026-12-02). Enable with "config set interior on"
    /// only once its placement is verified in-game.
    /// </summary>
    public string Interior { get; set; } = "off";

    /// <summary>
    /// M7: write the SA _dam geometry into the fragment's damage slots (auto/on/off).
    /// Default off: the fragment has no native per-part damage slot, so the
    /// damage drawable renders unconditionally (visible chunk in-game).
    /// </summary>
    public string Damage { get; set; } = "off";

    /// <summary>
    /// M8 tuning: convert upgrade geometry into V mod-shop parts (on/off).
    /// Default on: SA tuning frames (spoiler/skirts/exhaust) become carcols
    /// modkit entries; missing slots are synthesized from the body bounds.
    /// </summary>
    public string Tuning { get; set; } = "on";

    /// <summary>
    /// M8 paint-as-livery: neutralize baked paint into liveries (on/off).
    /// Default on: the original skin becomes livery 1, a neutralized repaintable
    /// base becomes livery 2, and the body colour can be changed in-game.
    /// </summary>
    public string Liveries { get; set; } = "on";

    public string? Theme { get; set; }

    /// <summary>Accent hue preset (11-ui-revamp-plan.md S11): indigo, violet, cyan, teal, amber, rose, mono.</summary>
    public string Accent { get; set; } = "indigo";

    /// <summary>Interface density: comfortable or compact.</summary>
    public string Density { get; set; } = "comfortable";

    /// <summary>Motion: auto, reduced or off.</summary>
    public string Motion { get; set; } = "auto";

    /// <summary>Frame-rate chip visibility: off, auto or always.</summary>
    public string ShowFps { get; set; } = "off";

    /// <summary>Device-pixel-ratio cap: auto, 1, 1.5 or 2.</summary>
    public string PixelRatioCap { get; set; } = "auto";

    /// <summary>MSAA in the viewer: on or off.</summary>
    public string Msaa { get; set; } = "on";

    public static string DefaultFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "VehicleForge", "settings.json");

    /// <summary>Test/local override path (tests\local.settings.json, git-ignored).</summary>
    public static string? OverrideFilePath { get; set; }

    public static string ActiveFilePath => OverrideFilePath ?? DefaultFilePath;

    /// <summary>
    /// Test/call-scoped in-memory override: when set, Load() returns this
    /// instance instead of reading the file. The engine bridge uses it to
    /// apply per-request feature flags (tuning/liveries) to the conversion
    /// services, which load settings internally.
    /// </summary>
    public static Settings? Ambient { get; set; }

    public static Settings Load() => Ambient ?? LoadFile();

    private static Settings LoadFile()
    {
        var path = ActiveFilePath;
        if (!File.Exists(path))
        {
            return new Settings();
        }

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<Settings>(json, JsonOptions) ?? new Settings();
    }

    public void Save()
    {
        var path = ActiveFilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}
