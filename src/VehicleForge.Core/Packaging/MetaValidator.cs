using System.Xml;
using System.Xml.Linq;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Packaging;

/// <summary>
/// Validates generated meta files (milestone task 7): well-formed XML,
/// placeholders fully substituted, model-name references consistent
/// (vehicles.meta modelName/txdName/handlingId match, carvariations and
/// carcols reference the same model, handling has an entry for it).
/// </summary>
public static class MetaValidator
{
    /// <summary>Validates a generated meta set (file name → text). Returns true when clean.</summary>
    /// <param name="stockHandlingIds">
    /// Stock handling ids the add-on may reference (the stock-handling route,
    /// D42). When a handling id is not the model's own name, it must be one of
    /// these.
    /// </param>
    public static bool Validate(
        IReadOnlyDictionary<string, string> metas,
        string modelName,
        Report report,
        IEnumerable<string>? stockHandlingIds = null)
    {
        var clean = true;
        var stockIds = new HashSet<string>(stockHandlingIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var parsed = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);

        // 0. Root elements must match what the game's meta parser expects
        //    (game-tested against a working pack; wrong roots crash at boot
        //    with 0x80000003).
        var expectedRoots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["vehicles.meta"] = "CVehicleModelInfo__InitDataList",
            ["handling.meta"] = "CHandlingDataMgr",
            ["carvariations.meta"] = "CVehicleModelInfoVariation",
            ["carcols.meta"] = "CVehicleModelInfoVarGlobal",
            ["vehiclelayouts.meta"] = "CVehicleMetadataMgr",
            ["contentunlocks.meta"] = "SContentUnlocks",
            ["dlctext.meta"] = "CExtraTextMetaFile",
            ["shop_vehicle.meta"] = "ShopVehicleDataArray",
        };

        foreach (var (name, text) in metas)
        {
            // 1. Well-formed XML.
            try
            {
                parsed[name] = XDocument.Parse(text, LoadOptions.None);
            }
            catch (XmlException ex)
            {
                report.Error("VF-VAL-310", $"{name} is not well-formed XML: {ex.Message}");
                clean = false;
                continue;
            }

            // 1b. Root element check.
            if (expectedRoots.TryGetValue(name, out var expectedRoot)
                && parsed[name].Root is { } root && root.Name.LocalName != expectedRoot)
            {
                report.Error("VF-VAL-318",
                    $"{name} root element is '{root.Name.LocalName}'; the game expects '{expectedRoot}' " +
                    "(a wrong root crashes the game at boot).");
                clean = false;
            }

            // 2. No unsubstituted placeholders.
            if (text.Contains("{{", StringComparison.Ordinal))
            {
                report.Error("VF-VAL-311", $"{name} still contains an unsubstituted placeholder.");
                clean = false;
            }
        }

        // 3. vehicles.meta references match the model name.
        if (parsed.TryGetValue("vehicles.meta", out var vehiclesDoc))
        {
            var item = vehiclesDoc.Descendants("InitDatas").Elements("Item").FirstOrDefault();
            if (item is null)
            {
                report.Error("VF-VAL-312", "vehicles.meta has no InitDatas Item.");
                clean = false;
            }
            else
            {
                // The handling id is either the add-on's own entry or a stock
                // handling id (the stock-handling route, D42) — both are valid.
                var handlingId = item.Element("handlingId")?.Value;
                if (string.IsNullOrWhiteSpace(handlingId))
                {
                    report.Error("VF-VAL-313", "vehicles.meta has no handlingId.");
                    clean = false;
                }
                else if (!handlingId.Equals(modelName, StringComparison.OrdinalIgnoreCase) && !stockIds.Contains(handlingId))
                {
                    report.Error("VF-VAL-313",
                        $"vehicles.meta handlingId is '{handlingId}'; expected '{modelName}' or a stock handling id.");
                    clean = false;
                }

                foreach (var elementName in new[] { "modelName", "txdName" })
                {
                    var value = item.Element(elementName)?.Value;
                    if (!string.Equals(value, modelName, StringComparison.OrdinalIgnoreCase))
                    {
                        report.Error("VF-VAL-313",
                            $"vehicles.meta {elementName} is '{value}'; expected '{modelName}'.");
                        clean = false;
                    }
                }

                var layout = item.Element("layout")?.Value;
                if (string.IsNullOrWhiteSpace(layout))
                {
                    report.Error("VF-VAL-314", "vehicles.meta has no <layout>.");
                    clean = false;
                }
            }
        }
        else
        {
            report.Error("VF-VAL-315", "The meta set has no vehicles.meta.");
            clean = false;
        }

        // 4. carvariations references the model; carcols references it through
        //    its livery names (the kit file has no modelName element).
        if (parsed.TryGetValue("carvariations.meta", out var variationsDoc))
        {
            var models = variationsDoc.Descendants("modelName").Select(e => e.Value).ToList();
            if (models.Count == 0 || !models.Contains(modelName, StringComparer.OrdinalIgnoreCase))
            {
                report.Error("VF-VAL-316", $"carvariations.meta does not reference model '{modelName}'.");
                clean = false;
            }
        }

        if (parsed.TryGetValue("carcols.meta", out var carcolsDoc))
        {
            var liveries = carcolsDoc.Descendants("liveryNames").Descendants("Item").Select(e => e.Value).ToList();
            // M8: liveries are either the default <model>_LVn set or the
            // paint-as-livery <model>_sign_n set — both reference the model.
            var referencesModel = liveries.Any(l =>
                l.StartsWith(modelName + "_", StringComparison.OrdinalIgnoreCase)
                && (l.Contains("_LV", StringComparison.OrdinalIgnoreCase)
                    || l.Contains("_sign_", StringComparison.OrdinalIgnoreCase)));
            if (liveries.Count == 0 || !referencesModel)
            {
                report.Error("VF-VAL-319",
                    $"carcols.meta livery names do not reference model '{modelName}' (expected '{modelName}_LV1' or '{modelName}_sign_1' style).");
                clean = false;
            }
        }

        // 5. handling.meta either carries an entry for the model, or is the
        //    empty container that means "reuse the stock handling" (D42).
        if (parsed.TryGetValue("handling.meta", out var handlingDoc))
        {
            var names = handlingDoc.Descendants("handlingName").Select(e => e.Value).ToList();
            if (names.Count == 0)
            {
                var items = handlingDoc.Descendants("Item").Count();
                if (items > 0)
                {
                    report.Error("VF-VAL-317",
                        "handling.meta has handling items but no handlingName.");
                    clean = false;
                }
            }
            else if (!names.Contains(modelName, StringComparer.OrdinalIgnoreCase))
            {
                report.Error("VF-VAL-317", $"handling.meta has no entry for '{modelName}'.");
                clean = false;
            }
        }

        return clean;
    }
}
