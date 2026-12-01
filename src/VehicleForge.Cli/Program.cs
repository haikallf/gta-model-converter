using System.CommandLine;
using System.Text;
using System.Text.Json;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Prerequisites;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Validation;
using VehicleForge.Formats.Rw;
using VehicleForge.Formats.Rw.Dff;
using VehicleForge.Formats.Rw.Col;
using VehicleForge.Formats.Rw.Txd;
using VehicleForge.Formats.Rage;
using VehicleForge.Core.Packaging;
using VehicleForge.Preview;

namespace VehicleForge.Cli;

public static class Program
{
    public static int Main(string[] args)
    {
        Formats.Rage.DoctorBridge.Register();
        var root = new RootCommand("vehicleforge - GTA vehicle asset converter");

        var verboseOption = new Option<bool>("--verbose", "Show verbose output");

        // inspect
        var inspectCommand = new Command("inspect", "Read a model file and print an IR summary");
        var inspectFileArg = new Argument<string>("file", "Path to a .dff/.txd file");
        var jsonOption = new Option<bool>("--json", "Output the full IR JSON dump");
        var reportOption = new Option<string?>("--report", "Write the report JSON to this path");
        var texDirOption = new Option<string?>("--texdir", "Dump every loaded texture as a PNG into this folder");
        inspectCommand.AddArgument(inspectFileArg);
        inspectCommand.AddOption(jsonOption);
        inspectCommand.AddOption(reportOption);
        inspectCommand.AddOption(texDirOption);
        inspectCommand.AddOption(verboseOption);
        inspectCommand.SetHandler((file, json, reportPath, texDir, verbose) =>
            RunInspect(file, json, reportPath, verbose, texDir), inspectFileArg, jsonOption, reportOption, texDirOption, verboseOption);

        // preview
        var previewCommand = new Command("preview", "Read a model file and export a .glb preview");
        var previewFileArg = new Argument<string>("file", "Path to a .dff file");
        var outOption = new Option<string>("--out", "Output .glb path");
        var txdOption = new Option<string?>("--txd", "Path to the .txd texture dictionary (default: sibling file)");
        previewCommand.AddArgument(previewFileArg);
        previewCommand.AddOption(outOption);
        previewCommand.AddOption(txdOption);
        previewCommand.AddOption(reportOption);
        previewCommand.AddOption(verboseOption);
        previewCommand.SetHandler((file, outPath, txdPath, reportPath, verbose) =>
            RunPreview(file, outPath, txdPath, reportPath, verbose),
            previewFileArg, outOption, txdOption, reportOption, verboseOption);

        // doctor
        var doctorCommand = new Command("doctor", "Run prerequisite checks");
        var jobOption = new Option<string?>("--job", "Job type to check for (inspect, preview, convert, all)");
        var doctorJsonOption = new Option<bool>("--json", "Output results as JSON");
        doctorCommand.AddOption(jobOption);
        doctorCommand.AddOption(doctorJsonOption);
        doctorCommand.SetHandler((job, json) => RunDoctor(job, json), jobOption, doctorJsonOption);

        // config
        var configCommand = new Command("config", "Show or change settings");
        var showCommand = new Command("show", "Show current settings");
        showCommand.SetHandler(RunConfigShow);
        var setCommand = new Command("set", "Set a settings value");
        var keyArg = new Argument<string>("key", "Setting key (sa, legacy, enhanced, codewalker, input, output)");
        var valueArg = new Argument<string>("value", "Setting value (usually a path)");
        setCommand.AddArgument(keyArg);
        setCommand.AddArgument(valueArg);
        setCommand.SetHandler((key, value) => RunConfigSet(key, value), keyArg, valueArg);
        configCommand.AddCommand(showCommand);
        configCommand.AddCommand(setCommand);

        // roundtrip
        var roundtripCommand = new Command("roundtrip", "Read a .yft/.ytd, write it back out, and re-read to verify equality");
        var roundtripFileArg = new Argument<string>("file", "Path to a .yft file");
        var roundtripOutOption = new Option<string>("--out", "Output directory (default: <file>.roundtrip)");
        roundtripCommand.AddArgument(roundtripFileArg);
        roundtripCommand.AddOption(roundtripOutOption);
        roundtripCommand.AddOption(reportOption);
        roundtripCommand.AddOption(verboseOption);
        roundtripCommand.SetHandler((file, outDir, reportPath, verbose) =>
            RunRoundtrip(file, outDir, reportPath, verbose), roundtripFileArg, roundtripOutOption, reportOption, verboseOption);

        // convert (Legacy -> Enhanced, or SA -> Legacy)
        var convertCommand = new Command("convert", "Convert a vehicle: SA .dff to V Legacy, or Legacy .yft to Enhanced (Gen9)");
        var convertFileArg = new Argument<string>("file", "Path to a Legacy .yft file or an SA .dff file");
        var convertToOption = new Option<string>("--to", "Target format (legacy, enhanced)");
        var convertModeOption = new Option<string>("--mode", "Output mode (replace, addon)");
        var convertTargetOption = new Option<string?>("--target", "Stock vehicle name to replace (replace mode; also the structural template for SA -> Legacy)");
        var convertOutOption = new Option<string>("--out", "Output directory");
        var convertProfileOption = new Option<string?>("--profile", "Vehicle profile (car-2door, car-4door; SA -> Legacy only)");
        var convertOverridesOption = new Option<string?>("--overrides", "Per-model frame overrides JSON (SA -> Legacy only)");
        var convertNameOption = new Option<string?>("--name", "Output file name (SA -> Legacy only); addon mode: the model name");
        var convertRpfOption = new Option<bool>("--rpf", "Addon mode: build the dlc.rpf (on by default; off writes a loose pack folder)");
        var convertHandlingOption = new Option<string?>("--handling", "Addon mode: path to the SA handling.cfg; converts the SA handling into handling.meta (default: reuse the stock handling of the template vehicle)");
        var convertCarcolsOption = new Option<string?>("--carcols", "Addon mode: path to the SA carcols.dat; converts the SA colour pairs into carvariations.meta (default: the template's colour items)");
        var convertInstallOption = new Option<bool>("--install", "Addon mode: also register the pack in the loader's dlclist.xml (the copy step stays manual)");
        convertCommand.AddArgument(convertFileArg);
        convertCommand.AddOption(convertToOption);
        convertCommand.AddOption(convertModeOption);
        convertCommand.AddOption(convertTargetOption);
        convertCommand.AddOption(convertOutOption);
        convertCommand.AddOption(convertProfileOption);
        convertCommand.AddOption(convertOverridesOption);
        convertCommand.AddOption(convertNameOption);
        convertCommand.AddOption(convertRpfOption);
        convertCommand.AddOption(convertHandlingOption);
        convertCommand.AddOption(convertCarcolsOption);
        convertCommand.AddOption(convertInstallOption);
        convertCommand.AddOption(reportOption);
        convertCommand.AddOption(verboseOption);
        convertCommand.SetHandler(ctx =>
        {
            var p = ctx.ParseResult;
            var file = p.GetValueForArgument(convertFileArg)!;
            var to = p.GetValueForOption(convertToOption) ?? "enhanced";
            var mode = p.GetValueForOption(convertModeOption) ?? "replace";
            var target = p.GetValueForOption(convertTargetOption);
            var outDir = p.GetValueForOption(convertOutOption) ?? string.Empty;
            var profile = p.GetValueForOption(convertProfileOption);
            var overrides = p.GetValueForOption(convertOverridesOption);
            var name = p.GetValueForOption(convertNameOption);
            var rpf = p.GetValueForOption(convertRpfOption);
            var handling = p.GetValueForOption(convertHandlingOption);
            var carcols = p.GetValueForOption(convertCarcolsOption);
            var install = p.GetValueForOption(convertInstallOption);
            var reportPath = p.GetValueForOption(reportOption);
            var verbose = p.GetValueForOption(verboseOption);
            ctx.ExitCode = RunConvert(file, to, mode, target, outDir, profile, overrides, name, reportPath, verbose, rpf, handling, install, carcols);
        });

        // pack (build an Enhanced add-on for the onigiri loader)
        var packCommand = new Command("pack", "Pack converted Enhanced vehicle files as an add-on for the Enhanced (onigiri) loader");
        var packYftArg = new Argument<string>("yft", "Path to the converted (Enhanced) .yft file");
        var packOutOption = new Option<string>("--out", "Output folder for the dlc.rpf (default: <out>/<name>)");
        var packNameOption = new Option<string>("--name", "Add-on name (default: the file name)");
        var packModelOption = new Option<string?>("--model", "Model name inside the pack (default: the file name)");
        var packMetaOption = new Option<string?>("--meta", "Folder with the meta templates (content.xml, setup2.xml, *.meta)");
        var packRegisterOption = new Option<bool>("--register", "Register the pack in the loader's dlclist.xml");
        packCommand.AddArgument(packYftArg);
        packCommand.AddOption(packOutOption);
        packCommand.AddOption(packNameOption);
        packCommand.AddOption(packModelOption);
        packCommand.AddOption(packMetaOption);
        packCommand.AddOption(packRegisterOption);
        packCommand.AddOption(reportOption);
        packCommand.AddOption(verboseOption);
        packCommand.SetHandler((yft, outDir, name, model, metaDir, register, reportPath, verbose) =>
            RunPack(yft, outDir, name, model, metaDir, register, reportPath, verbose),
            packYftArg, packOutOption, packNameOption, packModelOption, packMetaOption, packRegisterOption, reportOption, verboseOption);

        // register (add an installed pack to the loader's dlclist.xml)
        var registerCommand = new Command("register", "Register an installed add-on pack in the Enhanced loader's dlclist.xml");
        var registerNameArg = new Argument<string>("pack", "Pack folder name under onigiri\\dlcpacks");
        registerCommand.AddArgument(registerNameArg);
        registerCommand.AddOption(reportOption);
        registerCommand.AddOption(verboseOption);
        registerCommand.SetHandler((pack, reportPath, verbose) =>
            RunRegister(pack, reportPath, verbose), registerNameArg, reportOption, verboseOption);

        root.AddCommand(inspectCommand);
        root.AddCommand(previewCommand);
        root.AddCommand(roundtripCommand);
        root.AddCommand(convertCommand);
        root.AddCommand(packCommand);
        root.AddCommand(registerCommand);
        root.AddCommand(doctorCommand);
        root.AddCommand(configCommand);

        return root.Invoke(args);
    }

    private static int RunInspect(string file, bool json, string? reportPath, bool verbose, string? texDir = null)
    {
        var report = new Report();
        try
        {
            var vehicle = ReadVehicle(file, report, verbose);

            if (json)
            {
                Console.Out.WriteLine(IrJson.Dump(vehicle));
            }
            else
            {
                PrintSummary(vehicle);
            }

            // --texdir: dump every loaded texture as a PNG (debugging aid).
            if (texDir is not null)
            {
                Directory.CreateDirectory(texDir);
                foreach (var texture in vehicle.Textures)
                {
                    var png = Preview.PngEncoder.EncodeRgba(texture.Width, texture.Height, texture.Pixels);
                    var safeName = string.Concat(texture.Name.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_'));
                    var path = Path.Combine(texDir, safeName + ".png");
                    File.WriteAllBytes(path, png);
                    Console.Out.WriteLine($"texture: {path}");
                }
            }

            WriteReport(reportPath, report);
            return report.HasErrors ? 2 : 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            if (verbose)
            {
                Console.Error.WriteLine(ex);
            }

            return 1;
        }
    }

    private static int RunPreview(string file, string outPath, string? txdPath, string? reportPath, bool verbose)
    {
        var report = new Report();
        try
        {
            var vehicle = ReadVehicle(file, report, verbose);

            // ReadVehicle already attached the textures; honour an explicit --txd
            // by replacing them.
            if (txdPath is not null)
            {
                AttachTextures(vehicle, txdPath, report, verbose);
            }

            AxisNormalize.Normalize(vehicle);
            IrValidator.Validate(vehicle, report);

            if (string.IsNullOrEmpty(outPath))
            {
                outPath = Path.ChangeExtension(file, ".glb");
            }

            var exporter = new GltfExporter();
            exporter.Export(vehicle, outPath, report);

            Console.Out.WriteLine($"exported: {outPath}");
            WriteReport(reportPath, report);
            return report.HasErrors ? 2 : 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            if (verbose)
            {
                Console.Error.WriteLine(ex);
            }

            return 1;
        }
    }

    private static Vehicle ReadVehicle(string file, Report report, bool verbose)
    {
        if (!File.Exists(file))
        {
            throw new FileNotFoundException($"Input file not found: '{file}'");
        }

        if (file.EndsWith(".dff", StringComparison.OrdinalIgnoreCase))
        {
            var reader = new DffReader();
            var vehicle = reader.Read(file, new ReadOptions { Verbose = verbose }, report);

            // Textures are attached before validation: a material that references a
            // texture from the shared vehicle.txd would otherwise be reported as
            // missing (VF-IR-120 false positive).
            AttachTextures(vehicle, null, report, verbose);
            IrValidator.Validate(vehicle, report);
            return vehicle;
        }

        if (file.EndsWith(".yft", StringComparison.OrdinalIgnoreCase))
        {
            var reader = new YftReader();
            var vehicle = reader.Read(file, new ReadOptions { Verbose = verbose }, report);
            AttachYtdTextures(vehicle, file, report);
            IrValidator.Validate(vehicle, report);
            return vehicle;
        }

        throw new NotSupportedException(
            $"'inspect' supports .dff and .yft files; got '{Path.GetExtension(file)}'");
    }

    /// <summary>V vehicles take textures from the sibling .ytd (same stem, plus _hi).</summary>
    private static void AttachYtdTextures(Vehicle vehicle, string yftPath, Report report)
    {
        var ytdPath = Path.ChangeExtension(yftPath, ".ytd");
        var loaded = 0;

        foreach (var path in new[] { ytdPath })
        {
            if (!File.Exists(path))
            {
                continue;
            }

            var reader = new YtdReader();
            reader.ReadInto(vehicle, path, report);
            loaded++;
        }

        if (loaded == 0)
        {
            report.Warn("VF-YTD-300", $"Texture dictionary not found at '{ytdPath}'; preview will have no textures.");
        }
    }

    private static void AttachTextures(Vehicle vehicle, string? txdPath, Report report, bool verbose)
    {
        var dffPath = vehicle.Source?.File ?? string.Empty;
        txdPath ??= Path.ChangeExtension(dffPath, ".txd");
        var texturesLoaded = 0;

        // SA stock vehicles reference shared textures (vehiclegeneric256 etc.) from
        // models\generic\vehicle.txd; merge it when a copy sits next to the DFF.
        var genericTxd = Path.Combine(
            string.IsNullOrEmpty(dffPath) ? "." : Path.GetDirectoryName(dffPath) ?? ".",
            "vehicle.txd");

        var txd = new TxdReader();
        foreach (var path in new[] { txdPath, genericTxd })
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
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
            report.Warn("VF-TXD-300", $"Texture dictionary not found at '{txdPath}'; preview will have no textures.");
        }
    }

    private static int RunPack(
        string yftPath, string? outDir, string? packName, string? modelName,
        string? metaDir, bool register, string? reportPath, bool verbose)
    {
        var report = new Report();
        try
        {
            if (!File.Exists(yftPath))
            {
                throw new FileNotFoundException($"Input file not found: '{yftPath}'");
            }

            if (!yftPath.EndsWith(".yft", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("error: pack takes a .yft file (already converted to Enhanced).");
                return 1;
            }

            packName ??= Path.GetFileNameWithoutExtension(yftPath);
            modelName ??= packName;
            outDir ??= Path.Combine(Directory.GetCurrentDirectory(), packName);

            // The meta templates: content.xml, setup2.xml and the common\data metas.
            var metas = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            byte[]? contentXml = null;
            byte[]? setup2Xml = null;

            if (metaDir is not null && Directory.Exists(metaDir))
            {
                foreach (var file in Directory.GetFiles(metaDir))
                {
                    var name = Path.GetFileName(file);
                    switch (name.ToLowerInvariant())
                    {
                        case "content.xml":
                            contentXml = File.ReadAllBytes(file);
                            break;
                        case "setup2.xml":
                            setup2Xml = File.ReadAllBytes(file);
                            break;
                        default:
                            metas[name] = File.ReadAllBytes(file);
                            break;
                    }
                }
            }
            else
            {
                report.Warn("VF-PKG-120",
                    "No meta templates were given (--meta <folder>); content.xml and setup2.xml are generated, " +
                    "but vehicles.meta and handling.meta must be supplied or the game will not spawn the vehicle.");
            }

            // content.xml / setup2.xml are generated for the pack name when they
            // were not supplied as templates.
            contentXml ??= Encoding.UTF8.GetBytes(AddonTemplate.BuildContentXml(packName, metas.Keys));
            setup2Xml ??= Encoding.UTF8.GetBytes(AddonTemplate.BuildSetup2Xml(packName));

            var vehicleFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [modelName + ".yft"] = File.ReadAllBytes(yftPath),
            };

            var ytdPath = Path.ChangeExtension(yftPath, ".ytd");
            if (File.Exists(ytdPath))
            {
                vehicleFiles[modelName + ".ytd"] = File.ReadAllBytes(ytdPath);
            }

            // The high-detail model: <file>_hi.yft next to the base file (the game loads
            // it automatically when the vehicle is close). Convert it along when present.
            var hiPath = Path.Combine(
                Path.GetDirectoryName(yftPath) ?? ".",
                Path.GetFileNameWithoutExtension(yftPath) + "_hi.yft");
            if (File.Exists(hiPath))
            {
                vehicleFiles[modelName + "_hi.yft"] = File.ReadAllBytes(hiPath);
            }

            var hiYtdPath = Path.Combine(
                Path.GetDirectoryName(yftPath) ?? ".",
                Path.GetFileNameWithoutExtension(yftPath) + "_hi.ytd");
            if (File.Exists(hiYtdPath))
            {
                vehicleFiles[modelName + "_hi.ytd"] = File.ReadAllBytes(hiYtdPath);
            }

            var packer = new EnhancedAddonPacker(metas, contentXml, setup2Xml);
            var dlcPath = Path.Combine(outDir, packName, "dlc.rpf");
            var result = packer.Pack(dlcPath, packName, modelName, vehicleFiles, report);

            Console.Out.WriteLine($"packed:   {result.DlcRpfPath}");
            foreach (var entry in result.Contents)
            {
                Console.Out.WriteLine($"  {entry}");
            }

            if (register)
            {
                var settings = Settings.Load();
                var enhanced = settings.EnhancedPath;
                if (string.IsNullOrWhiteSpace(enhanced))
                {
                    Console.Error.WriteLine("note: no Enhanced install configured; register the pack by hand in onigiri\\common\\data\\dlclist.xml");
                }
                else
                {
                    var list = Path.Combine(enhanced, "onigiri", "common", "data", "dlclist.xml");
                    var updated = EnhancedAddonPacker.RegisterInDlcList(list, packName, report);
                    Console.Out.WriteLine(updated
                        ? $"register: added to '{list}'"
                        : "register: NOT changed - see the report (already registered, or the list could not be edited)");
                }
            }

            WriteReport(reportPath, report);
            return report.HasErrors ? 2 : 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            if (verbose)
            {
                Console.Error.WriteLine(ex);
            }

            return 1;
        }
    }

    private static int RunRegister(string packName, string? reportPath, bool verbose)
    {
        var report = new Report();
        try
        {
            var settings = Settings.Load();
            var enhanced = settings.EnhancedPath;
            if (string.IsNullOrWhiteSpace(enhanced))
            {
                Console.Error.WriteLine("error: no Enhanced install configured (`vehicleforge config set enhanced <path>`).");
                return 1;
            }

            var packsRoot = Path.Combine(enhanced, "onigiri", "dlcpacks");
            if (!Directory.Exists(Path.Combine(packsRoot, packName)))
            {
                Console.Error.WriteLine($"error: '{Path.Combine(packsRoot, packName)}' does not exist; copy the pack folder there first.");
                return 1;
            }

            var list = Path.Combine(enhanced, "onigiri", "common", "data", "dlclist.xml");
            var updated = EnhancedAddonPacker.RegisterInDlcList(list, packName, report);
            Console.Out.WriteLine(updated
                ? $"register: added to '{list}'"
                : $"register: NOT changed - see the report (already registered, or the list could not be edited)");
            WriteReport(reportPath, report);
            return updated && !report.HasErrors ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            if (verbose)
            {
                Console.Error.WriteLine(ex);
            }

            return 1;
        }
    }

    /// <summary>Addon mode: SA .dff -> Enhanced dlc.rpf add-on pack + metas + INSTALL.txt.</summary>
    private static int RunConvertAddon(
        string file, string outDir, string? target, string? profile, string? overrides,
        string? modelName, string? reportPath, bool verbose, bool rpf,
        string? handlingCfg, bool install, string? carcolsPath, Report report)
    {
        if (!file.EndsWith(".dff", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("error: addon mode converts an SA .dff file.");
            return 1;
        }

        modelName ??= Path.GetFileNameWithoutExtension(file);

        // The model name must be a NEW name: a converted stock vehicle's own
        // name (banshee etc.) would collide with the game's vehicle.
        if (modelName.Equals(Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine(
                $"error: addon mode needs a NEW model name (--name); '{modelName}' is the source name.");
            return 1;
        }

        // Pack name: 'vf_' prefix unless the model name already carries it.
        var packName = modelName.StartsWith("vf_", StringComparison.OrdinalIgnoreCase)
            ? modelName
            : "vf_" + modelName;

        // The stock handling route is the default (game-proven): the add-on
        // reuses the template vehicle's handling. --handling opts into the SA
        // handling.cfg conversion (a new game-side code path).
        if (handlingCfg is { Length: > 0 } && !File.Exists(handlingCfg))
        {
            Console.Error.WriteLine($"error: the SA handling.cfg '{handlingCfg}' does not exist.");
            return 1;
        }

        if (carcolsPath is { Length: > 0 } && !File.Exists(carcolsPath))
        {
            Console.Error.WriteLine($"error: the SA carcols.dat '{carcolsPath}' does not exist.");
            return 1;
        }

        var templateYft = target is { Length: > 0 } ? FindTemplateYft(target) : FindTemplateYft("sultan");
        if (templateYft is null)
        {
            Console.Error.WriteLine("error: the structural template YFT (sultan.yft) was not found; pass --target.");
            return 1;
        }

        var service = new AddonConversionService();
        var result = service.Convert(
            file, outDir, modelName, packName, profile, overrides, templateYft, handlingCfg,
            install, report, carcolsPath, verbose);

        Console.Out.WriteLine($"model:     {result.ModelName} (spawn by this name)");
        Console.Out.WriteLine($"pack:      {result.DlcRpfPath}");
        Console.Out.WriteLine($"install:   {result.InstallTxtPath}");
        Console.Out.WriteLine("metas:     " + string.Join(", ", result.Metas));
        Console.Out.WriteLine("next:      copy the pack folder into onigiri\\dlcpacks and register it (see INSTALL.txt)");

        foreach (var entry in report.Entries.Where(e => e.Severity == Core.Reporting.Severity.Warning))
        {
            Console.Out.WriteLine($"  warn {entry.Code}: {entry.Message}");
        }

        WriteReport(reportPath, report);
        return report.HasErrors ? 2 : 0;
    }

    private static int RunConvertSaToLegacy(
        string file, string outDir, string? target, string? profile, string? overrides,
        string? outputName, string? reportPath, bool verbose, Report report)
    {
        // The structural template: --target names the stock V vehicle whose .yft
        // is the skeleton/physics template (default: sultan, from the M0 spikes).
        var templateName = string.IsNullOrWhiteSpace(target) ? "sultan" : target;
        var templatePath = FindTemplateYft(templateName);
        if (templatePath is null)
        {
            Console.Error.WriteLine(
                $"error: template YFT '{templateName}.yft' not found. Place it in spikes\\out or pass --target with a full path.");
            return 1;
        }

        var service = new SaToLegacyConversionService();
        var result = service.Convert(file, outDir, templatePath, profile, overrides, report, outputName, verbose);

        Console.Out.WriteLine($"converted: {result.YftPath}");
        if (result.YtdPath is not null)
        {
            Console.Out.WriteLine($"converted: {result.YtdPath}");
        }

        Console.Out.WriteLine($"template:  {templatePath}");
        Console.Out.WriteLine($"bones:     {result.BoneCount}, triangles: {result.TriangleCount}, textures: {result.TextureCount}");
        Console.Out.WriteLine($"pipeline:  {string.Join(" -> ", result.TransformLog)}");

        foreach (var entry in report.Entries.Where(e => e.Severity == Core.Reporting.Severity.Warning))
        {
            Console.Out.WriteLine($"  warn {entry.Code}: {entry.Message}");
        }

        WriteReport(reportPath, report);
        return report.HasErrors ? 2 : 0;
    }

    /// <summary>M7 task 1: SA .dff → V Legacy → Enhanced, one command.</summary>
    private static int RunConvertSaToEnhanced(
        string file, string outDir, string? target, string? profile, string? overrides,
        string? outputName, string? reportPath, bool verbose, Report report)
    {
        var templateName = string.IsNullOrWhiteSpace(target) ? "sultan" : target;
        var templatePath = FindTemplateYft(templateName);
        if (templatePath is null)
        {
            Console.Error.WriteLine(
                $"error: template YFT '{templateName}.yft' not found. Place it in spikes\\out or pass --target with a full path.");
            return 1;
        }

        var service = new VehicleForge.Formats.Rage.SaToEnhancedConversionService();
        var result = service.Convert(file, outDir, templatePath, profile, overrides, report, outputName, verbose);

        Console.Out.WriteLine($"converted: {result.YftPath}");
        if (result.YtdPath is not null)
        {
            Console.Out.WriteLine($"converted: {result.YtdPath}");
        }

        Console.Out.WriteLine($"template:  {templatePath}");
        Console.Out.WriteLine($"pipeline:  {string.Join(" -> ", result.PipelineLog)}");
        Console.Out.WriteLine($"compare:   {result.Comparison.PassCount} checks passed, {result.Comparison.FailCount} failed");
        foreach (var failure in result.Comparison.Failures)
        {
            Console.Out.WriteLine($"  FAIL {failure}");
        }

        Console.Out.WriteLine("enhanced input checks:");
        foreach (var check in result.EnhancedChecks)
        {
            Console.Out.WriteLine($"  {check}");
        }

        foreach (var entry in report.Entries.Where(e => e.Severity == Core.Reporting.Severity.Warning))
        {
            Console.Out.WriteLine($"  warn {entry.Code}: {entry.Message}");
        }

        WriteReport(reportPath, report);
        return result.Comparison.IsClean && !report.HasErrors ? 0 : 2;
    }

    /// <summary>Finds a template .yft: a full path, else stock spikes files.</summary>
    private static string? FindTemplateYft(string target)    {
        if (File.Exists(target))
        {
            return target;
        }

        if (target.EndsWith(".yft", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var candidates = new[]
        {
            Path.Combine("spikes", "out", target + ".yft"),
            Path.Combine(Directory.GetCurrentDirectory(), target + ".yft"),
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static int RunConvert(
        string file, string to, string mode, string? target, string outDir, string? profile,
        string? overrides, string? outputName, string? reportPath, bool verbose,
        bool rpf = true, string? handlingCfg = null, bool install = false, string? carcolsPath = null)
    {
        var report = new Report();
        try
        {
            if (!File.Exists(file))
            {
                throw new FileNotFoundException($"Input file not found: '{file}'");
            }

            if (string.IsNullOrWhiteSpace(outDir))
            {
                Console.Error.WriteLine("error: --out <dir> is required.");
                return 1;
            }

            // Addon mode: a NEW, separately spawnable vehicle (SA .dff in,
            // Enhanced dlc.rpf pack out; nothing stock is replaced).
            if (string.Equals(mode, "addon", StringComparison.OrdinalIgnoreCase))
            {
                return RunConvertAddon(file, outDir, target, profile, overrides, outputName,
                    reportPath, verbose, rpf, handlingCfg, install, carcolsPath, report);
            }

            // SA -> Legacy: a .dff input with --to legacy, or the M7 chained
            // SA -> Enhanced route (SA -> Legacy -> Enhanced, task 1 / D9).
            if (file.EndsWith(".dff", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(to, "legacy", StringComparison.OrdinalIgnoreCase))
                {
                    return RunConvertSaToLegacy(file, outDir, target, profile, overrides, outputName, reportPath, verbose, report);
                }

                if (string.Equals(to, "enhanced", StringComparison.OrdinalIgnoreCase))
                {
                    return RunConvertSaToEnhanced(file, outDir, target, profile, overrides, outputName, reportPath, verbose, report);
                }

                Console.Error.WriteLine("error: a .dff input needs --to legacy or --to enhanced.");
                return 1;
            }

            if (!string.Equals(to, "enhanced", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"error: --to '{to}' is not supported (options: 'legacy' for .dff, 'enhanced' for .yft).");
                return 1;
            }

            if (!string.Equals(mode, "replace", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"error: --mode '{mode}' is not supported (options: 'replace', 'addon').");
                return 1;
            }

            if (!file.EndsWith(".yft", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("error: convert takes a Legacy .yft file (or an SA .dff with --to legacy).");
                return 1;
            }

            var service = new EnhancedConversionService();
            var result = service.Convert(file, outDir, report, verbose);

            Console.Out.WriteLine($"converted: {result.YftPath}");
            if (result.YtdPath is not null)
            {
                Console.Out.WriteLine($"converted: {result.YtdPath}");
            }

            Console.Out.WriteLine($"versions:  legacy {result.LegacyYftVersion} -> enhanced {result.EnhancedYftVersion}");
            Console.Out.WriteLine($"compare:   {result.Comparison.PassCount} checks passed, {result.Comparison.FailCount} failed");
            foreach (var failure in result.Comparison.Failures)
            {
                Console.Out.WriteLine($"  FAIL {failure}");
            }

            foreach (var line in result.LogLines)
            {
                Console.Out.WriteLine($"  cw: {line}");
            }

            if (target is { Length: > 0 })
            {
                Console.Out.WriteLine($"note:     replace target '{target}' recorded; installing into the game folder is M6 (packaging).");
            }

            WriteReport(reportPath, report);
            return result.Comparison.IsClean && !report.HasErrors ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            if (verbose)
            {
                Console.Error.WriteLine(ex);
            }

            return 1;
        }
    }

    private static int RunRoundtrip(string file, string? outDir, string? reportPath, bool verbose)
    {
        var report = new Report();
        try
        {
            if (!file.EndsWith(".yft", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("error: roundtrip currently supports .yft files (ytd pass-through rides along).");
                return 1;
            }

            if (!File.Exists(file))
            {
                throw new FileNotFoundException($"Input file not found: '{file}'");
            }

            outDir ??= file + ".roundtrip";
            Directory.CreateDirectory(outDir);

            // 1. Read to IR (keeps the parsed fragment for the patch-in-place writer).
            var vehicle = new YftReader().Read(file, new ReadOptions { Verbose = verbose }, report);
            AttachYtdTextures(vehicle, file, report);

            // 2. Write back out (Legacy .yft + .ytd when a sibling dictionary exists).
            var yftOut = new YftWriter().Write(vehicle, outDir, new WriteOptions { Verbose = verbose }, report).OutputPath;

            var ytdPath = Path.ChangeExtension(file, ".ytd");
            string? ytdOut = null;
            if (File.Exists(ytdPath))
            {
                ytdOut = new YtdWriter().Write(vehicle, outDir, report);
            }

            // 3. Re-read the written files and compare functionally (byte equality
            //    is not expected: resource building repacks pages).
            var reread = new YftReader().Read(yftOut, new ReadOptions { Verbose = verbose }, report);
            var comparison = CompareFunctional(vehicle, reread, report);

            Console.Out.WriteLine($"wrote:    {yftOut}");
            if (ytdOut is not null)
            {
                Console.Out.WriteLine($"wrote:    {ytdOut}");
            }

            Console.Out.WriteLine($"reread:   {reread.Skeleton.Count} bones, {reread.Parts.Count} parts, " +
                $"{reread.Materials.Count} materials, {reread.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count)) / 3} triangles");
            Console.Out.WriteLine($"compare:  {comparison.PassCount} checks passed, {comparison.FailCount} failed");

            WriteReport(reportPath, report);
            return comparison.FailCount == 0 && !report.HasErrors ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            if (verbose)
            {
                Console.Error.WriteLine(ex);
            }

            return 1;
        }
    }

    private sealed record ComparisonResult(int PassCount, int FailCount);

    private static ComparisonResult CompareFunctional(Vehicle original, Vehicle reread, Report report)
    {
        var pass = 0;
        var fail = 0;

        void Check(bool ok, string what)
        {
            if (ok)
            {
                pass++;
            }
            else
            {
                fail++;
                report.Error("VF-RT-100", $"Round-trip mismatch: {what}.", original.Name);
            }
        }

        Check(original.Skeleton.Count == reread.Skeleton.Count, $"bone count {original.Skeleton.Count} vs {reread.Skeleton.Count}");
        Check(original.Parts.Count == reread.Parts.Count, $"part count {original.Parts.Count} vs {reread.Parts.Count}");
        Check(original.Materials.Count == reread.Materials.Count, $"material count {original.Materials.Count} vs {reread.Materials.Count}");

        var originalTris = original.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count));
        var rereadTris = reread.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count));
        Check(originalTris == rereadTris, $"triangle count {originalTris / 3} vs {rereadTris / 3}");

        var originalVerts = original.Parts.Sum(p => p.Meshes.Sum(m => m.Positions.Count));
        var rereadVerts = reread.Parts.Sum(p => p.Meshes.Sum(m => m.Positions.Count));
        Check(originalVerts == rereadVerts, $"vertex count {originalVerts} vs {rereadVerts}");

        // Geometry equality per bone name (order can differ after reordering).
        foreach (var part in original.Parts.Where(p => p.Meshes.Count > 0))
        {
            var counterpart = reread.Parts.FirstOrDefault(p => p.Name == part.Name && p.Meshes.Count > 0);
            if (counterpart is null)
            {
                Check(false, $"part '{part.Name}' missing after round-trip");
                continue;
            }

            var oPos = part.Meshes.SelectMany(m => m.Positions).ToList();
            var rPos = counterpart.Meshes.SelectMany(m => m.Positions).ToList();
            if (oPos.Count != rPos.Count)
            {
                Check(false, $"part '{part.Name}' vertex count {oPos.Count} vs {rPos.Count}");
                continue;
            }

            var maxDelta = 0f;
            for (var i = 0; i < oPos.Count; i++)
            {
                maxDelta = MathF.Max(maxDelta, (oPos[i] - rPos[i]).Length());
            }

            Check(maxDelta < 1e-4f, $"part '{part.Name}' positions moved by {maxDelta}");
        }

        return new ComparisonResult(pass, fail);
    }

    private static int RunDoctor(string? job, bool json)
    {
        var checks = new PrerequisiteChecks();
        var doctor = new Doctor(checks.All());
        var results = doctor.RunFor(new JobContext(job ?? JobContext.All));

        if (json)
        {
            var payload = results.Select(r => new
            {
                level = r.Level.ToString().ToLowerInvariant(),
                code = r.Code,
                message = r.Message,
                fixHint = r.FixHint,
                details = r.Details,
            });
            Console.Out.WriteLine(JsonSerializer.Serialize(payload, Json.Options));
        }
        else
        {
            foreach (var r in results)
            {
                var marker = r.Level switch
                {
                    Level.Ok => "[OK]     ",
                    Level.Warning => "[WARNING]",
                    _ => "[BLOCKED]",
                };
                Console.Out.WriteLine($"{marker} {r.Code}: {r.Message}");
                if (r.FixHint is { } hint)
                {
                    Console.Out.WriteLine($"          fix: {hint}");
                }
            }
        }

        return results.Any(r => r.Level == Level.Blocked) ? 2 : 0;
    }

    private static void RunConfigShow()
    {
        var settings = Settings.Load();
        Console.Out.WriteLine(JsonSerializer.Serialize(settings, Json.Options));
    }

    private static void RunConfigSet(string key, string value)
    {
        var settings = Settings.Load();
        switch (key.ToLowerInvariant())
        {
            case "sa": settings.SaPath = value; break;
            case "legacy": settings.LegacyPath = value; break;
            case "enhanced": settings.EnhancedPath = value; break;
            case "codewalker": settings.CodeWalkerPath = value; break;
            case "input": settings.InputPath = value; break;
            case "output": settings.OutputPath = value; break;
            case "interior": settings.Interior = value; break; // auto/on/off
            case "damage": settings.Damage = value; break; // auto/on/off
            default:
                Console.Error.WriteLine($"error: unknown key '{key}' (sa, legacy, enhanced, codewalker, input, output, interior, damage)");
                Environment.ExitCode = 1;
                return;
        }

        settings.Save();
        Console.Out.WriteLine($"{key} = {value}");
    }

    private static void PrintSummary(Vehicle vehicle)
    {
        Console.Out.WriteLine($"vehicle:   {vehicle.Name} ({vehicle.Kind})");
        Console.Out.WriteLine($"bones:     {vehicle.Skeleton.Count}");
        Console.Out.WriteLine($"parts:     {vehicle.Parts.Count}");
        Console.Out.WriteLine($"materials: {vehicle.Materials.Count}");
        Console.Out.WriteLine($"meshes:    {vehicle.Parts.Sum(p => p.Meshes.Count)}");
        Console.Out.WriteLine($"vertices:  {vehicle.Parts.Sum(p => p.Meshes.Sum(m => m.Positions.Count))}");
        Console.Out.WriteLine($"triangles: {vehicle.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count)) / 3}");
        Console.Out.WriteLine("parts:");
        foreach (var part in vehicle.Parts)
        {
            var meshes = part.Meshes.Count == 0 ? string.Empty : $" ({part.Meshes.Sum(m => m.Positions.Count)} verts)";
            var tag = part.SemanticTag == SemanticTag.None ? string.Empty : $" [{part.SemanticTag}]";
            Console.Out.WriteLine($"  {part.Name}{tag}{meshes}");
        }

        Console.Out.WriteLine("materials:");
        foreach (var material in vehicle.Materials)
        {
            var tex = material.Textures.Diffuse is { } d ? $" tex={d}" : string.Empty;
            Console.Out.WriteLine($"  {material.Name} [{material.Role}]{tex}");
        }
    }

    private static void WriteReport(string? reportPath, Report report)
    {
        if (reportPath is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath))!);
        File.WriteAllText(reportPath, ReportFormat.ToJson(report));
    }
}

