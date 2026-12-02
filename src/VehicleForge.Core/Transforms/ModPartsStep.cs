using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Mapping;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// M8 tuning: convert a car's upgrade geometry into V mod-shop parts.
///
/// GTA SA's own tuning frames are named by the TransFender/LocoLow/WheelArch
/// convention: spoils, fbump_*, rbmp_*, side_*, exh_*, wg_* etc. Those parts are
/// harnessed: the part is removed from the always-on body and tagged with the V
/// mod slot (ModSlot) so the writer emits it as a separate mod drawable and the
/// meta generator writes the carcols modkit entry.
///
/// When the source carries none of them, parts are SYNTHESIZED from the body
/// panels (like the damage synthesis): a spoiler from the boot's rear edge, a
/// skirt strip from the body's lower sides, an exhaust tip pair from the rear
/// bumper. The synthesized parts are low-poly and generic — they fit the car's
/// own dimensions because they are derived from its bounds.
/// </summary>
public sealed class ModPartsStep : ITransformStep
{
    public string Name => "ModParts";

    /// <summary>SA upgrade frame-name prefixes mapped to V mod slots.</summary>
    private static readonly (string Prefix, ModSlot Slot)[] SaUpgradeFrames =
    [
        ("spoils", ModSlot.Spoiler),
        ("spoil", ModSlot.Spoiler),
        ("fbump", ModSlot.BumperFront),
        ("rbmp", ModSlot.BumperRear),
        ("side", ModSlot.Skirt),
        ("skirt", ModSlot.Skirt),
        ("exh", ModSlot.Exhaust),
        ("wg_l", ModSlot.Skirt),
        ("wg_r", ModSlot.Skirt),
        ("bonnet", ModSlot.Bonnet),
    ];

    /// <summary>Body panel tags: the parts the synthesis anchors derive bounds from.</summary>
    private static readonly HashSet<SemanticTag> BodyPanelTags =
    [
        SemanticTag.Chassis,
        SemanticTag.Bonnet,
        SemanticTag.Boot,
        SemanticTag.DoorFrontLeft,
        SemanticTag.DoorFrontRight,
        SemanticTag.DoorRearLeft,
        SemanticTag.DoorRearRight,
        SemanticTag.BumperFront,
        SemanticTag.BumperRear,
    ];

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        var modParts = new List<VModPart>();

        // 1. Harness: SA upgrade frames become mod parts directly.
        var harnessed = 0;
        foreach (var part in vehicle.Parts.ToList())
        {
            var baseName = FrameNameMap.VariantBaseName(part.Name).Trim();
            ModSlot slot = ModSlot.None;
            foreach (var (prefix, candidate) in SaUpgradeFrames)
            {
                if (baseName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    slot = candidate;
                    break;
                }
            }

            if (slot == ModSlot.None)
            {
                continue;
            }

            // "bonnet" is BOTH the body panel and an upgrade prefix: only a
            // suffixed upgrade name (bonnet_2) is a tuning part, the plain
            // body part is not.
            if (slot == ModSlot.Bonnet && part.SemanticTag == SemanticTag.Bonnet
                && baseName.Equals("bonnet", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (part.Meshes.All(m => m.Positions.Count < 3 || m.Indices.Count < 3))
            {
                continue; // frame without geometry (a dummy)
            }

            part.ModSlot = slot;
            modParts.Add(FromPart(vehicle, part, synthesized: false));
            harnessed++;
        }

        // 2. Synthesize: only slots that are still empty.
        var synthesized = 0;
        var filled = modParts.Select(p => p.Slot).ToHashSet();
        if (!filled.Contains(ModSlot.Spoiler))
        {
            var part = SynthesizeSpoiler(vehicle, report);
            if (part is not null)
            {
                modParts.Add(FromPart(vehicle, part, synthesized: true));
                synthesized++;
            }
        }

        if (!filled.Contains(ModSlot.Skirt))
        {
            var parts = SynthesizeSkirts(vehicle, report);
            foreach (var part in parts)
            {
                modParts.Add(FromPart(vehicle, part, synthesized: true));
                synthesized++;
            }
        }

        if (!filled.Contains(ModSlot.Exhaust))
        {
            var part = SynthesizeExhaust(vehicle, report);
            if (part is not null)
            {
                modParts.Add(FromPart(vehicle, part, synthesized: true));
                synthesized++;
            }
        }

        vehicle.Extras["v.modParts"] = modParts
            .Select(m => new Dictionary<string, object>
            {
                ["name"] = m.Name,
                ["slot"] = m.Slot.ToString(),
                ["bone"] = m.VBone,
                ["synthesized"] = m.Synthesized,
            })
            .ToList();
        report.Info("VF-MOD-310",
            $"Mod parts ready: {modParts.Count} ({harnessed} from the SA upgrade frames, {synthesized} synthesized).");
        return vehicle;
    }

    /// <summary>One mod-shop part in the writer's consumption format.</summary>
    private sealed record VModPart(
        ModSlot Slot,
        string Name,
        Part Part,
        bool Synthesized,
        string VBone,
        Vector3 Position);

    private static VModPart FromPart(Vehicle vehicle, Part part, bool synthesized) => new(
        Slot: part.ModSlot,
        Name: part.Name,
        Part: part,
        Synthesized: synthesized,
        VBone: "chassis",
        Position: part.BoneIndex >= 0 && part.BoneIndex < vehicle.Skeleton.Count
            ? PartWorldTranslation(vehicle, part.BoneIndex)
            : Vector3.Zero);

    private static Vector3 PartWorldTranslation(Vehicle vehicle, int boneIndex)
    {
        Matrix4x4 world = Matrix4x4.Identity;
        var bone = vehicle.Skeleton[boneIndex];
        world = bone.LocalTransform * ParentWorld(vehicle, bone.ParentIndex);
        return new Vector3(world.M41, world.M42, world.M43);
    }

    private static Matrix4x4 ParentWorld(Vehicle vehicle, int parentIndex)
    {
        if (parentIndex < 0 || parentIndex >= vehicle.Skeleton.Count)
        {
            return Matrix4x4.Identity;
        }

        var bone = vehicle.Skeleton[parentIndex];
        return bone.LocalTransform * ParentWorld(vehicle, bone.ParentIndex);
    }

    // ---- synthesis ----

    /// <summary>Body-space bounds of the intact body parts (the shell the mods attach to).</summary>
    private static (Vector3 Min, Vector3 Max)? BodyBounds(Vehicle vehicle)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var part in vehicle.Parts)
        {
            if (part.State != PartState.Intact || part.ModSlot != ModSlot.None
                || !BodyPanelTags.Contains(part.SemanticTag) || part.BoneIndex < 0)
            {
                continue;
            }

            var world = PartWorldMatrix(vehicle, part.BoneIndex);
            foreach (var mesh in part.Meshes)
            {
                foreach (var p in mesh.Positions)
                {
                    var w = Vector3.Transform(p, world);
                    min = Vector3.Min(min, w);
                    max = Vector3.Max(max, w);
                }
            }
        }

        return min.X <= max.X ? (min, max) : null;
    }

    private static Matrix4x4 PartWorldMatrix(Vehicle vehicle, int boneIndex)
    {
        if (boneIndex < 0 || boneIndex >= vehicle.Skeleton.Count)
        {
            return Matrix4x4.Identity;
        }

        var bone = vehicle.Skeleton[boneIndex];
        return bone.LocalTransform * ParentWorld(vehicle, bone.ParentIndex);
    }

    /// <summary>A boot/rear-deck lip spoiler: a thin wedge spanning the boot's rear edge.</summary>
    private static Part? SynthesizeSpoiler(Vehicle vehicle, Report report)
    {
        var bounds = BodyBounds(vehicle);
        if (bounds is null)
        {
            return null;
        }

        var (min, max) = bounds.Value;
        var chassis = vehicle.Parts.FirstOrDefault(p => p.SemanticTag == SemanticTag.Chassis)
            ?? vehicle.Parts.FirstOrDefault(p => BodyPanelTags.Contains(p.SemanticTag));
        if (chassis is null)
        {
            return null;
        }

        var width = MathF.Min(1.0f, (max.X - min.X) * 0.8f);
        var z = max.Z + 0.02f; // just above the rear deck
        var y = min.Y + 0.12f; // near the rear edge
        var depth = 0.18f;
        var rise = 0.06f;

        // Two uprights + a blade, in body space of the chassis part.
        var world = PartWorldMatrix(vehicle, chassis.BoneIndex);
        var inv = Matrix4x4.Invert(world, out var inverse) ? inverse : Matrix4x4.Identity;
        Vector3 L(float x, float yy, float zz) => Vector3.Transform(new Vector3(x, yy, zz), inv);

        var positions = new List<Vector3>
        {
            // blade (a quad)
            L(-width / 2, y, z), L(width / 2, y, z), L(width / 2, y + depth, z + rise), L(-width / 2, y + depth, z + rise),
            // left upright
            L(-width / 2 + 0.04f, y, z - 0.10f), L(-width / 2 + 0.10f, y, z - 0.10f), L(-width / 2 + 0.10f, y + depth, z + rise), L(-width / 2 + 0.04f, y + depth, z + rise),
            // right upright
            L(width / 2 - 0.10f, y, z - 0.10f), L(width / 2 - 0.04f, y, z - 0.10f), L(width / 2 - 0.04f, y + depth, z + rise), L(width / 2 - 0.10f, y + depth, z + rise),
        };
        var indices = new List<int>
        {
            0, 1, 2, 0, 2, 3,
            4, 5, 6, 4, 6, 7,
            8, 9, 10, 8, 10, 11,
        };

        var material = vehicle.Materials.FirstOrDefault(m => m.Role == MaterialRole.PaintPrimary);
        var mesh = new Mesh
        {
            Name = "vf_spoiler",
            Positions = positions,
            Indices = indices,
            MaterialIndex = material is not null ? vehicle.Materials.IndexOf(material) : -1,
        };

        var part = new Part
        {
            Name = "vfmod_spoiler",
            SemanticTag = SemanticTag.Misc,
            BoneIndex = chassis.BoneIndex,
            ModSlot = ModSlot.Spoiler,
        };
        part.Meshes.Add(mesh);
        report.Info("VF-MOD-311", "Synthesized a lip spoiler from the body bounds (no SA spoiler frame found).");
        return part;
    }

    /// <summary>Two side skirt strips under the doors.</summary>
    private static List<Part> SynthesizeSkirts(Vehicle vehicle, Report report)
    {
        var bounds = BodyBounds(vehicle);
        if (bounds is null)
        {
            return [];
        }

        var (min, max) = bounds.Value;
        var chassis = vehicle.Parts.FirstOrDefault(p => p.SemanticTag == SemanticTag.Chassis)
            ?? vehicle.Parts.FirstOrDefault(p => BodyPanelTags.Contains(p.SemanticTag));
        if (chassis is null)
        {
            return [];
        }

        var z = min.Z + 0.04f; // just below the body floor
        var y0 = min.Y + (max.Y - min.Y) * 0.35f;
        var y1 = min.Y + (max.Y - min.Y) * 0.65f;
        var xIn = (max.X - min.X) / 2f * 0.92f;

        var world = PartWorldMatrix(vehicle, chassis.BoneIndex);
        var inv = Matrix4x4.Invert(world, out var inverse) ? inverse : Matrix4x4.Identity;
        Vector3 L(float x, float y, float zz) => Vector3.Transform(new Vector3(x, y, zz), inv);

        var material = vehicle.Materials.FirstOrDefault(m => m.Role == MaterialRole.PaintPrimary);
        var matIndex = material is not null ? vehicle.Materials.IndexOf(material) : -1;

        var parts = new List<Part>();
        foreach (var side in new[] { -1, 1 })
        {
            var x = xIn * side;
            var positions = new List<Vector3>
            {
                L(x, y0, z), L(x, y1, z), L(x, y1, z - 0.06f), L(x, y0, z - 0.06f),
            };
            var part = new Part
            {
                Name = $"vfmod_skirt_{(side < 0 ? "l" : "r")}",
                SemanticTag = SemanticTag.Misc,
                BoneIndex = chassis.BoneIndex,
                ModSlot = ModSlot.Skirt,
            };
            part.Meshes.Add(new Mesh
            {
                Name = part.Name,
                Positions = positions,
                Indices = [0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2], // double-sided
                MaterialIndex = matIndex,
            });
            parts.Add(part);
        }

        report.Info("VF-MOD-312", "Synthesized side skirts from the body bounds (no SA side/skirt frames found).");
        return parts;
    }

    /// <summary>A twin-exhaust tip pair at the rear bumper.</summary>
    private static Part? SynthesizeExhaust(Vehicle vehicle, Report report)
    {
        var bounds = BodyBounds(vehicle);
        if (bounds is null)
        {
            return null;
        }

        var (min, max) = bounds.Value;
        var rear = vehicle.Parts.FirstOrDefault(p => p.SemanticTag == SemanticTag.BumperRear)
            ?? vehicle.Parts.FirstOrDefault(p => p.SemanticTag == SemanticTag.Chassis);
        if (rear is null)
        {
            return null;
        }

        // Two short square-section tubes poking out of the rear bumper.
        var world = PartWorldMatrix(vehicle, rear.BoneIndex);
        var inv = Matrix4x4.Invert(world, out var inverse) ? inverse : Matrix4x4.Identity;
        Vector3 L(float x, float y, float z) => Vector3.Transform(new Vector3(x, y, z), inv);

        var y = min.Y - 0.02f;
        var z = min.Z + (max.Z - min.Z) * 0.25f;
        var s = 0.05f; // half side of the tube

        var positions = new List<Vector3>();
        var indices = new List<int>();
        foreach (var side in new[] { -0.25f, 0.25f })
        {
            var o = positions.Count;
            positions.AddRange([
                L(side - s, y, z), L(side + s, y, z), L(side + s, y, z + 0.22f), L(side - s, y, z + 0.22f),
                L(side - s, y - s, z), L(side + s, y - s, z), L(side + s, y - s, z + 0.22f), L(side - s, y - s, z + 0.22f),
            ]);
            // outer wall + end cap (enough silhouette at this size)
            indices.AddRange([o, o + 1, o + 2, o, o + 2, o + 3]);
            indices.AddRange([o + 4, o + 5, o + 1, o + 4, o + 1, o]);
        }

        var material = vehicle.Materials.FirstOrDefault(m => m.Role == MaterialRole.Chrome)
            ?? vehicle.Materials.FirstOrDefault(m => m.Role == MaterialRole.PaintSecondary)
            ?? vehicle.Materials.FirstOrDefault(m => m.Role == MaterialRole.Generic);
        var part = new Part
        {
            Name = "vfmod_exhaust",
            SemanticTag = SemanticTag.Exhaust,
            BoneIndex = rear.BoneIndex,
            ModSlot = ModSlot.Exhaust,
        };
        part.Meshes.Add(new Mesh
        {
            Name = "vfmod_exhaust",
            Positions = positions,
            Indices = indices,
            MaterialIndex = material is not null ? vehicle.Materials.IndexOf(material) : -1,
        });
        report.Info("VF-MOD-313", "Synthesized twin exhaust tips at the rear bumper (no SA exh frame found).");
        return part;
    }
}
