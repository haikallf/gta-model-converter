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
    public static bool Validate(IReadOnlyDictionary<string, string> metas, string modelName, Report report)
    {
        var clean = true;
        var parsed = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);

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
            var item = vehiclesDoc.Descendants("InitDatas").Descendants("Item").FirstOrDefault();
            if (item is null)
            {
                report.Error("VF-VAL-312", "vehicles.meta has no InitDatas Item.");
                clean = false;
            }
            else
            {
                foreach (var elementName in new[] { "modelName", "txdName", "handlingId" })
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

        // 4. carvariations/carcols reference the same model.
        foreach (var metaName in new[] { "carvariations.meta", "carcols.meta" })
        {
            if (parsed.TryGetValue(metaName, out var doc))
            {
                var models = doc.Descendants("modelName").Select(e => e.Value).ToList();
                if (models.Count == 0 || !models.Contains(modelName, StringComparer.OrdinalIgnoreCase))
                {
                    report.Error("VF-VAL-316", $"{metaName} does not reference model '{modelName}'.");
                    clean = false;
                }
            }
        }

        // 5. handling.meta has an entry for the model (when the generator produced one).
        if (parsed.TryGetValue("handling.meta", out var handlingDoc))
        {
            var names = handlingDoc.Descendants("handlingName").Select(e => e.Value).ToList();
            if (!names.Contains(modelName, StringComparer.OrdinalIgnoreCase))
            {
                report.Error("VF-VAL-317", $"handling.meta has no entry for '{modelName}'.");
                clean = false;
            }
        }

        return clean;
    }
}
