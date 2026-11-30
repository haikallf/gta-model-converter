using System.CommandLine;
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
        inspectCommand.AddArgument(inspectFileArg);
        inspectCommand.AddOption(jsonOption);
        inspectCommand.AddOption(reportOption);
        inspectCommand.AddOption(verboseOption);
        inspectCommand.SetHandler((file, json, reportPath, verbose) =>
            RunInspect(file, json, reportPath, verbose), inspectFileArg, jsonOption, reportOption, verboseOption);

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

        root.AddCommand(inspectCommand);
        root.AddCommand(previewCommand);
        root.AddCommand(roundtripCommand);
        root.AddCommand(doctorCommand);
        root.AddCommand(configCommand);

        return root.Invoke(args);
    }

    private static int RunInspect(string file, bool json, string? reportPath, bool verbose)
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
            default:
                Console.Error.WriteLine($"error: unknown key '{key}' (sa, legacy, enhanced, codewalker, input, output)");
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
