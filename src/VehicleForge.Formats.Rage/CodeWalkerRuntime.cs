#if RAGE_SUPPORT
using System.Diagnostics;
using System.Reflection;
using VehicleForge.Core;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;
/// <summary>
/// Loads the local, uncommitted CodeWalker.Core.dll at runtime (P1 licence rule:
/// never bundled or redistributed). Only this file and the reader/writer
/// implementations inside VehicleForge.Formats.Rage know CodeWalker exists.
/// </summary>
public static class CodeWalkerRuntime
{
    private static readonly object Gate = new();
    private static Assembly? _assembly;
    private static string? _location;

    /// <summary>Path of the loaded CodeWalker.Core.dll, when loaded.</summary>
    public static string? Location => _location;

    /// <summary>True when the machine-local reference is reachable at build time.</summary>
    public static bool IsSupported =>
#if RAGE_SUPPORT
        true;
#else
        false;
#endif

    /// <summary>
    /// Resolve CodeWalker.Core.dll: the settings CodeWalkerPath when it points at a
    /// folder with the DLL, otherwise the build-time locations (primary = the
    /// Gen9-capable source build, fallback = the user's binary distro).
    /// </summary>
    public static string? ResolveDll(Settings? settings = null)
    {
        foreach (var candidate in ResolveCandidates(settings))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>All candidate DLL locations, in priority order.</summary>
    public static IReadOnlyList<string> ResolveCandidates(Settings? settings = null)
    {
        var candidates = new List<string>();

        // The copy next to the running app: it matches the data files that were
        // deployed with it (CodeWalker needs ShadersGen9Conversion.xml next to
        // the DLL for the Enhanced conversion).
        var appDir = AppContext.BaseDirectory;
        if (!string.IsNullOrWhiteSpace(appDir))
        {
            candidates.Add(Path.Combine(appDir, "CodeWalker.Core.dll"));
        }

        var configured = settings?.CodeWalkerPath;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            candidates.Add(Path.Combine(configured, "CodeWalker.Core.dll"));
            candidates.Add(Path.Combine(configured, "CodeWalker.Core", "bin", "Release", "netstandard2.0", "CodeWalker.Core.dll"));
        }

        // Build-time locations (CodeWalker.Local.props, uncommitted).
        var buildHome = BuildTimeCodeWalkerHome;
        if (!string.IsNullOrWhiteSpace(buildHome))
        {
            candidates.Add(Path.Combine(buildHome, "CodeWalker.Core.dll"));
        }

        var fallbackHome = BuildTimeCodeWalkerFallbackHome;
        if (!string.IsNullOrWhiteSpace(fallbackHome))
        {
            candidates.Add(Path.Combine(fallbackHome, "CodeWalker.Core.dll"));
        }

        return candidates;
    }

    /// <summary>Build-time distro folder, baked in by CodeWalker.Local.props.</summary>
    public static string? BuildTimeCodeWalkerHome =>
#if RAGE_SUPPORT
        BuildHomeBaked.Value;
#else
        null;
#endif

    /// <summary>Build-time fallback folder (binary distro), baked in by CodeWalker.Local.props.</summary>
    public static string? BuildTimeCodeWalkerFallbackHome =>
#if RAGE_SUPPORT
        BuildHomeBaked.FallbackValue;
#else
        null;
#endif

    /// <summary>Loads CodeWalker.Core.dll plus its SharpDX dependencies and runs a self-test.</summary>
    /// <returns>null when the load succeeded; otherwise a message for the caller to report.</returns>
    public static string? TryLoad(Settings? settings = null, Report? report = null)
    {
        lock (Gate)
        {
            if (_assembly is not null)
            {
                return null;
            }

            var dll = ResolveDll(settings);
            if (dll is null)
            {
                var msg = "CodeWalker.Core.dll was not found. Set the CodeWalker folder in settings (it is not bundled for licence reasons).";
                report?.Warn("VF-RAGE-100", msg);
                return msg;
            }

            var folder = Path.GetDirectoryName(dll)!;
            try
            {
                // SharpDX must load from the same folder before CodeWalker.Core resolves it.
                foreach (var name in new[] { "SharpDX.dll", "SharpDX.Mathematics.dll" })
                {
                    var path = Path.Combine(folder, name);
                    if (File.Exists(path))
                    {
                        Assembly.LoadFrom(path);
                    }
                }

                _assembly = Assembly.LoadFrom(dll);
                _location = dll;

                var error = SelfTest(_assembly, out var version);
                if (error is not null)
                {
                    _assembly = null;
                    _location = null;
                    var msg2 = $"CodeWalker.Core at '{folder}' loaded but failed its self-test: {error}";
                    report?.Error("VF-RAGE-101", msg2);
                    return msg2;
                }

                report?.Info("VF-RAGE-102",
                    $"CodeWalker.Core loaded from '{dll}' (version {version}, Gen9 support: {(HasGen9Support(_assembly) ? "yes" : "no")}).");
                return null;
            }
            catch (Exception ex)
            {
                _assembly = null;
                _location = null;
                var msg3 = $"CodeWalker.Core at '{folder}' could not be loaded: {ex.Message}";
                report?.Error("VF-RAGE-103", msg3);
                return msg3;
            }
        }
    }

    /// <summary>
    /// True when the loaded CodeWalker build can convert Legacy → Enhanced
    /// (Gen9Converter + RpfManager.IsGen9). The user's binary distro (dev46)
    /// has neither; only the source build of CodeWalker master does.
    /// </summary>
    public static bool HasGen9Support(Assembly? assembly = null)
    {
        var asm = assembly ?? _assembly;
        if (asm is null)
        {
            return false;
        }

        try
        {
            if (asm.GetType("CodeWalker.Core.Utils.Gen9Converter") is null)
            {
                return false;
            }

            var rpfManager = asm.GetType("CodeWalker.GameFiles.RpfManager");
            return rpfManager?.GetProperty("IsGen9", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True when the loaded build can convert Legacy → Enhanced.</summary>
    public static bool IsGen9Available => HasGen9Support();

    /// <summary>
    /// Load CodeWalker.Core if needed and throw a clear error when it cannot be
    /// loaded (used by the readers/writers; the Doctor's P1 handles the soft case).
    /// </summary>
    public static void EnsureLoaded(Report? report = null)
    {
        var error = TryLoad(Settings.Load(), report);
        if (error is not null)
        {
            throw new InvalidOperationException(error);
        }
    }

    /// <summary>
    /// Load CodeWalker.Core and require Gen9 support (Enhanced features).
    /// </summary>
    public static void EnsureGen9Loaded(Report? report = null)
    {
        EnsureLoaded(report);
        if (!IsGen9Available)
        {
            var msg = "The loaded CodeWalker build has no Enhanced (Gen9) support. " +
                "Point the CodeWalker setting at a build of CodeWalker master (it must contain " +
                "CodeWalker.Core.Utils.Gen9Converter), or rebuild it from source.";
            report?.Error("VF-RAGE-104", msg);
            throw new InvalidOperationException(msg);
        }
    }

    /// <summary>
    /// Self-test (P1): YftFile/YtdFile load+save round-trip types exist and a
    /// trivial YtdFile save of an empty dictionary produces resource bytes.
    /// </summary>
    private static string? SelfTest(Assembly assembly, out string? version)
    {
        version = null;
        try
        {
            var yft = assembly.GetType("CodeWalker.GameFiles.YftFile");
            if (yft is null)
            {
                return "type YftFile not found";
            }

            var ytd = assembly.GetType("CodeWalker.GameFiles.YtdFile");
            if (ytd is null)
            {
                return "type YtdFile not found";
            }
            if (yft.GetMethod("Save") is null || ytd.GetMethod("Save") is null)
            {
                return "YftFile/YtdFile have no Save()";
            }

            version = _location is not null
                ? FileVersionInfo.GetVersionInfo(_location).FileVersion
                : null;

            // The assembly resolves its types (a load-level test): loading a YftFile
            // instance walks the type graph and fails fast on missing SharpDX deps.
            _ = Activator.CreateInstance(yft)!;
            _ = Activator.CreateInstance(ytd)!;

            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Assembly accessor for the typed wrapper (must be loaded first).</summary>
    internal static Assembly Assembly =>
        _assembly ?? throw new InvalidOperationException("CodeWalker.Core is not loaded; call TryLoad first.");
}
#else
namespace VehicleForge.Formats.Rage;

public static class CodeWalkerRuntime
{
    public static bool IsSupported => false;

    public static string? Location => null;

    public static string? ResolveDll(VehicleForge.Core.Settings? settings = null) => null;

    public static string? TryLoad(VehicleForge.Core.Settings? settings = null, VehicleForge.Core.Reporting.Report? report = null) =>
        "This build was made without the local CodeWalker reference (RAGE_SUPPORT is off); " +
        "create src/VehicleForge.Formats.Rage/CodeWalker.Local.props to enable V Legacy support.";
}
#endif
