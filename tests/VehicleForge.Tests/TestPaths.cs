namespace VehicleForge.Tests;

/// <summary>
/// Shared local paths for real-file tests. Tests skip silently when the
/// paths are absent (machines without the game installs).
/// </summary>
public static class TestPaths
{
    public static string SaPath => @"E:\Games\Grand Theft Auto San Andreas";

    public static string SaHandlingCfg => Path.Combine(SaPath, "data", "handling.cfg");
}
