using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Packaging;
using VehicleForge.Core.Prerequisites;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Validation;
using VehicleForge.Formats.Rw;
using VehicleForge.Formats.Rw.Dff;
using VehicleForge.Formats.Rw.Txd;
using VehicleForge.Preview;
using Texture = VehicleForge.Core.Ir.Texture;

namespace VehicleForge.App;

/// <summary>
/// Engine bridge between the web UI (WebView2 messages) and the converter core.
/// Mirrors the CLI's read pipeline: pick reader by extension, attach textures,
/// normalize, validate, export glb. No business logic in the web layer.
/// Conversion methods (M8): detection reuses the readers, Convert wraps the
/// existing CLI conversion services and streams progress as host events.
/// </summary>
public sealed partial class EngineBridge
{
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
        // The web layer sends camelCase; match it case-insensitively.
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Staged-model ids are unique per process (several bridge instances may
    /// stage models at once — the tests do).
    /// </summary>
    private static int _stagedCounter;
    private readonly Dictionary<int, string> _glbFiles = [];

    /// <summary>Virtual host name; the viewer fetches https://vfassets/models/{id}.glb.</summary>
    public const string ModelHostName = "vfassets";

    /// <summary>Folder mapped to the virtual host; staged glbs are written here.</summary>
    public static string StagedModelFolder => Path.Combine(Path.GetTempPath(), "vehicleforge-staged");

    /// <summary>Sub-folder the viewer fetches models from (matches the glb URL path).</summary>
    public static string StagedModelsSubFolder => "models";

    private static Doctor CreateDoctor() => new(new PrerequisiteChecks().All());

    public IReadOnlyList<CheckDto> RunDoctor()
    {
        var results = CreateDoctor().RunFor(new JobContext(JobContext.All));
        return [.. results.Select(ToDto)];
    }

    public Settings GetSettings() => Settings.Load();

    public Settings SaveSettings(SettingsPatch patch)
    {
        var s = Settings.Load();
        if (patch.CodeWalkerPath is not null) s.CodeWalkerPath = NullIfEmpty(patch.CodeWalkerPath);
        if (patch.LegacyPath is not null) s.LegacyPath = NullIfEmpty(patch.LegacyPath);
        if (patch.EnhancedPath is not null) s.EnhancedPath = NullIfEmpty(patch.EnhancedPath);
        if (patch.SaPath is not null) s.SaPath = NullIfEmpty(patch.SaPath);
        if (patch.InputPath is not null) s.InputPath = NullIfEmpty(patch.InputPath);
        if (patch.OutputPath is not null) s.OutputPath = NullIfEmpty(patch.OutputPath);
        if (patch.Glass is not null) s.Glass = patch.Glass;
        if (patch.Theme is not null) s.Theme = patch.Theme;
        s.Save();
        return s;
    }

    /// <summary>Auto-detect common locations and fill unset paths (never overwrite user choices).</summary>
    public Settings DetectDefaults()
    {
        var s = Settings.Load();
        s.SaPath ??= FindExisting([
            @"E:\Games\Grand Theft Auto San Andreas",
            @"C:\Program Files (x86)\Rockstar Games\GTA San Andreas"]);
        s.LegacyPath ??= FindExisting([
            @"D:\SteamLibrary\steamapps\common\Grand Theft Auto V",
            @"C:\Program Files\Rockstar Games\Grand Theft Auto V"]);
        s.EnhancedPath ??= FindExisting([
            @"D:\SteamLibrary\steamapps\common\Grand Theft Auto V Enhanced",
            @"C:\Program Files\Rockstar Games\Grand Theft Auto V Enhanced"]);
        s.OutputPath ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VehicleForge");
        return s;
    }

    private static string? FindExisting(IEnumerable<string> candidates) =>
        candidates.FirstOrDefault(Directory.Exists);

    /// <summary>Open a model file, convert it, and stage the glb for the viewer.</summary>
    public OpenResult OpenFile(string path)
    {
        var report = new Report();
        try
        {
            if (!File.Exists(path))
            {
                return new OpenResult(false, Error: $"File not found: {path}");
            }

            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not ".dff" and not ".yft")
            {
                return new OpenResult(false, Error: ext is ".txd" or ".ytd"
                    ? "This is a texture dictionary; open the model (.dff/.yft) file instead."
                    : $"Unsupported file type '{ext}'. Supported: .dff (SA), .yft (V Legacy).");
            }

            VehicleForge.Core.Ir.Vehicle vehicle;
            if (ext == ".yft")
            {
                vehicle = new VehicleForge.Formats.Rage.YftReader().Read(path, new ReadOptions(), report);
                AttachYtdTextures(vehicle, path, report);
            }
            else
            {
                vehicle = new DffReader().Read(path, new ReadOptions(), report);
                AttachTextures(vehicle, path, report);
            }

            AxisNormalize.Normalize(vehicle);
            IrValidator.Validate(vehicle, report);

            var id = Interlocked.Increment(ref _stagedCounter);
            var modelsDir = Path.Combine(StagedModelFolder, StagedModelsSubFolder);
            Directory.CreateDirectory(modelsDir);
            var glbPath = Path.Combine(modelsDir, $"{id}.glb");
            new GltfExporter().Export(vehicle, glbPath, report);
            _glbFiles[id] = glbPath;

            return new OpenResult(
                true,
                GlbUrl: $"https://{ModelHostName}/models/{id}.glb",
                FileName: Path.GetFileName(path),
                SourcePath: Path.GetFullPath(path),
                ReportWarnings: [.. report.Entries.Where(e => e.Severity != Severity.Info).Select(ToDto)]);
        }
        catch (Exception ex)
        {
            return new OpenResult(false, Error: $"Could not read '{Path.GetFileName(path)}': {ex.Message}");
        }
    }

    public void ClearStagedModels()
    {
        foreach (var file in _glbFiles.Values)
        {
            try
            {
                File.Delete(file);
            }
            catch
            {
                // temp cleanup is best-effort
            }
        }

        _glbFiles.Clear();
    }

    private static CheckDto ToDto(CheckResult r) =>
        new(r.Level.ToString(), r.Code, r.Message, r.FixHint);

    private static CheckDto ToDto(ReportEntry e) =>
        new(e.Severity.ToString(), e.Code, e.Message, null);

    private static void AttachTextures(Vehicle vehicle, string dffPath, Report report)
    {
        var txdPath = Path.ChangeExtension(dffPath, ".txd");
        var texturesLoaded = 0;

        // SA stock vehicles reference shared textures (vehiclegeneric256, the
        // light maps, grunge...) from models\generic\vehicle.txd; merge a copy
        // when it sits next to the DFF, like the CLI does.
        var dffDir = Path.GetDirectoryName(dffPath) ?? ".";
        var genericTxd = Path.Combine(dffDir, "vehicle.txd");

        var txd = new TxdReader();
        foreach (var path in new[] { txdPath, genericTxd })
        {
            if (!File.Exists(path))
            {
                continue;
            }

            var textures = txd.Read(path, report);
            foreach (var texture in textures)
            {
                vehicle.AddTexture(texture);
            }

            texturesLoaded += textures.Count;
            report.Info("VF-TXD-301", $"Loaded {textures.Count} textures from '{path}'.");
        }

        if (texturesLoaded == 0)
        {
            report.Warn("VF-PREV-002", $"No sibling .txd found; the model will be untextured.");
        }
    }

    /// <summary>V vehicles take textures from the sibling .ytd.</summary>
    private static void AttachYtdTextures(Vehicle vehicle, string yftPath, Report report)
    {
        var ytdPath = Path.ChangeExtension(yftPath, ".ytd");
        if (!File.Exists(ytdPath))
        {
            report.Warn("VF-PREV-003", $"No sibling .ytd found at '{ytdPath}'; the model will be untextured.");
            return;
        }

        var reader = new VehicleForge.Formats.Rage.YtdReader();
        reader.ReadInto(vehicle, ytdPath, report);
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public sealed record CheckDto(string Level, string Code, string Message, string? FixHint = null);

    public sealed record OpenResult(
        bool Ok,
        string? GlbUrl = null,
        string? FileName = null,
        string? Error = null,
        string? SourcePath = null,
        IReadOnlyList<CheckDto>? ReportWarnings = null);

    public sealed record SettingsPatch(
        string? CodeWalkerPath = null,
        string? LegacyPath = null,
        string? EnhancedPath = null,
        string? SaPath = null,
        string? InputPath = null,
        string? OutputPath = null,
        string? Glass = null,
        string? Theme = null);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
}
