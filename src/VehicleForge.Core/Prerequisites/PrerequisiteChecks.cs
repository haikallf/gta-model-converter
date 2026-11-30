using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VehicleForge.Core.Prerequisites;

/// <summary>
/// The built-in checks. P5, P6, P7, P10 are fully implemented in M1;
/// P1-P4 and P8-P12 are stubs that detect-and-report (filled in M3/M4/M8).
/// </summary>
public sealed class PrerequisiteChecks
{
    /// <summary>Filesystem abstraction so tests can fake directory trees.</summary>
    public interface IFileSystem
    {
        bool DirectoryExists(string path);

        bool FileExists(string path);

        bool CanWrite(string directory);

        long? FreeSpaceBytes(string path);
    }

    public sealed class RealFileSystem : IFileSystem
    {
        public bool DirectoryExists(string path) => Directory.Exists(path);

        public bool FileExists(string path) => File.Exists(path);

        public bool CanWrite(string directory)
        {
            try
            {
                var probe = Path.Combine(directory, $".vf-probe-{Guid.NewGuid():N}");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public long? FreeSpaceBytes(string path)
        {
            try
            {
                var drive = Path.GetPathRoot(Path.GetFullPath(path));
                return new DriveInfo(drive!).AvailableFreeSpace;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    private readonly IFileSystem _fs;

    public PrerequisiteChecks(IFileSystem? fileSystem = null) =>
        _fs = fileSystem ?? new RealFileSystem();

    public IEnumerable<IPrerequisiteCheck> All() =>
    [
        new P1CodeWalker(_fs),
        new P2Legacy(_fs),
        new P3Enhanced(_fs),
        new P4Sa(_fs),
        new P5Input(_fs),
        new P6Output(_fs),
        new P7DotNet(),
        new P8WebView2(),
        new P10DiskSpace(_fs),
        new P11GameRunning(),
        new P12ModLoader(_fs),
    ];

    // ---- P1: CodeWalker.Core (real detection since M3: folder, DLL, load self-test) ----

    /// <summary>Self-test hook the Rage wrapper registers at startup (keeps Core free of CodeWalker).</summary>
    public static Func<string, string?>? CodeWalkerSelfTest { get; set; }

    /// <summary>Reports whether the loaded CodeWalker build can convert to Enhanced (Gen9).</summary>
    public static Func<bool?>? Gen9SupportCheck { get; set; }

    /// <summary>Reports which CodeWalker build is actually loaded (path).</summary>
    public static Func<string?>? LoadedBuildInfo { get; set; }

    private sealed class P1CodeWalker(IFileSystem fs) : IPrerequisiteCheck
    {
        public string Id => "P1";

        public IReadOnlyCollection<string> JobTypes => ["convert", "roundtrip"];

        public CheckResult Run(Settings s, JobContext job)
        {
            var path = s.CodeWalkerPath;
            if (string.IsNullOrWhiteSpace(path))
                return Missing("CodeWalker location is not configured.");

            if (!fs.DirectoryExists(path))
                return Missing($"CodeWalker folder '{path}' does not exist.", "Fix the path in settings or run `vehicleforge config set codewalker <path>`.");

            if (!fs.FileExists(Path.Combine(path, "CodeWalker.Core.dll")))
                return new(Level.Warning, "PRE-P1-INVALID",
                    $"'{path}' has no CodeWalker.Core.dll; V Legacy and Enhanced features will be limited.",
                    "Point this at the folder containing the built CodeWalker binaries.");

            // Load + self-test through the Rage wrapper (P1 "loads and self-test passes").
            var error = CodeWalkerSelfTest is { } test ? test(path) : null;
            if (error is not null)
            {
                return new(Level.Warning, "PRE-P1-SELFTEST",
                    $"CodeWalker.Core at '{path}' could not be loaded: {error}",
                    "The DLL may be an incompatible build or its SharpDX files are missing.");
            }

            // The Enhanced conversion needs a Gen9-capable build (CodeWalker master).
            var gen9 = Gen9SupportCheck is { } check ? check() : null;
            var loaded = LoadedBuildInfo is { } info ? info() : null;
            var details = new Dictionary<string, string>();
            if (loaded is { Length: > 0 })
            {
                details["loaded from"] = loaded;
            }

            if (gen9 is not null)
            {
                details["Enhanced (Gen9) support"] = gen9.Value ? "available" : "not available";
            }

            if (gen9 == false)
            {
                return new(Level.Warning, "PRE-P1-NO-GEN9",
                    $"CodeWalker at '{path}' works for V Legacy, but has no Enhanced (Gen9) support; " +
                    "the Legacy → Enhanced conversion is unavailable.",
                    "Point the CodeWalker setting at a build of CodeWalker master (it must contain " +
                    "CodeWalker.Core.Utils.Gen9Converter), or build it from source.",
                    details);
            }

            return new(Level.Ok, "PRE-P1-OK", $"CodeWalker found at '{path}' and the self-test passed.", Details: details);
        }

        private static CheckResult Missing(string message, string? fix = null) =>
            new(Level.Warning, "PRE-P1-MISSING", message, fix ?? "Browse to the local CodeWalker build folder; it is not bundled for licence reasons.");

        private static CheckResult Ok(string path) =>
            new(Level.Ok, "PRE-P1-OK", $"CodeWalker found at '{path}' and the self-test passed.");
    }

    // ---- P2: GTA V Legacy (stub; real detection in M3) ----

    private sealed class P2Legacy(IFileSystem fs) : IPrerequisiteCheck
    {
        public string Id => "P2";

        public IReadOnlyCollection<string> JobTypes => ["convert"];

        public CheckResult Run(Settings s, JobContext job)
        {
            var path = s.LegacyPath;
            if (string.IsNullOrWhiteSpace(path))
                return new(Level.Warning, "PRE-P2-MISSING",
                    "GTA V Legacy folder is not configured.",
                    "Browse to the Legacy install folder; features needing it are disabled until then.");

            if (!fs.DirectoryExists(path))
                return new(Level.Warning, "PRE-P2-MISSING", $"Legacy folder '{path}' does not exist.");

            var hasExe = fs.FileExists(Path.Combine(path, "GTA5.exe"));
            var hasRpf = fs.FileExists(Path.Combine(path, "common.rpf")) && fs.FileExists(Path.Combine(path, "x64a.rpf"));
            if (hasExe && hasRpf)
            {
                var modReady = fs.FileExists(Path.Combine(path, "ScriptHookV.dll"))
                    || fs.DirectoryExists(Path.Combine(path, "mods"));
                return modReady
                    ? new(Level.Ok, "PRE-P2-OK", $"Legacy install detected at '{path}' and mod-ready.")
                    : new(Level.Warning, "PRE-P2-NOT-MODREADY",
                        $"Legacy install detected at '{path}' but it is not mod-ready.",
                        "Legacy output can be produced but not tested on this machine.");
            }

            return new(Level.Warning, "PRE-P2-INVALID", $"'{path}' does not look like a Legacy install (missing GTA5.exe / common.rpf / x64a.rpf).");
        }
    }

    // ---- P3: GTA V Enhanced (stub; real detection in M4) ----

    private sealed class P3Enhanced(IFileSystem fs) : IPrerequisiteCheck
    {
        public string Id => "P3";

        public IReadOnlyCollection<string> JobTypes => ["convert"];

        public CheckResult Run(Settings s, JobContext job)
        {
            var path = s.EnhancedPath;
            if (string.IsNullOrWhiteSpace(path))
                return new(Level.Warning, "PRE-P3-MISSING",
                    "GTA V Enhanced folder is not configured.",
                    "Enhanced output still works without it, with a warning that it cannot be validated against stock.");

            if (!fs.DirectoryExists(path))
                return new(Level.Warning, "PRE-P3-MISSING", $"Enhanced folder '{path}' does not exist.");

            var hasExe = fs.FileExists(Path.Combine(path, "GTA5_Enhanced.exe"));
            var hasRpf = fs.FileExists(Path.Combine(path, "common.rpf")) && fs.FileExists(Path.Combine(path, "x64a.rpf"));
            if (!hasExe || !hasRpf)
            {
                return new(Level.Warning, "PRE-P3-INVALID", $"'{path}' does not look like an Enhanced install (missing GTA5_Enhanced.exe / common.rpf / x64a.rpf).");
            }

            // Mod loader layout (doc 09): the Enhanced install uses NVE + onigiri.
            var hasNve = fs.FileExists(Path.Combine(path, "NVE.asi"));
            var hasOnigiri = fs.FileExists(Path.Combine(path, "onigiri.asi"));
            var packsFolder = Path.Combine(path, "onigiri", "dlcpacks");
            var hasPacks = fs.DirectoryExists(packsFolder);
            var packCount = hasPacks ? Directory.GetDirectories(packsFolder).Length : 0;
            var details = new Dictionary<string, string>
            {
                ["NVE.asi"] = hasNve ? "found" : "missing",
                ["onigiri.asi"] = hasOnigiri ? "found" : "missing",
                ["onigiri\\dlcpacks"] = hasPacks ? $"{packCount} pack(s)" : "missing",
            };

            if (hasNve && hasOnigiri && hasPacks)
            {
                return new(Level.Ok, "PRE-P3-OK",
                    $"Enhanced install detected at '{path}' (mod-ready, {packCount} add-on pack(s)).",
                    Details: details);
            }

            // The install itself is valid; only the mod loader is missing, which
            // matters when add-on packs are installed (not for file production).
            return new(Level.Ok, "PRE-P3-OK",
                $"Enhanced install detected at '{path}' (no mod loader found: add-on packs cannot be installed).",
                Details: details);
        }
    }

    // ---- P4: GTA SA (stub; real detection in M3) ----

    private sealed class P4Sa(IFileSystem fs) : IPrerequisiteCheck
    {
        public string Id => "P4";

        public IReadOnlyCollection<string> JobTypes => [];

        public CheckResult Run(Settings s, JobContext job)
        {
            var path = s.SaPath;
            if (string.IsNullOrWhiteSpace(path))
                return new(Level.Warning, "PRE-P4-MISSING",
                    "GTA SA folder is not configured (optional).",
                    "The app asks for handling.cfg and vehicles.ide individually when needed.");

            if (!fs.DirectoryExists(path))
                return new(Level.Warning, "PRE-P4-MISSING", $"SA folder '{path}' does not exist.");

            var hasExe = fs.FileExists(Path.Combine(path, "gta_sa.exe"));
            var hasHandling = fs.FileExists(Path.Combine(path, "data", "handling.cfg"));
            if (hasExe && hasHandling)
                return new(Level.Ok, "PRE-P4-OK", $"SA install detected at '{path}'.",
                    Details: new Dictionary<string, string> { ["handling.cfg"] = "found" });

            return new(Level.Warning, "PRE-P4-INVALID", $"'{path}' does not look like an SA install (missing gta_sa.exe / data\\handling.cfg).");
        }
    }

    // ---- P5: input folder (full) ----

    private sealed class P5Input(IFileSystem fs) : IPrerequisiteCheck
    {
        public string Id => "P5";

        public IReadOnlyCollection<string> JobTypes => ["batch", "convert"];

        public CheckResult Run(Settings s, JobContext job)
        {
            var path = s.InputPath;
            if (string.IsNullOrWhiteSpace(path))
                return new(Level.Warning, "PRE-P5-MISSING",
                    "Input model folder is not configured.",
                    "Browse to the folder containing the vehicles to convert.");

            if (!fs.DirectoryExists(path))
                return new(Level.Warning, "PRE-P5-MISSING", $"Input folder '{path}' does not exist or is not readable.");

            if (!fs.CanWrite(path))
                return new(Level.Ok, "PRE-P5-READONLY", $"Input folder '{path}' exists and is readable (read-only).");

            return new(Level.Ok, "PRE-P5-OK", $"Input folder '{path}' exists and is readable.");
        }
    }

    // ---- P6: output folder (full) ----

    private sealed class P6Output(IFileSystem fs) : IPrerequisiteCheck
    {
        public string Id => "P6";

        public IReadOnlyCollection<string> JobTypes => ["convert", "preview"];

        public CheckResult Run(Settings s, JobContext job)
        {
            var path = s.OutputPath;
            if (string.IsNullOrWhiteSpace(path))
                return new(Level.Warning, "PRE-P6-MISSING",
                    "Output folder is not configured.",
                    "Run `vehicleforge config set output <path>`; the folder is created if it does not exist.");

            var invalid = Path.GetInvalidPathChars().Except(['\0']).Any(path.Contains);
            if (invalid)
                return new(Level.Blocked, "PRE-P6-INVALID", $"Output path '{path}' contains invalid characters.");

            if (!fs.DirectoryExists(path))
            {
                // Exists or creatable: try to create it (matches the spec's offer, best-effort and safe).
                try
                {
                    Directory.CreateDirectory(path);
                }
                catch (Exception)
                {
                    return new(Level.Blocked, "PRE-P6-CREATE", $"Output folder '{path}' does not exist and cannot be created.",
                        "Check permissions and the drive letter.");
                }
            }

            if (!fs.CanWrite(path))
                return new(Level.Blocked, "PRE-P6-READONLY", $"Output folder '{path}' is not writable.",
                    "Choose another folder or fix permissions.");

            var root = Path.GetPathRoot(Path.GetFullPath(path)) ?? path;
            var free = fs.FreeSpaceBytes(path);
            var details = free is { } bytes
                ? new Dictionary<string, string> { ["freeBytes"] = bytes.ToString() }
                : null;

            if (string.Equals(s.InputPath, path, StringComparison.OrdinalIgnoreCase))
                return new(Level.Blocked, "PRE-P6-SAME-AS-INPUT", "Output folder is the same as the input folder.",
                    "Choose a separate output folder so inputs are never overwritten.");

            return new(Level.Ok, "PRE-P6-OK", $"Output folder '{path}' is writable.", Details: details);
        }
    }

    // ---- P7: .NET runtime (full) ----

    private sealed class P7DotNet : IPrerequisiteCheck
    {
        public string Id => "P7";

        public IReadOnlyCollection<string> JobTypes => [];

        public CheckResult Run(Settings s, JobContext job)
        {
            var version = Environment.Version;
            if (version.Major >= 8)
                return new(Level.Ok, "PRE-P7-OK", $".NET runtime {version} is present.");

            return new(Level.Blocked, "PRE-P7-VERSION",
                $".NET runtime {version} found; .NET 8 or newer is required.",
                "Install the .NET 8 SDK/runtime from https://dotnet.microsoft.com.");
        }
    }

    // ---- P8: WebView2 (stub; registry/API check in M2/M8) ----

    private sealed class P8WebView2 : IPrerequisiteCheck
    {
        public string Id => "P8";

        public IReadOnlyCollection<string> JobTypes => ["ui"];

        public CheckResult Run(Settings s, JobContext job)
        {
            // The CLI does not need WebView2; the UI host (M2) will check the registry.
            return new(Level.Ok, "PRE-P8-UNTESTED",
                "WebView2 runtime check is not implemented yet (UI arrives in M2).",
                "If preview UI fails to start, install the WebView2 Runtime from Microsoft.");
        }
    }

    // ---- P10: free disk space (full; 2 GB heuristic) ----

    private sealed class P10DiskSpace(IFileSystem fs) : IPrerequisiteCheck
    {
        public string Id => "P10";

        public IReadOnlyCollection<string> JobTypes => ["convert", "batch"];

        public CheckResult Run(Settings s, JobContext job)
        {
            var path = s.OutputPath;
            if (string.IsNullOrWhiteSpace(path) || !fs.DirectoryExists(path))
                return new(Level.Ok, "PRE-P10-SKIP", "No output folder configured yet; disk space checked at job time.");

            var free = fs.FreeSpaceBytes(path);
            if (free is not { } bytes)
                return new(Level.Warning, "PRE-P10-UNKNOWN", $"Could not query free space for '{path}'.");

            const long minBytes = 2L * 1024 * 1024 * 1024; // 2 GB
            return bytes < minBytes
                ? new(Level.Warning, "PRE-P10-LOW",
                    $"Only {bytes / (1024.0 * 1024 * 1024):F1} GB free on the output drive; conversions may fail mid-run.",
                    "Free up space or choose another output drive.")
                : new(Level.Ok, "PRE-P10-OK", $"{bytes / (1024.0 * 1024 * 1024):F1} GB free on the output drive.");
        }
    }

    // ---- P11: game running (stub; process check is real, game list is minimal) ----

    private sealed class P11GameRunning : IPrerequisiteCheck
    {
        private static readonly string[] GameProcesses = ["GTA5", "GTA5_Enhanced", "gta_sa"];

        public string Id => "P11";

        public IReadOnlyCollection<string> JobTypes => ["install"];

        public CheckResult Run(Settings s, JobContext job)
        {
            var running = GameProcesses.Where(p => Process.GetProcessesByName(p).Length > 0).ToArray();
            if (running.Length == 0)
                return new(Level.Ok, "PRE-P11-OK", "No game process is running.");

            return new(Level.Warning, "PRE-P11-RUNNING",
                $"Game process(es) running: {string.Join(", ", running)}.",
                "Close the game before installing or replacing files.");
        }
    }

    // ---- P12: mod loader layout (stub; real detection in M4/M6) ----

    private sealed class P12ModLoader(IFileSystem fs) : IPrerequisiteCheck
    {
        public string Id => "P12";

        public IReadOnlyCollection<string> JobTypes => ["install"];

        public CheckResult Run(Settings s, JobContext job)
        {
            var enhanced = s.EnhancedPath;
            if (string.IsNullOrWhiteSpace(enhanced) || !fs.DirectoryExists(enhanced))
                return new(Level.Warning, "PRE-P12-UNKNOWN", "Enhanced folder not configured; mod loader layout unknown.");

            var nve = fs.FileExists(Path.Combine(enhanced, "NVE.asi"));
            var onigiri = fs.FileExists(Path.Combine(enhanced, "onigiri.asi"));
            var dlcpacks = fs.DirectoryExists(Path.Combine(enhanced, "onigiri", "dlcpacks"));
            if (nve && onigiri && dlcpacks)
                return new(Level.Ok, "PRE-P12-OK",
                    "Enhanced is mod-ready via NVEnhanced + onigiri; addons go to onigiri\\dlcpacks\\<name>\\dlc.rpf.");

            var mods = fs.DirectoryExists(Path.Combine(enhanced, "mods"));
            if (mods)
                return new(Level.Ok, "PRE-P12-CLASSIC", "Classic mods\\ folder detected.");

            return new(Level.Warning, "PRE-P12-NONE",
                "No mod loader detected in the Enhanced folder.",
                "Install a loader (NVEnhanced + onigiri) or output loose files and copy manually.");
        }
    }
}
