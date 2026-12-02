#if RAGE_SUPPORT && RAGE_GEN9
using VehicleForge.Core.Ir;
using VehicleForge.Core.Packaging;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>Paths produced by an end-to-end addon conversion.</summary>
public sealed record AddonConversionResult(
    string ModelName,
    string PackName,
    string DlcRpfPath,
    string InstallTxtPath,
    IReadOnlyList<string> Metas,
    PackResult PackResult);

/// <summary>
/// End-to-end add-on pipeline (milestone task 5): SA .dff/.txd → V Legacy →
/// Enhanced → meta generation → onigiri dlc.rpf. The addon is a NEW vehicle
/// (spawnable by its own name); no stock vehicle is touched.
/// </summary>
public sealed class AddonConversionService
{
    private readonly SaToLegacyConversionService _saToLegacy = new();
    private readonly EnhancedConversionService _legacyToEnhanced = new();

    /// <summary>
    /// Converts <paramref name="dffPath"/> and packs an add-on for the onigiri
    /// loader. <paramref name="existingNames"/> feeds the name-uniqueness check
    /// (installed pack names + stock vehicle names).
    /// </summary>
    public AddonConversionResult Convert(
        string dffPath,
        string outDir,
        string modelName,
        string packName,
        string? profile,
        string? overridesPath,
        string? templateYft,
        string? saHandlingCfg,
        bool install,
        Report report,
        string? saCarColsPath = null,
        bool verbose = false,
        AddonOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(dffPath);
        ArgumentNullException.ThrowIfNull(outDir);
        ArgumentNullException.ThrowIfNull(modelName);
        ArgumentNullException.ThrowIfNull(report);

        // Task 1: name rules before anything is written. The pack's own name is
        // excluded from the "existing" set: rebuilding an installed pack
        // (overwriting it) is a normal flow, not a collision.
        var settings = VehicleForge.Core.Settings.Load();
        var enhanced = settings.EnhancedPath;
        var existing = CollectExistingNames(enhanced)
            .Where(n => !string.Equals(n, packName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (!ModelNameRules.ValidateAndReport(modelName, report, existing))
        {
            throw new InvalidDataException(
                $"The model name '{modelName}' failed validation; nothing was written.");
        }

        if (!ModelNameRules.ValidateAndReport(packName, report, existing))
        {
            throw new InvalidDataException(
                $"The pack name '{packName}' failed validation; nothing was written.");
        }

        if (string.IsNullOrWhiteSpace(templateYft))
        {
            templateYft = FindDefaultTemplate();
        }

        // 1. SA -> V Legacy.
        var legacy = _saToLegacy.Convert(dffPath, outDir, templateYft!, profile, overridesPath, report, modelName, verbose);
        report.Info("VF-ADN-100", $"SA -> Legacy conversion complete for '{modelName}' (template {templateYft}).", dffPath);

        // 2. Legacy -> Enhanced.
        var enhancedResult = _legacyToEnhanced.Convert(legacy.YftPath, outDir, report, verbose);
        if (!enhancedResult.Comparison.IsClean)
        {
            throw new InvalidDataException(
                $"The Legacy -> Enhanced conversion reported {enhancedResult.Comparison.FailCount} structural failures; the pack was not built.");
        }

        report.Info("VF-ADN-101",
            $"Legacy -> Enhanced conversion complete: {enhancedResult.Comparison.PassCount} structural checks passed.",
            enhancedResult.YftPath);

        // 3. Metas: read the SA vehicle, its handling entry, generate from templates.
        //    Handling source is user-selected (M8 flow): Stock = the game-proven
        //    route (D42: the template's stock handling id, empty handling.meta);
        //    Sa = convert the SA vehicle's own handling.cfg entry (opt-in because
        //    a custom handling entry is a new game-side code path).
        options ??= new AddonOptions();
        var vehicle = new Vehicle { Name = modelName };
        var useSaHandling = options.HandlingMode == AddonHandlingMode.Sa;
        SaHandlingEntry? saHandling = null;
        if (useSaHandling)
        {
            // No explicit handling.cfg: try the configured SA install's default.
            saHandlingCfg ??= Path.Combine(
                settings.SaPath ?? string.Empty, "data", "handling.cfg");
            if (File.Exists(saHandlingCfg))
            {
                saHandling = SaHandlingParser.Find(saHandlingCfg!, Path.GetFileNameWithoutExtension(dffPath), report);
                if (saHandling is null)
                {
                    report.Warn("VF-HND-303",
                        $"No SA handling entry for '{Path.GetFileNameWithoutExtension(dffPath)}' in '{saHandlingCfg}'; " +
                        "the add-on keeps the stock handling of the template vehicle.");
                }
            }
            else
            {
                report.Warn("VF-HND-304",
                    $"handling.cfg not found at '{saHandlingCfg}'; the add-on keeps the stock handling of the template vehicle.",
                    "Set the San Andreas path in Settings to convert the vehicle's own handling.");
            }
        }

        var stockHandlingId = Path.GetFileNameWithoutExtension(templateYft!);
        var stockMakeName = stockHandlingId;

        // M7 task 7 (paint finishing): SA carcols colours, opt-in via --carcols
        // (the SA install's data\carcols.dat). Fallback: the template's proven
        // colour items stay.
        var saColours = saCarColsPath is { Length: > 0 }
            ? SaCarColsParser.Find(saCarColsPath, Path.GetFileNameWithoutExtension(dffPath), report)
            : null;

        var generator = new VehicleMetaGenerator();
        var metas = generator.Generate(
            vehicle, modelName, saHandling, profile ?? "car-2door", report,
            stockHandlingId: saHandling is null ? stockHandlingId : null,
            stockMakeName: saHandling is null ? stockMakeName : null,
            saColours: saColours,
            options: options);

        if (!MetaValidator.Validate(metas, modelName, report,
            stockHandlingIds: saHandling is null ? new[] { stockHandlingId } : Array.Empty<string>()))
        {
            var errors = string.Join("; ", report.Entries
                .Where(e => e.Severity == Severity.Error)
                .Select(e => $"{e.Code}: {e.Message}"));
            throw new InvalidDataException($"The generated metas failed validation: {errors}");
        }

        // 4. Pack: Enhanced yft (+ ytd + _hi when present) into the dlc.rpf.
        var metaBytes = metas.ToDictionary(
            kv => kv.Key,
            kv => System.Text.Encoding.UTF8.GetBytes(kv.Value),
            StringComparer.OrdinalIgnoreCase);
        var contentXml = System.Text.Encoding.UTF8.GetBytes(AddonTemplate.BuildContentXml(packName, metaBytes.Keys));
        var setup2Xml = System.Text.Encoding.UTF8.GetBytes(AddonTemplate.BuildSetup2Xml(packName));

        var vehicleFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            [modelName + ".yft"] = File.ReadAllBytes(enhancedResult.YftPath),
        };

        if (enhancedResult.YtdPath is not null && File.Exists(enhancedResult.YtdPath))
        {
            vehicleFiles[modelName + ".ytd"] = File.ReadAllBytes(enhancedResult.YtdPath);
        }

        var packer = new EnhancedAddonPacker(metaBytes, contentXml, setup2Xml);
        var dlcPath = Path.Combine(outDir, packName, "dlc.rpf");
        var packResult = packer.Pack(dlcPath, packName, modelName, vehicleFiles, report);

        // 5. INSTALL.txt (task 6) with the exact paths for the configured install.
        var enhancedPath = enhanced ?? "<GTA V Enhanced install folder>";
        var installTxt = InstallGuide.Build(packName, modelName, enhancedPath, packResult.Contents);
        var installTxtPath = Path.Combine(outDir, packName, "INSTALL.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(installTxtPath)!);
        File.WriteAllText(installTxtPath, installTxt);

        // 6. Optional registration (D20: packs need dlclist.xml registration).
        if (install && enhanced is { Length: > 0 })
        {
            var list = Path.Combine(enhanced, "onigiri", "common", "data", "dlclist.xml");
            EnhancedAddonPacker.RegisterInDlcList(list, packName, report);
        }

        report.Info("VF-ADN-102",
            $"Add-on '{packName}' built for model '{modelName}': dlc.rpf + metas + INSTALL.txt.",
            dlcPath);

        return new AddonConversionResult(modelName, packName, dlcPath, installTxtPath, metas.Keys.ToList(), packResult);
    }

    /// <summary>
    /// Existing names to stay unique against: installed pack folders under
    /// onigiri\dlcpacks (when configured). Stock vehicle names are not enumerated
    /// (no list on disk); the prefix convention 'vf_' keeps clear of them.
    /// </summary>
    private static List<string> CollectExistingNames(string? enhancedPath)
    {
        var names = new List<string>();
        if (string.IsNullOrWhiteSpace(enhancedPath))
        {
            return names;
        }

        var packs = Path.Combine(enhancedPath, "onigiri", "dlcpacks");
        if (Directory.Exists(packs))
        {
            names.AddRange(Directory.GetDirectories(packs).Select(d => Path.GetFileName(d)));
        }

        return names;
    }

    private static string? FindDefaultTemplate()
    {
        var candidates = new[]
        {
            Path.Combine("spikes", "out", "sultan.yft"),
            Path.Combine(Directory.GetCurrentDirectory(), "sultan.yft"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }
}
#else
using VehicleForge.Core.Packaging;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

public sealed record AddonConversionResult(
    string ModelName,
    string PackName,
    string DlcRpfPath,
    string InstallTxtPath,
    IReadOnlyList<string> Metas,
    PackResult PackResult);

public sealed class AddonConversionService
{
    public AddonConversionResult Convert(
        string dffPath, string outDir, string modelName, string packName, string? profile,
        string? overridesPath, string? templateYft, string? saHandlingCfg, bool install,
        Report report, bool verbose = false)
    {
        report.Error("VF-RAGE-250", "This build has no Gen9-capable CodeWalker reference (addon conversion is unavailable).");
        throw new NotSupportedException("Add-on conversion requires the local CodeWalker.Core reference with Gen9 support.");
    }
}
#endif
