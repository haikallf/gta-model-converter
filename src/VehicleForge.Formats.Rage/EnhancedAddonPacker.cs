#if RAGE_SUPPORT && RAGE_GEN9
using CodeWalker.GameFiles;
using VehicleForge.Core;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>Result of packing an add-on for the Enhanced (onigiri) loader.</summary>
public sealed record PackResult(
    string DlcRpfPath,
    string PackName,
    IReadOnlyList<string> Contents,
    bool DlcListUpdated,
    string? DlcListPath);

/// <summary>
/// Packs a converted Enhanced vehicle as a minimal add-on for the user's
/// Enhanced (onigiri) loader: <c>onigiri\dlcpacks\&lt;name&gt;\dlc.rpf</c>
/// (unencrypted OPEN RPF7).
///
/// Layout (game-tested in M0, 08 section 9):
///   dlc.rpf
///     content.xml, setup2.xml
///     common\data\*.meta
///     x64\levels\gta5\vehicles.rpf   (the .yft/.ytd)
///     x64\levels\gta5\mods.rpf       (must exist as an empty RPF, or the game
///                                     crashes at boot with 0x80000003)
/// Registration: the pack must be listed in onigiri\common\data\dlclist.xml.
/// </summary>
public sealed class EnhancedAddonPacker
{
    private readonly IReadOnlyDictionary<string, byte[]> _metaFiles;
    private readonly byte[] _contentXml;
    private readonly byte[] _setup2Xml;

    public EnhancedAddonPacker(
        IReadOnlyDictionary<string, byte[]> metaFiles,
        byte[] contentXml,
        byte[] setup2Xml)
    {
        _metaFiles = metaFiles;
        _contentXml = contentXml;
        _setup2Xml = setup2Xml;
    }

    /// <summary>
    /// Builds the dlc.rpf with the given Enhanced vehicle files and writes it to
    /// <paramref name="dlcRpfPath"/>.
    /// </summary>
    public PackResult Pack(
        string dlcRpfPath,
        string packName,
        string modelName,
        IReadOnlyDictionary<string, byte[]> vehicleFiles,
        Report report)
    {
        ArgumentNullException.ThrowIfNull(dlcRpfPath);
        ArgumentNullException.ThrowIfNull(vehicleFiles);
        ArgumentNullException.ThrowIfNull(report);

        var folder = Path.GetDirectoryName(dlcRpfPath);
        if (string.IsNullOrEmpty(folder))
        {
            throw new ArgumentException("The dlc.rpf path needs a folder.", nameof(dlcRpfPath));
        }

        Directory.CreateDirectory(folder);

        if (File.Exists(dlcRpfPath))
        {
            throw new IOException($"'{dlcRpfPath}' already exists; delete it first (the packer never overwrites).");
        }

        var contents = new List<string>();
        var dlc = RpfFile.CreateNew(folder, Path.GetFileName(dlcRpfPath), RpfEncryption.OPEN);

        var common = RpfFile.CreateDirectory(dlc.Root, "common");
        var commonData = RpfFile.CreateDirectory(common, "data");
        foreach (var (name, bytes) in _metaFiles)
        {
            RpfFile.CreateFile(commonData, name, bytes);
            contents.Add($"common\\data\\{name}");
        }

        var x64 = RpfFile.CreateDirectory(dlc.Root, "x64");
        var levels = RpfFile.CreateDirectory(x64, "levels");
        var gta5 = RpfFile.CreateDirectory(levels, "gta5");

        // The empty mods.rpf is mandatory: content.xml references it, and a pack
        // without it crashes the game at boot (0x80000003, game-tested in M0).
        RpfFile.CreateNew(gta5, "mods.rpf", RpfEncryption.OPEN);
        contents.Add("x64\\levels\\gta5\\mods.rpf");

        var vehicles = RpfFile.CreateNew(gta5, "vehicles.rpf", RpfEncryption.OPEN);
        foreach (var (name, bytes) in vehicleFiles)
        {
            var entry = RpfFile.CreateFile(vehicles.Root, name, bytes);
            var version = (entry as RpfResourceFileEntry)?.Version;
            contents.Add($"x64\\levels\\gta5\\vehicles.rpf\\{name} (v{version})");
            report.Info("VF-PKG-101", $"Packed {name} (version {version}) into the add-on.", dlcRpfPath);
        }

        RpfFile.CreateFile(dlc.Root, "content.xml", _contentXml);
        RpfFile.CreateFile(dlc.Root, "setup2.xml", _setup2Xml);
        contents.Add("content.xml");
        contents.Add("setup2.xml");

        // Verify the pack: rescan it and check the entries parse.
        var verify = new RpfFile(dlcRpfPath, Path.GetFileName(dlcRpfPath));
        verify.ScanStructure(_ => { }, message => report.Warn("VF-PKG-102", $"Pack scan: {message}", dlcRpfPath));
        if (verify.LastException is not null)
        {
            report.Error("VF-PKG-103", $"The new pack could not be read back: {verify.LastException.Message}", dlcRpfPath);
            throw new InvalidDataException("The new dlc.rpf failed its verification scan.");
        }

        report.Info("VF-PKG-100", $"Packed add-on '{packName}' with model '{modelName}' to '{dlcRpfPath}'.", dlcRpfPath);
        return new PackResult(dlcRpfPath, packName, contents, false, null);
    }

    /// <summary>
    /// Registers the pack in the loader's dlclist.xml (packs are not
    /// auto-discovered). The file is edited in place, with a .bak copy.
    /// </summary>
    public static bool RegisterInDlcList(string dlcListPath, string packName, Report report)
    {
        ArgumentNullException.ThrowIfNull(dlcListPath);
        ArgumentNullException.ThrowIfNull(report);

        if (!File.Exists(dlcListPath))
        {
            report.Warn("VF-PKG-110", $"'{dlcListPath}' does not exist; the pack must be registered by hand.", dlcListPath);
            return false;
        }

        var xml = File.ReadAllText(dlcListPath);
        var item = $"<Item>dlcpacks:/{packName}/</Item>";
        if (xml.Contains(item, StringComparison.OrdinalIgnoreCase))
        {
            report.Info("VF-PKG-111", $"'{packName}' is already registered in '{dlcListPath}'.", dlcListPath);
            return false;
        }

        // dlclist.xml: <SMandatoryPacksData><Paths>…</Paths></SMandatoryPacksData>
        var marker = "</Paths>";
        var index = xml.LastIndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            report.Warn("VF-PKG-112", $"Could not find '</Paths>' in '{dlcListPath}'; register the pack by hand.", dlcListPath);
            return false;
        }

        File.Copy(dlcListPath, dlcListPath + ".bak", overwrite: true);
        var updated = xml.Insert(index, "  " + item + "\n");
        File.WriteAllText(dlcListPath, updated);
        report.Info("VF-PKG-113", $"Registered '{packName}' in '{dlcListPath}' (backup: {dlcListPath}.bak).", dlcListPath);
        return true;
    }
}
#else
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

public sealed record PackResult(
    string DlcRpfPath,
    string PackName,
    IReadOnlyList<string> Contents,
    bool DlcListUpdated,
    string? DlcListPath);

public sealed class EnhancedAddonPacker
{
    public EnhancedAddonPacker(
        IReadOnlyDictionary<string, byte[]> metaFiles,
        byte[] contentXml,
        byte[] setup2Xml)
    {
    }

    public PackResult Pack(
        string dlcRpfPath,
        string packName,
        string modelName,
        IReadOnlyDictionary<string, byte[]> vehicleFiles,
        Report report)
    {
        report.Error("VF-RAGE-250", "This build has no Gen9-capable CodeWalker reference (packing is unavailable).", dlcRpfPath);
        throw new NotSupportedException("Add-on packing requires the local CodeWalker.Core reference with Gen9 support.");
    }

    public static bool RegisterInDlcList(string dlcListPath, string packName, Report report) => false;
}
#endif
