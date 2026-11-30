#if RAGE_SUPPORT && RAGE_GEN9
using System.Text;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Generates the content.xml and setup2.xml of an Enhanced add-on for a given
/// pack name. The structure follows the game-tested packs of the user's loader
/// (08 section 9): the metas are listed as data files and enabled through two
/// change sets (vehicle data + unlocks), and both mods.rpf and vehicles.rpf are
/// enabled as persistent RPF files.
/// </summary>
public static class AddonTemplate
{
    /// <summary>Meta files a vehicle add-on needs (file name → content.xml file type).</summary>
    public static readonly IReadOnlyDictionary<string, string> VehicleMetas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["vehicles.meta"] = "VEHICLE_METADATA_FILE",
        ["handling.meta"] = "HANDLING_FILE",
        ["carcols.meta"] = "CARCOLS_FILE",
        ["carvariations.meta"] = "VEHICLE_VARIATION_FILE",
        ["vehiclelayouts.meta"] = "VEHICLE_LAYOUTS_FILE",
        ["contentunlocks.meta"] = "CONTENT_UNLOCKING_META_FILE",
        ["dlctext.meta"] = "TEXTFILE_METAFILE",
        ["shop_vehicle.meta"] = "VEHICLE_SHOP_DLC_FILE",
    };

    /// <summary>Builds content.xml for the pack.</summary>
    public static string BuildContentXml(string packName, IEnumerable<string> metaFiles)
    {
        var device = $"dlc_{packName}";
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<CDataFileMgr__ContentsOfDataFileXml>");
        sb.AppendLine("  <disabledFiles />");
        sb.AppendLine("  <includedXmlFiles />");
        sb.AppendLine("  <includedDataFiles />");
        sb.AppendLine("  <dataFiles>");

        foreach (var meta in metaFiles)
        {
            var type = VehicleMetas.TryGetValue(meta, out var fileType) ? fileType : "VEHICLE_METADATA_FILE";
            sb.AppendLine("    <Item>");
            sb.AppendLine($"      <filename>{device}:/common/data/{meta}</filename>");
            sb.AppendLine($"      <fileType>{type}</fileType>");
            sb.AppendLine("      <overlay value=\"false\" />");
            sb.AppendLine("      <disabled value=\"true\" />");
            sb.AppendLine("      <persistent value=\"false\" />");
            sb.AppendLine("    </Item>");
        }

        foreach (var rpf in new[] { "mods.rpf", "vehicles.rpf" })
        {
            sb.AppendLine("    <Item>");
            sb.AppendLine($"      <filename>{device}:/%PLATFORM%/levels/gta5/{rpf}</filename>");
            sb.AppendLine("      <fileType>RPF_FILE</fileType>");
            sb.AppendLine("      <overlay value=\"false\" />");
            sb.AppendLine("      <disabled value=\"true\" />");
            sb.AppendLine("      <persistent value=\"true\" />");
            sb.AppendLine("    </Item>");
        }

        sb.AppendLine("  </dataFiles>");
        sb.AppendLine("  <contentChangeSets>");
        sb.AppendLine("    <Item>");
        sb.AppendLine($"      <changeSetName>{packName}_AUTOGEN</changeSetName>");
        sb.AppendLine("      <filesToDisable />");
        sb.AppendLine("      <filesToEnable>");
        foreach (var meta in metaFiles)
        {
            sb.AppendLine($"        <Item>{device}:/common/data/{meta}</Item>");
        }

        sb.AppendLine($"        <Item>{device}:/%PLATFORM%/levels/gta5/mods.rpf</Item>");
        sb.AppendLine($"        <Item>{device}:/%PLATFORM%/levels/gta5/vehicles.rpf</Item>");
        sb.AppendLine("      </filesToEnable>");
        sb.AppendLine("      <txdToLoad />");
        sb.AppendLine("      <txdToUnload />");
        sb.AppendLine("      <residentResources />");
        sb.AppendLine("      <unregisterResources />");
        sb.AppendLine("    </Item>");
        sb.AppendLine("    <Item>");
        sb.AppendLine($"      <changeSetName>{packName}_UNLOCKS_AUTOGEN</changeSetName>");
        sb.AppendLine("      <filesToDisable />");
        sb.AppendLine("      <filesToEnable>");
        if (metaFiles.Any(m => m.Equals("contentunlocks.meta", StringComparison.OrdinalIgnoreCase)))
        {
            sb.AppendLine($"        <Item>{device}:/common/data/contentunlocks.meta</Item>");
        }

        sb.AppendLine("      </filesToEnable>");
        sb.AppendLine("      <txdToLoad />");
        sb.AppendLine("      <txdToUnload />");
        sb.AppendLine("      <residentResources />");
        sb.AppendLine("      <unregisterResources />");
        sb.AppendLine("    </Item>");
        sb.AppendLine("  </contentChangeSets>");
        sb.AppendLine("  <patchFiles />");
        sb.AppendLine("</CDataFileMgr__ContentsOfDataFileXml>");
        return sb.ToString();
    }

    /// <summary>Builds setup2.xml for the pack.</summary>
    public static string BuildSetup2Xml(string packName)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<SSetupData>");
        sb.AppendLine($"  <deviceName>dlc_{packName}</deviceName>");
        sb.AppendLine("  <datFile>content.xml</datFile>");
        sb.AppendLine("  <timeStamp>31/10/2017 09:55:00</timeStamp>");
        sb.AppendLine($"  <nameHash>{packName}</nameHash>");
        sb.AppendLine("  <contentChangeSetGroups>");
        sb.AppendLine("    <Item>");
        sb.AppendLine("      <NameHash>GROUP_STARTUP</NameHash>");
        sb.AppendLine("      <ContentChangeSets>");
        sb.AppendLine($"        <Item>{packName}_AUTOGEN</Item>");
        sb.AppendLine($"        <Item>{packName}_UNLOCKS_AUTOGEN</Item>");
        sb.AppendLine("      </ContentChangeSets>");
        sb.AppendLine("    </Item>");
        sb.AppendLine("  </contentChangeSetGroups>");
        sb.AppendLine("  <type>EXTRACONTENT_COMPAT_PACK</type>");
        sb.AppendLine("  <order value=\"31\" />");
        sb.AppendLine("</SSetupData>");
        return sb.ToString();
    }
}
#else
namespace VehicleForge.Formats.Rage;

public static class AddonTemplate
{
    public static readonly IReadOnlyDictionary<string, string> VehicleMetas =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static string BuildContentXml(string packName, IEnumerable<string> metaFiles) => string.Empty;

    public static string BuildSetup2Xml(string packName) => string.Empty;
}
#endif
