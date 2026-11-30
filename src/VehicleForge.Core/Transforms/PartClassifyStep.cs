using VehicleForge.Core.Ir;
using VehicleForge.Core.Mapping;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// Task 2 (PartClassify): classify SA frames to IR semantic tags via the frame-name map
/// (data-driven, with per-model overrides). Unclassified frames become Misc with warnings.
/// IR bones read from an SA DFF already carry a tag from the built-in FrameNameMap;
/// this step re-derives it from the merged table and tags the parts the same way.
/// </summary>
public sealed class PartClassifyStep : ITransformStep
{
    public string Name => "PartClassify";

    private readonly FrameMapTable _table;

    public PartClassifyStep(FrameMapTable table)
    {
        _table = table;
    }

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        foreach (var bone in vehicle.Skeleton)
        {
            if (IsTrivialFrameName(bone.Name))
            {
                continue;
            }

            if (_table.TryGetMapping(bone.Name, out var mapping))
            {
                bone.SemanticTag = mapping.Tag;
            }
            else
            {
                bone.SemanticTag = SemanticTag.Misc;
                report.Warn("VF-CLS-301",
                    $"Frame '{bone.Name}' has no classification; it becomes Misc. Add an override entry to remap it.",
                    bone.Name);
            }
        }

        foreach (var part in vehicle.Parts)
        {
            // Damaged/LOD variants classify through their base frame name.
            var lookupName = FrameNameMap.VariantBaseName(part.Name);
            FrameMapTable.FrameMapping? partMapping = null;
            if (_table.TryGetMapping(part.Name, out var direct))
            {
                partMapping = direct;
            }
            else if (_table.TryGetMapping(lookupName, out var viaBase))
            {
                partMapping = viaBase;
            }

            if (partMapping is not null)
            {
                part.SemanticTag = partMapping.Tag;
            }
            else if (part.Meshes.Count > 0)
            {
                part.SemanticTag = SemanticTag.Misc;
                report.Warn("VF-CLS-302",
                    $"Part '{part.Name}' has no classification; it becomes Misc.",
                    part.Name);
            }

            part.State = FrameNameMap.StateOf(part.Name);
            foreach (var mesh in part.Meshes)
            {
                mesh.LodLevel = FrameNameMap.IsLowDetail(part.Name) ? 1 : mesh.LodLevel;
            }
        }

        report.Info("VF-CLS-310",
            $"Classified {vehicle.Skeleton.Count} bones and {vehicle.Parts.Count} parts " +
            $"({vehicle.Parts.Count(p => p.SemanticTag == SemanticTag.Misc)} parts Misc).");
        return vehicle;
    }

    /// <summary>Synthetic-generator frames and unnamed bones skip classification.</summary>
    private static bool IsTrivialFrameName(string name) =>
        name.StartsWith("bone_", StringComparison.Ordinal) || name.Length == 0;
}
