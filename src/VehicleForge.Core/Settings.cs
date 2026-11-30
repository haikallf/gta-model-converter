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
    public string? Theme { get; set; }

    public static string DefaultFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "VehicleForge", "settings.json");

    /// <summary>Test/local override path (tests\local.settings.json, git-ignored).</summary>
    public static string? OverrideFilePath { get; set; }

    public static string ActiveFilePath => OverrideFilePath ?? DefaultFilePath;

    public static Settings Load()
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
