using System.Text;

namespace VehicleForge.Core.Packaging;

/// <summary>
/// Generates the INSTALL.txt for an add-on pack (milestone task 6): the
/// exact paths, the dlclist.xml registration step, the spawn instruction,
/// and the clean-removal steps (milestone task 8: removing the addon must
/// leave the game untouched).
/// </summary>
public static class InstallGuide
{
    /// <summary>Builds the INSTALL.txt text for an Enhanced (onigiri) add-on pack.</summary>
    public static string Build(
        string packName,
        string modelName,
        string enhancedInstallPath,
        IReadOnlyList<string> packContents)
    {
        var sb = new StringBuilder();
        sb.AppendLine("VehicleForge add-on installation");
        sb.AppendLine("================================");
        sb.AppendLine();
        sb.AppendLine($"Pack:  {packName}");
        sb.AppendLine($"Model: {modelName} (spawn it by this name)");
        sb.AppendLine();
        sb.AppendLine("Requirements");
        sb.AppendLine("------------");
        sb.AppendLine("GTA V Enhanced with the NVEnhanced + onigiri mod loader installed.");
        sb.AppendLine();
        sb.AppendLine("Install");
        sb.AppendLine("-------");
        sb.AppendLine("1. Copy this pack's folder (the one containing dlc.rpf):");
        sb.AppendLine($"   {packName}\\");
        sb.AppendLine("   into the game's add-on packs folder:");
        sb.AppendLine($"   {enhancedInstallPath}\\onigiri\\dlcpacks\\{packName}\\dlc.rpf");
        sb.AppendLine();
        sb.AppendLine("2. Register the pack (packs are NOT auto-discovered). Edit:");
        sb.AppendLine($"   {enhancedInstallPath}\\onigiri\\common\\data\\dlclist.xml");
        sb.AppendLine("   and add this line inside <Paths> (keep the backup dlclist.xml.bak):");
        sb.AppendLine($"     <Item>dlcpacks:/{packName}/</Item>");
        sb.AppendLine();
        sb.AppendLine("3. Start the game and spawn the vehicle by its model name:");
        sb.AppendLine($"   {modelName}");
        sb.AppendLine("   (a trainer's vehicle spawner, or the console command of your loader)");
        sb.AppendLine();
        sb.AppendLine("Pack contents");
        sb.AppendLine("------------");
        foreach (var entry in packContents)
        {
            sb.AppendLine($"  {entry}");
        }

        sb.AppendLine();
        sb.AppendLine("Removal (leaves the game untouched)");
        sb.AppendLine("-----------------------------------");
        sb.AppendLine("1. Remove the registration line from onigiri\\common\\data\\dlclist.xml");
        sb.AppendLine("   (restore dlclist.xml.bak if you made no other edits).");
        sb.AppendLine($"2. Delete the folder {enhancedInstallPath}\\onigiri\\dlcpacks\\{packName}\\");
        sb.AppendLine("3. Delete the loader's rpf.cache file (onigiri\\rpf.cache) so the change is picked up.");
        sb.AppendLine("No stock vehicle is replaced or modified by this pack.");
        sb.AppendLine();
        sb.AppendLine("Notes");
        sb.AppendLine("-----");
        sb.AppendLine("- If content.xml references mods.rpf, the pack must contain the (empty) mods.rpf;");
        sb.AppendLine("  VehicleForge always includes it (a missing one crashes at boot with 0x80000003).");
        sb.AppendLine("- Removing the pack mid-save: spawn or drive away any instance of the model first.");
        return sb.ToString();
    }
}
