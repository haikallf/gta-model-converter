#if RAGE_SUPPORT
using System.Numerics;
using CodeWalker.GameFiles;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Mapping;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Transforms;
using IrBone = VehicleForge.Core.Ir.Bone;
using IrTexture = VehicleForge.Core.Ir.Texture;
using IrModSlot = VehicleForge.Core.Ir.ModSlot;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// M5 writer: builds a GTA V Legacy vehicle .yft/.ytd from the neutral IR
/// (SA source), using a stock V vehicle .yft as the structural template.
///
/// Template-merge strategy (D36): the template contributes everything the IR
/// does not model — frag physics group, bounds, glass windows, joints, LOD
/// distance defaults — and this writer replaces the parts the IR carries:
///   - skeleton bone transforms + positions (RigBuild facts),
///   - vertex geometry (positions, normals, UVs) per mapped bone,
///   - the shader set (from MaterialMap roles),
///   - textures (TextureConvert output) into the .ytd.
/// Bone count/order of the template is PRESERVED (the physics and glass blocks
/// reference bones by index); SA parts map onto template bones by name.
/// </summary>
public sealed class SaToLegacyWriter
{
    private readonly string _templateYftPath;

    /// <summary>M7: write the SA _dam geometry into the fragment's damage slots (default off).</summary>
    public bool WriteDamage { get; init; }

    public SaToLegacyWriter(string templateYftPath)
    {
        _templateYftPath = templateYftPath;
    }

    public sealed record WriteResult(string YftPath, string? YtdPath, int BoneCount, int TriangleCount, int TextureCount);

    public WriteResult Write(Vehicle vehicle, string outputDirectory, Report report, string? outputName = null)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(report);

        CodeWalkerRuntime.EnsureLoaded(report);

        if (!File.Exists(_templateYftPath))
        {
            report.Error("VF-SAW-100", $"Template YFT not found: '{_templateYftPath}'.", _templateYftPath);
            throw new FileNotFoundException($"Template YFT not found: '{_templateYftPath}'");
        }

        Directory.CreateDirectory(outputDirectory);
        var name = outputName ?? vehicle.Name;

        // 1. Read the template into a fresh fragment (never the IR reader — we want
        //    a clean, unmodified template copy).
        var template = LoadTemplate(report);
        var fragment = template.Fragment ?? throw new InvalidOperationException("Template has no fragment.");
        var drawable = fragment.Drawable ?? throw new InvalidOperationException("Template has no drawable.");
        var skeleton = drawable.Skeleton ?? throw new InvalidOperationException("Template has no skeleton.");

        var rig = vehicle.Extras.TryGetValue("v.rig", out var rigObj) && rigObj is VBoneRig r ? r : null;
        if (rig is null)
        {
            report.Warn("VF-SAW-300", "No rig on the IR (RigBuild not run?); geometry binds to template bones by name only.");
        }

        // 2. Fit the SA model to the template's scale and ground reference, then patch
        //    the skeleton: wheel bones go to the SA wheel positions, hinge bones to the
        //    SA hinge origins, light bones onto the SA lamps.
        var world = ComputeWorldByIndex(vehicle);
        var fit = ComputeFit(vehicle, skeleton, rig, world);
        var placed = CollectMeshes(vehicle, rig, world);
        PatchSkeleton(vehicle, skeleton, rig, fit, world, placed, report);

        // 3. Replace the geometry of every LOD with the IR meshes (model space, skinned
        //    to the template bone each part maps to), and fill the wheel drawable.
        var triangles = ReplaceGeometry(vehicle, drawable, placed, fit, report);
        ReplaceWheels(vehicle, fragment, rig, world, fit, report);
        var damagedParts = WriteDamage
            ? ReplaceDamage(vehicle, fragment, drawable, rig, world, fit, report)
            : 0;
        if (!WriteDamage)
        {
            report.Info("VF-SAW-320",
                "Damage geometry not written (setting damage=off): the fragment has no native per-part damage slot.");
        }

        // 4. Replace the shader set from the IR materials (MaterialMap shader roles).
        //    The fragment's physics children (wheels, hubs, glass shards) keep their
        //    template geometry: their shader ids must be remapped into the new set,
        //    or CodeWalker/the game dereference a null shader (crash, verified M5).
        var shaderCount = ReplaceShaders(vehicle, drawable, fragment, report);

        // 4b. M8 tuning: each mod part becomes its own drawable in the fragment's
        //     DrawableArray — the game toggles these by the carcols modkit entries.
        var modCount = WriteModParts(vehicle, fragment, drawable, report);
        if (modCount == 0)
        {
            report.Info("VF-SAW-322", "No mod parts written (tuning off, or no harnessed/synthesized parts).");
        }

        // 5. Bounding boxes of the drawable: recompute from the new geometry.
        UpdateBounds(drawable, report);

        // 6. Write the .yft (Legacy 162; this CodeWalker build writes legacy only).
        var yftBytes = new YftFile { Fragment = fragment }.Save();
        var yftPath = Path.Combine(outputDirectory, name + ".yft");
        File.WriteAllBytes(yftPath, yftBytes);
        report.Info("VF-SAW-310", $"Wrote {yftBytes.Length} bytes to '{yftPath}' ({skeleton.Bones?.Items?.Length ?? 0} bones, {shaderCount} shaders).", yftPath);

        // 7. The .ytd: build a fresh dictionary from the IR textures. The neutral
        //    normal/spec maps are added first: the shaders that carry an SA diffuse
        //    point at them instead of the V body maps.
        EnsureNeutralTextures(vehicle, report);
        string? ytdPath = null;
        if (vehicle.Textures.Count > 0)
        {
            var ytdBytes = BuildYtd(vehicle, report);
            ytdPath = Path.Combine(outputDirectory, name + ".ytd");
            File.WriteAllBytes(ytdPath, ytdBytes);
            report.Info("VF-SAW-311", $"Wrote {ytdBytes.Length} bytes to '{ytdPath}' ({vehicle.Textures.Count} textures).", ytdPath);
        }
        else
        {
            report.Warn("VF-SAW-301", "The IR has no textures; no .ytd written. The vehicle will render untextured.", vehicle.Name);
        }

        return new WriteResult(yftPath, ytdPath, skeleton.Bones?.Items?.Length ?? 0, triangles, vehicle.Textures.Count);
    }

    // ---- template ----

    private YftFile LoadTemplate(Report report)
    {
        var bytes = File.ReadAllBytes(_templateYftPath);
        var (entry, data, version) = ResourceFile.ReadVersioned(bytes, YftReader.LegacyVersion);
        if (version is { } v && v != YftReader.LegacyVersion && v != EnhancedConverter.EnhancedYftVersion)
        {
            report.Warn("VF-SAW-302", $"Template resource version {v} is neither Legacy (162) nor Enhanced (171); attempting Legacy read.", _templateYftPath);
        }

        var yft = new YftFile();
        yft.Load(data, entry);
        return yft;
    }

    // ---- skeleton ----

    /// <summary>How the SA model is fitted into the template's frame: uniform scale, then offset.</summary>
    private sealed record Fit(float Scale, Vector3 Offset)
    {
        public static readonly Fit Identity = new(1f, Vector3.Zero);

        public Vector3 Apply(Vector3 saModelPosition) => saModelPosition * Scale + Offset;
    }

    private static readonly string[] WheelBoneNames = ["wheel_lf", "wheel_rf", "wheel_lr", "wheel_rr"];

    /// <summary>
    /// The template's wheel layout is the reference for the ground and the axle height: the
    /// SA wheel centres are translated onto the template's wheel centres. The scale stays 1.
    /// </summary>
    private static Fit ComputeFit(Vehicle vehicle, Skeleton skeleton, VBoneRig? rig, Matrix4x4[] world)
    {
        var bones = skeleton.Bones?.Items;
        if (rig is null || bones is null || WheelBoneNames.Any(n => !rig.WheelPositions.ContainsKey(n)))
        {
            return Fit.Identity;
        }

        var templateWheels = new Dictionary<string, SharpDX.Vector3>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < bones.Length; i++)
        {
            if (bones[i].Name is { } name && WheelBoneNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                templateWheels[name] = AbsoluteTranslation(bones, i);
            }
        }

        if (templateWheels.Count != WheelBoneNames.Length)
        {
            return Fit.Identity;
        }

        var saFront = (rig.WheelPositions["wheel_lf"] + rig.WheelPositions["wheel_rf"]) / 2f;
        var saRear = (rig.WheelPositions["wheel_lr"] + rig.WheelPositions["wheel_rr"]) / 2f;
        var tplFront = (templateWheels["wheel_lf"] + templateWheels["wheel_rf"]) / 2f;
        var tplRear = (templateWheels["wheel_lr"] + templateWheels["wheel_rr"]) / 2f;

        // SA units are metres and SA cars are life-size next to a V ped: keep the scale at 1.
        // (Shrinking to the template's wheelbase made long cars up to 25% too small, so the
        // seated ped's head rose through the roof.) Only the wheel centres are aligned.
        const float scale = 1f;
        var saCentre = (saFront + saRear) / 2f * scale;
        var tplCentre = new Vector3((tplFront.X + tplRear.X) / 2f, (tplFront.Y + tplRear.Y) / 2f, (tplFront.Z + tplRear.Z) / 2f);
        var offset = new Vector3(0f, tplCentre.Y - saCentre.Y, tplCentre.Z - saCentre.Z);
        return new Fit(scale, offset);
    }

    /// <summary>
    /// Wheels and the hinged panels are positioned by the skeleton. Wheel bones move to
    /// the SA wheel positions; door/bonnet/boot bones move to the SA hinge origin (the SA
    /// frame origin IS the hinge), otherwise the panel would swing about the template's
    /// hinge and leave a gap; the light bones (corona and emissive anchors) move onto the
    /// SA lamps. Children of a moved bone follow it.
    /// </summary>
    private static void PatchSkeleton(
        Vehicle vehicle,
        Skeleton skeleton,
        VBoneRig? rig,
        Fit fit,
        Matrix4x4[] world,
        List<PlacedMesh> placed,
        Report report)
    {
        if (rig is null)
        {
            return;
        }

        var bones = skeleton.Bones?.Items;
        if (bones is null)
        {
            return;
        }

        var indexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < bones.Length; i++)
        {
            if (bones[i].Name is { } boneName)
            {
                indexByName.TryAdd(boneName, i);
            }
        }

        // Moves a bone to a model-space position; its children follow (a door carries its window and handle bones).
        bool MoveTo(string name, Vector3 target)
        {
            if (!indexByName.TryGetValue(name, out var index))
            {
                return false;
            }

            var bone = bones[index];
            var target3 = new SharpDX.Vector3(target.X, target.Y, target.Z);
            if (bone.ParentIndex >= 0 && bone.ParentIndex < bones.Length)
            {
                // Local translation such that parentRotation * local + parentPosition = target.
                var (parentPosition, parentRotation) = WorldOf(bones, bone.ParentIndex);
                var inverse = parentRotation;
                inverse.Invert();
                bone.Translation = SharpDX.Vector3.Transform(target3 - parentPosition, inverse);
            }
            else
            {
                bone.Translation = target3;
            }

            bone.Scale = new SharpDX.Vector3(1, 1, 1);
            return true;
        }

        // The template's own seat layout: the rear seats and the steering wheel keep their
        // template offsets from the front seat.
        Vector3? TemplatePosition(string name)
        {
            if (!indexByName.TryGetValue(name, out var i))
            {
                return null;
            }

            var p = AbsoluteTranslation(bones, i);
            return new Vector3(p.X, p.Y, p.Z);
        }

        var tplSeatFront = TemplatePosition("seat_dside_f");
        var tplSeatRear = TemplatePosition("seat_dside_r");
        var tplSteering = TemplatePosition("steeringwheel");

        // Wheels (and the hubs that sit on them).
        var wheels = 0;
        foreach (var (wheelName, saPosition) in rig.WheelPositions)
        {
            var target = fit.Apply(saPosition);
            if (MoveTo(wheelName, target))
            {
                wheels++;
            }

            MoveTo(wheelName.Replace("wheel_", "hub_", StringComparison.OrdinalIgnoreCase), target);
        }

        // Hinges: the SA frame origin of each door/bonnet/boot.
        var hinges = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in vehicle.Parts)
        {
            var isHinged = part.SemanticTag is SemanticTag.DoorFrontLeft or SemanticTag.DoorFrontRight
                or SemanticTag.DoorRearLeft or SemanticTag.DoorRearRight or SemanticTag.Bonnet or SemanticTag.Boot;
            if (!isHinged || part.BoneIndex < 0 || part.BoneIndex >= vehicle.Skeleton.Count)
            {
                continue;
            }

            var saName = vehicle.Skeleton[part.BoneIndex].Name;
            var vBone = rig.BoneMap.GetValueOrDefault(saName, saName);
            if (!seen.Add(vBone))
            {
                continue;
            }

            var origin = world[part.BoneIndex].Translation;
            if (MoveTo(vBone, fit.Apply(origin)))
            {
                hinges++;
            }
        }

        // Lights: the centroid of each lamp's emissive geometry.
        var lamps = ComputeLampCentroids(placed, fit);
        var lampBones = 0;
        foreach (var side in new[] { "l", "r" })
        {
            if (lamps.TryGetValue("headlight_" + side, out var head))
            {
                lampBones += MoveTo("headlight_" + side, head) ? 1 : 0;
                lampBones += MoveTo("indicator_" + side + "f", head) ? 1 : 0;
            }

            if (lamps.TryGetValue("taillight_" + side, out var tail))
            {
                lampBones += MoveTo("taillight_" + side, tail) ? 1 : 0;
                lampBones += MoveTo("reversinglight_" + side, tail) ? 1 : 0;
                lampBones += MoveTo("brakelight_" + side, tail) ? 1 : 0;
                lampBones += MoveTo("indicator_" + side + "r", tail) ? 1 : 0;
            }
        }

        // Seats and steering: the SA "ped_frontseat" frame is the front-seat anchor
        // dummy. The driver/passenger seat and steering wheel bones follow it (the
        // template's positions would seat the driver where the sultan's seat is —
        // visibly wrong inside a different body).
        var seatBones = 0;
        var seatAnchorIndex = -1;
        for (var i = 0; i < vehicle.Skeleton.Count; i++)
        {
            if (vehicle.Skeleton[i].Name.Contains("ped_frontseat", StringComparison.OrdinalIgnoreCase))
            {
                seatAnchorIndex = i;
                break;
            }
        }

        if (seatAnchorIndex >= 0)
        {
            // "ped_frontseat" is the PASSENGER seat (x > 0, the driver is its mirror image);
            // V's driver seat is on the left (x < 0). Calibrated on the stock sultan: the V
            // seat bone sits ~0.11 inboard of, ~0.09 behind and ~0.03 below the SA anchor.
            var anchor = fit.Apply(world[seatAnchorIndex].Translation);
            var seatX = MathF.Max(MathF.Abs(anchor.X) - 0.11f, 0.25f);
            var seatY = anchor.Y - 0.09f;
            var seatZ = anchor.Z - 0.03f;
            var roof = CabinRoofZ(placed, fit, seatX, seatY);
            if (roof is { } roofZ)
            {
                // Low roofs (sports cars) would push the seated ped's head through the metal.
                seatZ = MathF.Min(seatZ, roofZ - MinSeatHeadroom);
            }

            var driver = new Vector3(-seatX, seatY, seatZ);
            var passenger = new Vector3(seatX, seatY, seatZ);
            report.Info("VF-SAW-317",
                $"Driver seat at {driver.X:F2}/{driver.Y:F2}/{driver.Z:F2} (left-hand drive), roof {(roof is { } r ? r.ToString("F2") : "n/a")}.");
            seatBones += MoveTo("seat_dside_f", driver) ? 1 : 0;
            seatBones += MoveTo("seat_pside_f", passenger) ? 1 : 0;
            if (tplSeatFront is { } front)
            {
                if (tplSeatRear is { } rear)
                {
                    var rearOffset = new Vector3(0f, rear.Y - front.Y, rear.Z - front.Z);
                    seatBones += MoveTo("seat_dside_r", driver + rearOffset) ? 1 : 0;
                    seatBones += MoveTo("seat_pside_r", passenger + rearOffset) ? 1 : 0;
                }

                if (tplSteering is { } steering)
                {
                    seatBones += MoveTo("steeringwheel", driver + new Vector3(steering.X - front.X, steering.Y - front.Y, steering.Z - front.Z)) ? 1 : 0;
                }
            }
        }

        skeleton.BuildTransformations();
        report.Info("VF-SAW-312",
            $"Fitted the SA model (scale {fit.Scale:F3}, offset {fit.Offset.X:F2}/{fit.Offset.Y:F2}/{fit.Offset.Z:F2}); moved {wheels} wheel, {hinges} hinge, {lampBones} light and {seatBones} seat bones.");
        if (wheels == 0)
        {
            report.Warn("VF-SAW-303", "No wheel bones matched the SA wheel positions; the template's skeleton is kept as-is.");
        }
    }

    /// <summary>
    /// Which light bone a vertex of an emissive (SA marker-colour) mesh belongs to:
    /// front meshes drive the headlights, rear meshes the tail lights, split by X sign.
    /// </summary>
    private static string LampBoneName(Vector3 fittedPosition, bool frontMesh) =>
        (frontMesh ? "headlight_" : "taillight_") + (fittedPosition.X < 0f ? "l" : "r");

    private static IEnumerable<int> ReferencedVertices(Mesh mesh)
    {
        var seen = new HashSet<int>();
        foreach (var index in mesh.Indices)
        {
            if (index >= 0 && index < mesh.Positions.Count && seen.Add(index))
            {
                yield return index;
            }
        }
    }

    private static Dictionary<string, Vector3> ComputeLampCentroids(List<PlacedMesh> placed, Fit fit)
    {
        var sums = new Dictionary<string, (Vector3 Sum, int Count)>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in placed.Where(p => p.IsLight))
        {
            var points = ReferencedVertices(item.Mesh)
                .Select(i => fit.Apply(Vector3.Transform(item.Mesh.Positions[i], item.World)))
                .ToList();
            if (points.Count == 0)
            {
                continue;
            }

            var frontMesh = points.Average(p => p.Y) > 0f;
            foreach (var p in points)
            {
                var key = LampBoneName(p, frontMesh);
                sums[key] = sums.TryGetValue(key, out var s) ? (s.Sum + p, s.Count + 1) : (p, 1);
            }
        }

        return sums.ToDictionary(kv => kv.Key, kv => kv.Value.Sum / kv.Value.Count, StringComparer.OrdinalIgnoreCase);
    }
    private const float MinSeatHeadroom = 0.9f;

    /// <summary>The highest fitted vertex above the front seats (the roof line over the driver), or null.</summary>
    private static float? CabinRoofZ(List<PlacedMesh> placed, Fit fit, float seatX, float seatY)
    {
        var top = float.MinValue;
        foreach (var item in placed)
        {
            foreach (var i in ReferencedVertices(item.Mesh))
            {
                var p = fit.Apply(Vector3.Transform(item.Mesh.Positions[i], item.World));
                if (MathF.Abs(p.X) <= seatX + 0.3f && MathF.Abs(p.Y - seatY) <= 0.4f && p.Z > top)
                {
                    top = p.Z;
                }
            }
        }

        return top > float.MinValue ? top : null;
    }

    /// <summary>World position of a bone: each ancestor's rotation turns the translations below it (as the game does).</summary>
    private static SharpDX.Vector3 AbsoluteTranslation(CodeWalker.GameFiles.Bone[] bones, int index) =>
        WorldOf(bones, index).Position;

    private static (SharpDX.Vector3 Position, SharpDX.Quaternion Rotation) WorldOf(CodeWalker.GameFiles.Bone[] bones, int index)
    {
        var chain = new List<CodeWalker.GameFiles.Bone>();
        var current = bones[index];
        while (current is not null && chain.Count < 128)
        {
            chain.Add(current);
            current = current.ParentIndex >= 0 && current.ParentIndex < bones.Length ? bones[current.ParentIndex] : null;
        }

        var position = SharpDX.Vector3.Zero;
        var rotation = SharpDX.Quaternion.Identity;
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            position += SharpDX.Vector3.Transform(chain[i].Translation, rotation);
            rotation *= chain[i].Rotation;
        }

        return (position, rotation);
    }

    private static Matrix4x4[] ComputeWorldByIndex(Vehicle vehicle)
    {
        var count = vehicle.Skeleton.Count;
        var world = new Matrix4x4[count];
        var done = new bool[count];

        Matrix4x4 World(int i, int depth)
        {
            if (i < 0 || i >= count || depth > 128)
            {
                return Matrix4x4.Identity;
            }

            if (!done[i])
            {
                var bone = vehicle.Skeleton[i];
                world[i] = bone.LocalTransform * World(bone.ParentIndex, depth + 1);
                done[i] = true;
            }

            return world[i];
        }

        for (var i = 0; i < count; i++)
        {
            World(i, 0);
        }

        return world;
    }

    // ---- geometry ----

    /// <summary>An IR mesh with the SA frame world matrix that places it in model space and its target V bone.</summary>
    private sealed record PlacedMesh(Mesh Mesh, Matrix4x4 World, string VBone, bool IsLight = false);

    private static bool IsWheelTag(SemanticTag tag) =>
        tag is SemanticTag.Wheel or SemanticTag.WheelFrontLeft or SemanticTag.WheelFrontRight
            or SemanticTag.WheelRearLeft or SemanticTag.WheelRearRight;

    /// <summary>
    /// The one wheel mesh the game instances on every wheel: the shared "wheel" frame, or, for
    /// models that ship an explicit wheel_xx frame instead (e.g. only wheel_rf), that frame.
    /// </summary>
    private static Part? FindWheelPart(Vehicle vehicle)
    {
        bool HasMesh(Part p) => p.State == PartState.Intact
            && p.BoneIndex >= 0 && p.BoneIndex < vehicle.Skeleton.Count
            && p.Meshes.Any(m => m.LodLevel == 0 && m.Positions.Count > 0 && m.Indices.Count >= 3);

        foreach (var tag in new[] { SemanticTag.Wheel, SemanticTag.WheelFrontLeft, SemanticTag.WheelFrontRight, SemanticTag.WheelRearLeft, SemanticTag.WheelRearRight })
        {
            var part = vehicle.Parts.FirstOrDefault(p => p.SemanticTag == tag && HasMesh(p));
            if (part is not null)
            {
                return part;
            }
        }

        return null;
    }

    /// <summary>
    /// All renderable IR meshes: intact, highest-detail parts only. Mesh positions are
    /// frame-local in the IR, so each carries its frame's world matrix. The wheel frames are
    /// excluded: the wheel is one mesh the game instances on all four wheels, so it goes
    /// into the wheel drawable instead (see ReplaceWheels).
    /// </summary>
    private static List<PlacedMesh> CollectMeshes(Vehicle vehicle, VBoneRig? rig, Matrix4x4[] world)
    {
        var placed = new List<PlacedMesh>();
        foreach (var part in vehicle.Parts)
        {
            if (part.State != PartState.Intact || part.BoneIndex < 0 || part.BoneIndex >= vehicle.Skeleton.Count
                || IsWheelTag(part.SemanticTag)
                || part.ModSlot != IrModSlot.None) // M8: mod parts go to their own drawables, not the body
            {
                continue;
            }

            var boneName = vehicle.Skeleton[part.BoneIndex].Name;
            var vBone = rig?.BoneMap.GetValueOrDefault(boneName, boneName) ?? boneName;
            foreach (var mesh in part.Meshes.Where(m => m.LodLevel == 0 && m.Positions.Count > 0 && m.Indices.Count >= 3))
            {
                var isLight = mesh.MaterialIndex >= 0 && mesh.MaterialIndex < vehicle.Materials.Count
                    && vehicle.Materials[mesh.MaterialIndex].Role == MaterialRole.Light;
                placed.Add(new PlacedMesh(mesh, world[part.BoneIndex], vBone, isLight));
            }
        }

        return placed;
    }
    private static DrawableModel[]?[] LodModelSets(FragDrawable drawable) =>
    [
        drawable.DrawableModels?.High,
        drawable.DrawableModels?.Med,
        drawable.DrawableModels?.Low,
        drawable.DrawableModels?.VLow,
    ];

    /// <summary>M7 task 3: decimate the placed meshes for a lower LOD level.</summary>
    private static List<PlacedMesh> DecimatePlaced(List<PlacedMesh> placed, float ratio, Report report)
    {
        var decimated = new List<PlacedMesh>(placed.Count);
        foreach (var entry in placed)
        {
            var target = Math.Max(4, (int)(entry.Mesh.Indices.Count / 3 * ratio));
            var lodMesh = QuadricDecimator.Decimate(entry.Mesh, target);
            decimated.Add(entry with { Mesh = lodMesh });
        }

        report.Info("VF-LOD-301",
            $"LOD geometry decimated to {ratio:P0} of High ({placed.Sum(p => p.Mesh.Indices.Count / 3)} -> {decimated.Sum(p => p.Mesh.Indices.Count / 3)} triangles).");
        return decimated;
    }

    /// <summary>Triangle budget per LOD level (High=1, Med~0.6, Low~0.3, VLow~0.12).</summary>
    private static float LodTriangleRatio(int lodIndex) => lodIndex switch
    {
        1 => 0.6f,
        2 => 0.3f,
        _ => 0.12f,
    };

    private static DrawableModel? PickTargetModel(DrawableModel[]? models) =>
        models?.FirstOrDefault(m => m?.Geometries is not null && m.BoneIndex == 0)
        ?? models?.FirstOrDefault(m => m?.Geometries is not null);

    /// <summary>
    /// The template geometry that uses each shader name, so rebuilt geometries inherit the
    /// vertex declaration (and bone palette) that shader expects. Must run before the
    /// template geometry is replaced.
    /// </summary>
    private static Dictionary<string, DrawableGeometry> TemplateGeometryByShader(FragDrawable drawable)
    {
        var result = new Dictionary<string, DrawableGeometry>(StringComparer.OrdinalIgnoreCase);
        var shaders = drawable.ShaderGroup?.Shaders?.data_items ?? [];
        foreach (var model in drawable.DrawableModels?.High ?? [])
        {
            foreach (var geometry in model?.Geometries ?? [])
            {
                if (geometry?.VertexBuffer?.Info is null || geometry.ShaderID >= shaders.Length || shaders[geometry.ShaderID] is null)
                {
                    continue;
                }

                result.TryAdd(YftReader.ResolveShaderName(shaders[geometry.ShaderID].Name), geometry);
            }
        }

        return result;
    }

    private static DrawableGeometry? FindByShaderName(Dictionary<string, DrawableGeometry> byName, string? shaderName)
    {
        if (shaderName is null)
        {
            return null;
        }

        if (byName.TryGetValue(shaderName, out var exact))
        {
            return exact;
        }

        // vehicle_paint2 -> any vehicle_paint*: same family, same vertex needs.
        var family = shaderName.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        return byName.FirstOrDefault(kv => kv.Key.StartsWith(family, StringComparison.OrdinalIgnoreCase)).Value;
    }

    /// <summary>
    /// Replaces the geometry of every LOD level with the SA meshes. The template's body
    /// is one skinned model on the root bone: all IR meshes are merged into it per
    /// material, moved into model space, and each vertex is bound to the template bone
    /// its part maps to. Lower LODs carry the same meshes: the template's own LOD
    /// geometry would otherwise keep shader ids from the shader set that is replaced.
    /// </summary>
    private static int ReplaceGeometry(Vehicle vehicle, FragDrawable drawable, List<PlacedMesh> placed, Fit fit, Report report)
    {
        var bones = drawable.Skeleton?.Bones?.Items;
        if (bones is null || placed.Count == 0)
        {
            report.Warn("VF-SAW-304", "No IR geometry or no template skeleton; output equals the template.", vehicle.Name);
            return 0;
        }

        var boneIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < bones.Length; i++)
        {
            if (bones[i].Name is { } boneName)
            {
                boneIndexByName.TryAdd(boneName, i);
            }
        }

        var templateByShader = TemplateGeometryByShader(drawable);
        var fallbackTemplate = PickTargetModel(drawable.DrawableModels?.High)?.Geometries?.FirstOrDefault();
        if (fallbackTemplate?.VertexBuffer?.Info is null)
        {
            report.Error("VF-SAW-102", "Template has no vertex declaration to inherit.", drawable.Name);
            return 0;
        }

        var geometryShader = new Dictionary<DrawableGeometry, string>(ReferenceEqualityComparer.Instance);
        var unmapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var highTriangles = 0;
        var lodIndex = 0;
        foreach (var models in LodModelSets(drawable))
        {
            var target = PickTargetModel(models);
            if (target is null)
            {
                lodIndex++;
                continue;
            }

            // M7 task 3: lower LODs carry DECIMATED geometry (quadric error
            // metrics), not the High meshes repeated. Budget per LOD level
            // from the High triangle count (V ratios ~60%/30%/12%).
            var lodMeshes = lodIndex == 0
                ? placed
                : DecimatePlaced(placed, LodTriangleRatio(lodIndex), report);

            var newGeometries = new List<DrawableGeometry>();
            foreach (var group in lodMeshes.GroupBy(p => p.Mesh.MaterialIndex).OrderBy(g => g.Key))
            {
                var shaderName = ShaderRoleOf(vehicle, group.Key);
                var template = FindByShaderName(templateByShader, shaderName) ?? fallbackTemplate;

                foreach (var chunk in ChunkByVertexLimit(group.ToList()))
                {
                    var geometry = BuildGeometry(chunk, template, boneIndexByName, fit, drawable, unmapped, report);
                    if (geometry is null)
                    {
                        continue;
                    }

                    if (shaderName is not null)
                    {
                        geometryShader[geometry] = ShaderKey(shaderName, vehicle.Materials[group.Key]);
                    }

                    newGeometries.Add(geometry);
                }
            }

            if (newGeometries.Count > 0)
            {
                AssignGeometries(target, newGeometries);
                if (lodIndex == 0)
                {
                    highTriangles = newGeometries.Sum(g => (int)g.TrianglesCount);
                }
            }

            lodIndex++;
        }

        vehicle.Extras["v.geometryShader"] = geometryShader;

        foreach (var name in unmapped)
        {
            report.Info("VF-SAW-308", $"SA part bound to template bone 0: no matching bone/palette entry for '{name}'.", name);
        }

        report.Info("VF-SAW-313", $"Replaced geometry from {placed.Count} IR meshes, {highTriangles} triangles in the High LOD, scale {fit.Scale:F3}.");
        if (highTriangles == 0)
        {
            report.Warn("VF-SAW-304", "No IR geometry could be written; output equals the template.", vehicle.Name);
        }

        return highTriangles;
    }

    /// <summary>
    /// The V shader for an IR material, resolved by material INDEX: SA material names repeat
    /// across roles (the same "vehiclegrunge256" is primary paint in one slot and secondary
    /// in the next), so a by-name lookup would give every duplicate the last role.
    /// </summary>
    private static string? ShaderRoleOf(Vehicle vehicle, int materialIndex)
    {
        if (vehicle.Extras.TryGetValue("v.shaderByIndex", out var obj) && obj is string[] byIndex
            && materialIndex >= 0 && materialIndex < byIndex.Length)
        {
            return byIndex[materialIndex];
        }

        var material = materialIndex >= 0 && materialIndex < vehicle.Materials.Count ? vehicle.Materials[materialIndex] : null;
        return material is not null
            && vehicle.Extras.TryGetValue("v.shaderMap", out var mapObj) && mapObj is Dictionary<string, string> map
            && map.TryGetValue(material.Name, out var shader)
            ? shader
            : null;
    }

    /// <summary>Shaders whose diffuse is the SA texture; the others keep the stock V textures (glass, tyres, paint).</summary>
    private static bool UsesSaDiffuse(string role) =>
        role.Equals("vehicle_mesh", StringComparison.OrdinalIgnoreCase)
        || role.Equals("vehicle_lightsemissive", StringComparison.OrdinalIgnoreCase)
        || role.Equals("vehicle_interior2", StringComparison.OrdinalIgnoreCase)
        || role.Equals("vehicle_tire", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The texture parameter slots that carry a normal / specular / detail map. SA models
    /// have no normal maps, so a shader cloned for an SA diffuse must not keep the V body
    /// maps: they are laid out for V's UVs and turn the SA surfaces into speckled
    /// reflective noise (verified M5). They are replaced by the neutral maps below.
    ///
    /// The hashes are CodeWalker's shader parameter hashes (from its ShaderParamNames
    /// enum, verified against the stock sultan's vehicle shaders):
    ///   4059966321 DiffuseSampler, 1186448975 the normal/bump map,
    ///   1619499462 the specular map, 2124031998 the mud/dirt map.
    /// </summary>
    private const uint ParamDiffuse = 4059966321;
    private const uint ParamNormal = 1186448975;
    private const uint ParamSpec = 1619499462;
    private const uint ParamDirt = 2124031998;
    private const uint ParamDamage = 3579349756;

    private const string NeutralNormalName = "vf_neutral_normal";
    private const string NeutralSpecName = "vf_neutral_spec";
    private const string NeutralDirtName = "vf_neutral_dirt";
    private const string NeutralDamageName = "vf_neutral_damage";

    /// <summary>
    /// Neutral maps written into the YTD so a shader with an SA diffuse has no body
    /// normal/spec maps: the normal is flat (128,128,255) and the spec is matte grey.
    /// </summary>
    private static void EnsureNeutralTextures(Vehicle vehicle, Report report)
    {
        if (vehicle.Textures.Any(t => t.Name.Equals(NeutralNormalName, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        // Flat tangent-space normal: (0.5, 0.5, 1.0).
        var normal = new byte[8 * 8 * 4];
        for (var i = 0; i < 8 * 8; i++)
        {
            normal[i * 4] = 128;
            normal[i * 4 + 1] = 128;
            normal[i * 4 + 2] = 255;
            normal[i * 4 + 3] = 255;
        }

        // Matte specular.
        var spec = new byte[8 * 8 * 4];
        for (var i = 0; i < 8 * 8; i++)
        {
            spec[i * 4] = 64;
            spec[i * 4 + 1] = 64;
            spec[i * 4 + 2] = 64;
            spec[i * 4 + 3] = 255;
        }

        // Neutral dirt: black = zero dirt coverage (the game adds dirt via
        // dirtLevel over time; SA vehicles start clean, and the map's value
        // scales the dirt texture's visibility).
        var dirt = new byte[8 * 8 * 4];
        for (var i = 0; i < 8 * 8; i++)
        {
            dirt[i * 4] = 0;
            dirt[i * 4 + 1] = 0;
            dirt[i * 4 + 2] = 0;
            dirt[i * 4 + 3] = 255;
        }

        // Neutral damage: white = undamaged (the damage map encodes dent
        // deformation/damage; a plain un-damaged sheet is a constant).
        var damage = new byte[8 * 8 * 4];
        for (var i = 0; i < 8 * 8; i++)
        {
            damage[i * 4] = 255;
            damage[i * 4 + 1] = 255;
            damage[i * 4 + 2] = 255;
            damage[i * 4 + 3] = 255;
        }

        vehicle.AddTexture(new IrTexture
        {
            Name = NeutralNormalName,
            Width = 8,
            Height = 8,
            Format = VehicleForge.Core.Ir.TextureFormat.Rgba8,
            Pixels = normal,
            IsGenerated = true,
        });
        vehicle.AddTexture(new IrTexture
        {
            Name = NeutralSpecName,
            Width = 8,
            Height = 8,
            Format = VehicleForge.Core.Ir.TextureFormat.Rgba8,
            Pixels = spec,
            IsGenerated = true,
        });
        vehicle.AddTexture(new IrTexture
        {
            Name = NeutralDirtName,
            Width = 8,
            Height = 8,
            Format = VehicleForge.Core.Ir.TextureFormat.Rgba8,
            Pixels = dirt,
            IsGenerated = true,
        });
        vehicle.AddTexture(new IrTexture
        {
            Name = NeutralDamageName,
            Width = 8,
            Height = 8,
            Format = VehicleForge.Core.Ir.TextureFormat.Rgba8,
            Pixels = damage,
            IsGenerated = true,
        });
        report.Info("VF-SAW-318", "Added the neutral normal/spec/dirt/damage maps for the SA surfaces.");
    }

    private static void AssignGeometries(DrawableModel target, List<DrawableGeometry> geometries)
    {
        target.Geometries = geometries.ToArray();
        target.GeometriesCount1 = (ushort)geometries.Count;
        target.GeometriesCount2 = (ushort)geometries.Count;
        target.GeometriesCount3 = (ushort)geometries.Count;
        target.ShaderMapping = geometries.Select(g => g.ShaderID).ToArray();
        target.BoundsData = BuildBoundsData(geometries);
    }

    /// <summary>
    /// The SA wheel is ONE mesh (the shared "wheel" frame, or the single wheel_xx frame some models ship) the game instances on all four wheels; V does the same
    /// with the wheel_lf child drawable (the other wheel children are empty). The SA wheel,
    /// scaled with the body, goes into that drawable centred on its bone and oriented as the
    /// left-hand wheel (see the turn below).
    /// </summary>
    private static void ReplaceWheels(Vehicle vehicle, FragType fragment, VBoneRig? rig, Matrix4x4[] world, Fit fit, Report report)
    {
        var wheelPart = FindWheelPart(vehicle);
        var bones = fragment.Drawable?.Skeleton?.Bones?.Items;
        var wheelBone = bones?.FirstOrDefault(b => string.Equals(b.Name, "wheel_lf", StringComparison.OrdinalIgnoreCase));
        if (wheelPart is null || wheelBone is null)
        {
            report.Warn("VF-SAW-316", "No SA wheel mesh or no wheel_lf bone; the wheels keep the template's drawable.", vehicle.Name);
            return;
        }

        FragDrawable? wheelDrawable = null;
        foreach (var lod in new[] { fragment.PhysicsLODGroup?.PhysicsLOD1, fragment.PhysicsLODGroup?.PhysicsLOD2, fragment.PhysicsLODGroup?.PhysicsLOD3 })
        {
            wheelDrawable = lod?.Children?.data_items?
                .FirstOrDefault(c => c?.BoneTag == wheelBone.Tag && c.Drawable1?.DrawableModels is not null)?.Drawable1;
            if (wheelDrawable is not null)
            {
                break;
            }
        }

        var template = wheelDrawable is null ? null : PickTargetModel(wheelDrawable.DrawableModels?.High)?.Geometries?.FirstOrDefault();
        if (wheelDrawable is null || template?.VertexBuffer?.Info is null)
        {
            report.Warn("VF-SAW-316", "The template has no wheel_lf drawable to fill; the wheels keep the template's meshes.", vehicle.Name);
            return;
        }

        // The SA mesh is the right-hand wheel and the V drawable is the left-hand one: the shared
        // "wheel" frame and a right-hand wheel frame are turned 180 degrees, a left-hand one is not.
        var frameRotation = world[wheelPart.BoneIndex];
        frameRotation.Translation = Vector3.Zero;
        var turn = wheelPart.SemanticTag switch
        {
            SemanticTag.Wheel => Matrix4x4.CreateRotationZ(MathF.PI),
            SemanticTag.WheelFrontRight or SemanticTag.WheelRearRight => frameRotation * Matrix4x4.CreateRotationZ(MathF.PI),
            _ => frameRotation,
        };

        var placed = wheelPart.Meshes
            .Where(m => m.LodLevel == 0 && m.Positions.Count > 0 && m.Indices.Count >= 3)
            .Select(m => new PlacedMesh(m, turn, "wheel_lf"))
            .ToList();
        var wheelFit = new Fit(fit.Scale, Vector3.Zero);
        var geometryShader = vehicle.Extras.TryGetValue("v.geometryShader", out var gsObj)
            && gsObj is Dictionary<DrawableGeometry, string> gs ? gs : [];
        var wheelShaders = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var unmapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var built = 0;
        foreach (var models in LodModelSets(wheelDrawable))
        {
            var target = PickTargetModel(models);
            if (target is null)
            {
                continue;
            }

            var geometries = new List<DrawableGeometry>();
            foreach (var group in placed.GroupBy(p => p.Mesh.MaterialIndex).OrderBy(g => g.Key))
            {
                // The game draws the wheel child with the vehicle_tire shader ONLY:
                // every stock vehicle and every known mod uses vehicle_tire for every
                // wheel geometry (tyre, rim, hub). A wheel part on another shader
                // (vehicle_mesh / vehicle_interior2) is not drawn at all in-game, which
                // is why the rims and hubs were invisible (verified M5: the stock sultan
                // and 10 reference mod cars all use vehicle_tire for the whole wheel).
                foreach (var chunk in ChunkByVertexLimit(group.ToList()))
                {
                    var geometry = BuildGeometry(chunk, template, [], wheelFit, wheelDrawable, unmapped, report);
                    if (geometry is null)
                    {
                        continue;
                    }

                    var key = WheelShaderKey(vehicle.Materials[group.Key]);
                    geometryShader[geometry] = key;
                    wheelShaders[key] = vehicle.Materials[group.Key].Textures.Diffuse;
                    geometries.Add(geometry);
                }
            }

            if (geometries.Count > 0)
            {
                AssignGeometries(target, geometries);
                built += geometries.Sum(g => (int)g.TrianglesCount);
            }
        }

        UpdateBounds(wheelDrawable, report, "Wheel drawable");
        vehicle.Extras["v.geometryShader"] = geometryShader;
        vehicle.Extras["v.wheelShaders"] = wheelShaders;
        vehicle.Extras["v.wheelDrawable"] = wheelDrawable;
        report.Info("VF-SAW-316", $"Wheel drawable replaced with the SA wheel ({built} triangles over all LODs).");
    }

    /// <summary>
    /// M7 task 5: damage geometry. SA ships damaged parts as separate frames
    /// (boot_dam, bonnet_dam, ...). V fragments carry the damaged geometry in each
    /// physics child's Drawable2. For every SA damaged part whose V-bone (rig map)
    /// matches a fragment child, the SA damaged mesh is built into that child's
    /// Drawable2 (High LOD; lower LODs keep the same geometry, as the body does).
    /// Parts without a matching child keep the template's damage geometry — never
    /// removed, so detach behaviour stays the game-proven template's own.
    /// </summary>
    private static int ReplaceDamage(Vehicle vehicle, FragType fragment, FragDrawable drawable, VBoneRig? rig, Matrix4x4[] world, Fit fit, Report report)
    {
        var damaged = vehicle.Parts
            .Where(p => p.State == PartState.Damaged
                && p.BoneIndex >= 0 && p.BoneIndex < vehicle.Skeleton.Count
                && p.Meshes.Any(m => m.LodLevel == 0 && m.Positions.Count > 0 && m.Indices.Count >= 3))
            .ToList();
        if (damaged.Count == 0 || fragment.PhysicsLODGroup?.PhysicsLOD1?.Children?.data_items is not { } children)
        {
            report.Info("VF-SAW-317", "No SA damaged parts (or no physics children); damage geometry stays the template's own.");
            return 0;
        }

        var bones = fragment.Drawable?.Skeleton?.Bones?.Items;
        var geometryShader = vehicle.Extras.TryGetValue("v.geometryShader", out var gsObj)
            && gsObj is Dictionary<DrawableGeometry, string> gs ? gs : [];
        var unmapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var built = 0;
        var filled = 0;
        var filledDrawables = new List<FragDrawable>();

        foreach (var part in damaged)
        {
            var boneName = vehicle.Skeleton[part.BoneIndex].Name;

            // Damaged SA frames (boot_dam) are their own bones with no direct map
            // entry: resolve the V bone through the base name (boot), the same way
            // PartClassify classifies them.
            var baseName = FrameNameMap.VariantBaseName(boneName);
            var vBone = rig?.BoneMap.GetValueOrDefault(boneName) is { Length: > 0 } mapped && mapped != boneName
                ? mapped
                : rig?.BoneMap.GetValueOrDefault(baseName) ?? baseName;
            var bone = bones?.FirstOrDefault(b => string.Equals(b.Name, vBone, StringComparison.OrdinalIgnoreCase));
            if (bone is null)
            {
                continue;
            }

            // The child whose BoneTag matches the damaged part's V bone.
            var child = children.FirstOrDefault(c => c?.BoneTag == bone.Tag);
            if (child is null)
            {
                continue;
            }

            // The sultan-style templates ship no Drawable2 and no child geometry:
            // create the damaged drawable as a shallow copy of the intact one
            // (skeleton, shader group, frag matrices), give it a fresh High model,
            // and take the vertex declaration from the ROOT drawable's geometry.
            var target = child.Drawable2 ?? CreateDamageDrawable(child, drawable, report);
            child.Drawable2 = target;
            var template = target.DrawableModels?.High?.FirstOrDefault()?.Geometries?.FirstOrDefault()
                ?? drawable.DrawableModels?.High?.FirstOrDefault()?.Geometries?.FirstOrDefault();
            if (template?.VertexBuffer?.Info is null)
            {
                continue; // no vertex declaration anywhere to inherit
            }

            var placedDamage = part.Meshes
                .Where(m => m.LodLevel == 0 && m.Positions.Count > 0 && m.Indices.Count >= 3)
                .Select(m => new PlacedMesh(m, world[part.BoneIndex], vBone))
                .ToList();

            // The damage geometry lives in a fragment child whose skeleton is the
            // ROOT's: the skin slots must resolve against the root bone map and
            // the root bone palette. With an empty map every vertex fell back to
            // slot 0 (the root bone) and the mesh rendered in the wrong place.
            var rootBoneIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (bones is not null)
            {
                for (var i = 0; i < bones.Length; i++)
                {
                    if (bones[i].Name is { } n)
                    {
                        rootBoneIndexByName.TryAdd(n, i);
                    }
                }
            }

            var newGeometries = new List<DrawableGeometry>();
            foreach (var group in placedDamage.GroupBy(p => p.Mesh.MaterialIndex).OrderBy(g => g.Key))
            {
                foreach (var chunk in ChunkByVertexLimit(group.ToList()))
                {
                    var geometry = BuildGeometry(chunk, template, rootBoneIndexByName, fit, target, unmapped, report);
                    if (geometry is null)
                    {
                        continue;
                    }

                    var shaderName = ShaderRoleOf(vehicle, group.Key);
                    if (shaderName is not null)
                    {
                        geometryShader[geometry] = ShaderKey(shaderName, vehicle.Materials[group.Key]);
                    }

                    newGeometries.Add(geometry);
                }
            }

            if (newGeometries.Count > 0)
            {
                var damageModel = target.DrawableModels?.High?.FirstOrDefault(m => m is not null)
                    ?? target.DrawableModels!.High![0];
                AssignGeometries(damageModel, newGeometries);
                built += newGeometries.Sum(g => (int)g.TrianglesCount);
                filled++;
                filledDrawables.Add(target);
            }
        }

        vehicle.Extras["v.geometryShader"] = geometryShader;
        vehicle.Extras["v.damagedChildren"] = filled;
        vehicle.Extras["v.damagedDrawables"] = filledDrawables;
        foreach (var filledDrawable in filledDrawables)
        {
            filledDrawable.BuildRenderMasks();
            UpdateBounds(filledDrawable, report, "Damaged drawable");
        }

        report.Info("VF-SAW-321",
            $"Damage geometry from SA _dam parts: {filled}/{damaged.Count} part(s) filled ({built} triangles); the rest keep the template's damaged meshes.");
        return filled;
    }

    /// <summary>
    /// A damaged-slot drawable for templates that ship none: a shallow copy of the
    /// child's intact drawable (skeleton, shader group, frag matrices, bounds), with
    /// a fresh empty High model — the geometry is replaced by the caller.
    /// </summary>
    private static FragDrawable CreateDamageDrawable(FragPhysTypeChild child, FragDrawable root, Report report)
    {
        var source = child.Drawable1!;
        var copy = (FragDrawable)source.ShallowCopy();
        copy.Name = (source.Name?.ToString() ?? "damage") + "_dam";
        copy.DrawableModels = new DrawableModelsBlock
        {
            High = [new DrawableModel { RenderMaskFlags = source.DrawableModels?.High?.FirstOrDefault()?.RenderMaskFlags ?? 0 }],
        };
        copy.AllModels = [.. copy.DrawableModels.High];
        copy.ShaderGroup = copy.ShaderGroup ?? root.ShaderGroup;
        return copy;
    }

    private static string ShaderKey(string role, Material material) =>
        UsesSaDiffuse(role) ? $"{role}|{material.Textures.Diffuse}" : role;

    // ---- mod parts (M8 tuning) ----

    /// <summary>
    /// Writes every ModSlot-tagged part as its own drawable in the fragment's
    /// DrawableArray: the game shows/hides these by the carcols modkit entries
    /// (visibleMods modelName = the drawable name). The drawable is a shallow
    /// copy of the root (skeleton/shaders stay shared), with geometry bound to
    /// the V bone the mod slot attaches to (spoiler → boot, skirt → chassis, ...).
    /// </summary>
    private static int WriteModParts(Vehicle vehicle, FragType fragment, FragDrawable drawable, Report report)
    {
        var modParts = vehicle.Extras.TryGetValue("v.modParts", out var mpObj)
            && mpObj is List<Dictionary<string, object>> list
            ? list
            : ModPartsFromVehicle(vehicle);

        if (modParts.Count == 0)
        {
            return 0;
        }

        var bones = fragment.Drawable?.Skeleton?.Bones?.Items;
        if (bones is null)
        {
            report.Warn("VF-SAW-323", "No skeleton for mod parts; they were skipped.", vehicle.Name);
            return 0;
        }

        var boneIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < bones.Length; i++)
        {
            if (bones[i].Name is { } boneName)
            {
                boneIndexByName.TryAdd(boneName, i);
            }
        }

        // The vertex declaration to inherit.
        var template = drawable.DrawableModels?.High?.FirstOrDefault()?.Geometries?.FirstOrDefault();
        if (template?.VertexBuffer?.Info is null)
        {
            report.Warn("VF-SAW-323", "No vertex declaration for mod parts; they were skipped.", vehicle.Name);
            return 0;
        }

        var geometryShader = vehicle.Extras.TryGetValue("v.geometryShader", out var gsObj)
            && gsObj is Dictionary<DrawableGeometry, string> gs ? gs : [];

        var world = ComputeWorldByIndex(vehicle);
        var written = 0;
        foreach (var mod in modParts)
        {
            var partName = (string)mod["name"];
            var part = vehicle.Parts.FirstOrDefault(p => p.Name == partName);
            if (part is null)
            {
                continue;
            }

            var attachBone = (string)mod["bone"];
            if (!boneIndexByName.TryGetValue(attachBone, out var attachIndex))
            {
                attachIndex = 0;
            }

            var modDrawable = (FragDrawable)drawable.ShallowCopy();
            modDrawable.Name = partName;
            modDrawable.DrawableModels = new DrawableModelsBlock
            {
                High = [new DrawableModel { RenderMaskFlags = 0 }],
            };
            modDrawable.AllModels = [.. modDrawable.DrawableModels.High];

            var placed = part.Meshes
                .Where(m => m.LodLevel == 0 && m.Positions.Count > 0 && m.Indices.Count >= 3)
                .Select(m => new PlacedMesh(m, world[part.BoneIndex], attachBone))
                .ToList();
            if (placed.Count == 0)
            {
                continue;
            }

            var unmapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var newGeometries = new List<DrawableGeometry>();
            foreach (var group in placed.GroupBy(p => p.Mesh.MaterialIndex).OrderBy(g => g.Key))
            {
                foreach (var chunk in ChunkByVertexLimit(group.ToList()))
                {
                    var geometry = BuildGeometry(chunk, template, boneIndexByName, Fit.Identity, modDrawable, unmapped, report);
                    if (geometry is null)
                    {
                        continue;
                    }

                    var shaderName = ShaderRoleOf(vehicle, group.Key);
                    if (shaderName is not null)
                    {
                        geometryShader[geometry] = ShaderKey(shaderName, vehicle.Materials[group.Key]);
                    }

                    newGeometries.Add(geometry);
                }
            }

            if (newGeometries.Count == 0)
            {
                continue;
            }

            AssignGeometries(modDrawable.DrawableModels!.High![0], newGeometries);
            modDrawable.BuildRenderMasks();
            UpdateBounds(modDrawable, report, $"Mod drawable '{partName}'");

            // DrawableArray is the fragment's list of extra drawables the game
            // addresses by NAME (carcols visibleMods modelName).
            fragment.DrawableArray ??= new ResourcePointerArray64<FragDrawable>();
            FragDrawable[] array;
            if (fragment.DrawableArray.data_items is { Length: > 0 } existing)
            {
                array = new FragDrawable[existing.Length + 1];
                existing.CopyTo(array, 0);
                array[^1] = modDrawable;
            }
            else
            {
                array = [modDrawable];
            }

            fragment.DrawableArray.data_items = array;
            written++;
        }

        vehicle.Extras["v.geometryShader"] = geometryShader;
        report.Info("VF-SAW-324", $"Mod drawables written: {written} ({string.Join(", ", modParts.Select(m => (string)m["name"]))}).");
        return written;
    }

    /// <summary>Mod-part facts from the IR parts (fallback when the step's extras are absent).</summary>
    private static List<Dictionary<string, object>> ModPartsFromVehicle(Vehicle vehicle)
    {
        var result = new List<Dictionary<string, object>>();
        foreach (var part in vehicle.Parts.Where(p => p.ModSlot != IrModSlot.None))
        {
            result.Add(new Dictionary<string, object>
            {
                ["name"] = part.Name,
                ["slot"] = part.ModSlot.ToString(),
                ["bone"] = ModAttachBone(part.ModSlot),
                ["synthesized"] = false,
            });
        }

        return result;
    }

    /// <summary>The V bone each mod slot attaches to (the bone the part rotates with).</summary>
    private static string ModAttachBone(IrModSlot slot) => slot switch
    {
        IrModSlot.Spoiler => "boot",
        IrModSlot.Bonnet => "bonnet",
        IrModSlot.BumperFront => "bumper_f",
        IrModSlot.BumperRear => "bumper_r",
        IrModSlot.Skirt => "chassis",
        IrModSlot.Exhaust => "chassis",
        _ => "chassis",
    };


    /// <summary>
    /// The shader key of a wheel geometry. The game draws the wheel child with the
    /// vehicle_tire shader ONLY: every stock vehicle and every known mod uses
    /// vehicle_tire for every wheel geometry (tyre, rim, hub), and a wheel part on
    /// another shader (vehicle_mesh / vehicle_interior2) is not drawn at all in-game
    /// (verified M5 against the stock sultan and ten reference mod cars).
    /// The role is therefore forced to vehicle_tire, but the SA diffuse of the group
    /// is kept: the game accepts several vehicle_tire shaders with different
    /// diffuse textures (the reference mod cars do exactly that), so the tyre keeps
    /// its SA tread and the rim its SA rim art.
    /// </summary>
    private const string WheelShaderRole = "vehicle_tire";

    private static string WheelShaderKey(Material material) => ShaderKey(WheelShaderRole, material);

    private static IEnumerable<List<PlacedMesh>> ChunkByVertexLimit(List<PlacedMesh> meshes)
    {
        var chunk = new List<PlacedMesh>();
        var vertices = 0;
        foreach (var item in meshes)
        {
            if (chunk.Count > 0 && vertices + item.Mesh.Positions.Count > ushort.MaxValue)
            {
                yield return chunk;
                chunk = [];
                vertices = 0;
            }

            chunk.Add(item);
            vertices += item.Mesh.Positions.Count;
        }

        if (chunk.Count > 0)
        {
            yield return chunk;
        }
    }

    private static AABB_s[] BuildBoundsData(List<DrawableGeometry> geometries)
    {
        // Each geometry's own box; with several geometries index 0 is the model's outer box.
        var boxes = geometries.Select(g => g.AABB).ToList();
        if (boxes.Count == 1)
        {
            return [boxes[0]];
        }

        var min = new SharpDX.Vector4(float.MaxValue);
        var max = new SharpDX.Vector4(float.MinValue);
        foreach (var box in boxes)
        {
            min = SharpDX.Vector4.Min(min, box.Min);
            max = SharpDX.Vector4.Max(max, box.Max);
        }

        boxes.Insert(0, new AABB_s { Min = min, Max = max });
        return boxes.ToArray();
    }

    /// <summary>Builds one DrawableGeometry from placed IR meshes of one material.</summary>
    private static DrawableGeometry? BuildGeometry(
        List<PlacedMesh> meshes,
        DrawableGeometry template,
        Dictionary<string, int> boneIndexByName,
        Fit fit,
        FragDrawable drawable,
        HashSet<string> unmapped,
        Report report)
    {
        var declaration = template.VertexBuffer.Info;
        var bonePalette = template.BoneIds ?? [];

        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var slots = new List<int>();
        var indices = new List<ushort>();

        foreach (var item in meshes)
        {
            var mesh = item.Mesh;
            var baseVertex = positions.Count;

            var slot = 0;
            if (bonePalette.Length > 0)
            {
                if (!boneIndexByName.TryGetValue(item.VBone, out var boneIndex))
                {
                    boneIndex = 0;
                    unmapped.Add(item.VBone);
                }

                // Skin indices refer to the geometry's palette, not to the skeleton.
                slot = Array.IndexOf(bonePalette, (ushort)boneIndex);
                if (slot < 0)
                {
                    slot = 0;
                    unmapped.Add(item.VBone);
                }
            }

            // IR meshes of one source geometry share its full vertex array and each use a
            // subset of it: keep only the vertices this mesh references.
            var remap = new int[mesh.Positions.Count];
            Array.Fill(remap, -1);
            var kept = new List<int>();
            foreach (var index in mesh.Indices)
            {
                if (index >= 0 && index < remap.Length && remap[index] < 0)
                {
                    remap[index] = kept.Count;
                    kept.Add(index);
                }
            }

            foreach (var i in kept)
            {
                positions.Add(fit.Apply(Vector3.Transform(mesh.Positions[i], item.World)));

                var normal = mesh.Normals is { } n && i < n.Count
                    ? Vector3.TransformNormal(n[i], item.World)
                    : Vector3.UnitZ;
                var length = normal.Length();
                normals.Add(length > 1e-6f && float.IsFinite(length) ? normal / length : Vector3.UnitZ);

                uvs.Add(mesh.UV0 is { } u && i < u.Count ? u[i] : Vector2.Zero);
                slots.Add(slot);
            }

            foreach (var index in mesh.Indices)
            {
                if (index >= 0 && index < remap.Length)
                {
                    indices.Add((ushort)(baseVertex + remap[index]));
                }
            }
        }

        if (positions.Count == 0 || indices.Count < 3)
        {
            return null;
        }

        if (positions.Count > ushort.MaxValue)
        {
            report.Error("VF-SAW-101", $"Merged mesh has {positions.Count} vertices (max {ushort.MaxValue}).", drawable.Name);
            return null;
        }

        var tangents = ComputeTangents(positions, normals, uvs, indices);

        var vertexStride = declaration.Stride;
        var vd = new VertexData
        {
            VertexStride = vertexStride,
            VertexCount = positions.Count,
            Info = declaration,
            VertexType = (VertexType)declaration.Flags,
            VertexBytes = new byte[positions.Count * vertexStride],
        };

        // Component indices come from the declaration's semantic bits (not the letters of
        // VertexType). The skinned layout needs blend weights/indices: a vertex with zero
        // weights collapses to the origin and does not render.
        var normalIndex = ComponentIndex(declaration.Flags, VertexSemantics.Normal);
        var texIndex = ComponentIndex(declaration.Flags, VertexSemantics.TexCoord0);
        var tex1Index = ComponentIndex(declaration.Flags, VertexSemantics.TexCoord1);
        var colourIndex = ComponentIndex(declaration.Flags, VertexSemantics.Colour0);
        var weightsIndex = ComponentIndex(declaration.Flags, VertexSemantics.BlendWeights);
        var indicesIndex = ComponentIndex(declaration.Flags, VertexSemantics.BlendIndices);
        var positionIndex = ComponentIndex(declaration.Flags, VertexSemantics.Position);
        var tangentIndex = ComponentIndex(declaration.Flags, VertexSemantics.Tangent);
        var tangentIsFloat4 = tangentIndex >= 0 && declaration.GetComponentType(tangentIndex) == VertexComponentType.Float4;

        var min = new SharpDX.Vector3(float.MaxValue);
        var max = new SharpDX.Vector3(float.MinValue);
        for (var i = 0; i < positions.Count; i++)
        {
            var p = new SharpDX.Vector3(positions[i].X, positions[i].Y, positions[i].Z);
            min = SharpDX.Vector3.Min(min, p);
            max = SharpDX.Vector3.Max(max, p);
            vd.SetVector3(i, positionIndex, p);

            if (normalIndex >= 0)
            {
                var n = normals[i];
                vd.SetVector3(i, normalIndex, new SharpDX.Vector3(n.X, n.Y, n.Z));
            }

            if (texIndex >= 0)
            {
                vd.SetVector2(i, texIndex, new SharpDX.Vector2(uvs[i].X, uvs[i].Y));
            }

            if (tex1Index >= 0)
            {
                vd.SetVector2(i, tex1Index, new SharpDX.Vector2(uvs[i].X, uvs[i].Y));
            }

            if (tangentIsFloat4)
            {
                var t = tangents[i];
                vd.SetVector4(i, tangentIndex, new SharpDX.Vector4(t.X, t.Y, t.Z, t.W));
            }

            // Rigid bind: the stock layout keeps the single influence in slot 2
            // (weights (0,0,255,0), indices (0,0,bone,0)).
            if (weightsIndex >= 0)
            {
                vd.SetColour(i, weightsIndex, new SharpDX.Color(0, 0, 255, 0));
            }

            if (indicesIndex >= 0)
            {
                vd.SetColour(i, indicesIndex, new SharpDX.Color(0, 0, slots[i], 0));
            }

            // Opaque white: a zero alpha hides the mesh.
            if (colourIndex >= 0)
            {
                vd.SetColour(i, colourIndex, new SharpDX.Color(255, 255, 255, 255));
            }
        }

        var vertexBuffer = new VertexBuffer
        {
            VertexStride = (ushort)vertexStride,
            VertexCount = (uint)positions.Count,
            Info = declaration,
            Data1 = vd,
            Data2 = vd,
        };

        var indexBuffer = new IndexBuffer
        {
            Indices = indices.ToArray(),
            IndicesCount = (uint)indices.Count,
        };

        return new DrawableGeometry
        {
            VertexBuffer = vertexBuffer,
            IndexBuffer = indexBuffer,
            VertexData = vd,
            VerticesCount = (ushort)positions.Count,
            IndicesCount = (uint)indices.Count,
            TrianglesCount = (uint)(indices.Count / 3),
            VertexStride = (ushort)vertexStride,
            BoneIds = bonePalette,
            BoneIdsCount = (ushort)bonePalette.Length,
            BoneIdsPointer = 0,
            // The stock boxes carry the X extent in W as well.
            AABB = new AABB_s
            {
                Min = new SharpDX.Vector4(min, min.X),
                Max = new SharpDX.Vector4(max, max.X),
            },
        };
    }

    private static Vector4[] ComputeTangents(List<Vector3> positions, List<Vector3> normals, List<Vector2> uvs, List<ushort> indices)
    {
        var tan = new Vector3[positions.Count];
        var bitan = new Vector3[positions.Count];
        for (var i = 0; i + 2 < indices.Count; i += 3)
        {
            int i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
            var e1 = positions[i1] - positions[i0];
            var e2 = positions[i2] - positions[i0];
            var d1 = uvs[i1] - uvs[i0];
            var d2 = uvs[i2] - uvs[i0];
            var det = d1.X * d2.Y - d2.X * d1.Y;
            if (MathF.Abs(det) < 1e-12f)
            {
                continue;
            }

            var r = 1f / det;
            var t = (e1 * d2.Y - e2 * d1.Y) * r;
            var b = (e2 * d1.X - e1 * d2.X) * r;
            tan[i0] += t; tan[i1] += t; tan[i2] += t;
            bitan[i0] += b; bitan[i1] += b; bitan[i2] += b;
        }

        var result = new Vector4[positions.Count];
        for (var i = 0; i < positions.Count; i++)
        {
            var n = normals[i];
            var t = tan[i] - n * Vector3.Dot(n, tan[i]);
            if (t.LengthSquared() < 1e-12f)
            {
                // No usable UV derivative: any vector perpendicular to the normal.
                t = MathF.Abs(n.X) < 0.9f ? Vector3.Cross(n, Vector3.UnitX) : Vector3.Cross(n, Vector3.UnitY);
            }

            t = Vector3.Normalize(t);
            var w = Vector3.Dot(Vector3.Cross(n, t), bitan[i]) < 0f ? -1f : 1f;
            result[i] = new Vector4(t, w);
        }

        return result;
    }

    /// <summary>
    /// The component index of a semantic in a vertex declaration (the semantic's
    /// bit position), or -1 when the declaration does not carry it. The letters
    /// of VertexType ("PBBNCTT") are in a different order than the semantics,
    /// so the declaration's flags are the reliable source.
    /// </summary>
    private static int ComponentIndex(uint flags, VertexSemantics semantic)
    {
        var bit = (int)semantic;
        return ((flags >> bit) & 1) == 1 ? bit : -1;
    }

    // ---- shaders ----

    /// <summary>
    /// Replaces the shader list with one ShaderFX per distinct IR shader role (and, for the
    /// roles that carry the SA texture, per diffuse texture). Each shader is cloned from the
    /// template's shader of the same role so the stock parameter layout is preserved.
    /// </summary>
    private static int ReplaceShaders(Vehicle vehicle, FragDrawable drawable, FragType fragment, Report report)
    {
        var shadersByKey = new Dictionary<string, (string Role, string? Diffuse)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < vehicle.Materials.Count; i++)
        {
            if (ShaderRoleOf(vehicle, i) is { } shader)
            {
                var diffuse = vehicle.Materials[i].Textures.Diffuse;

                // Lights: SA ships an off-state texture (vehiclelights128, mostly
                // dark) and a separate on-state emissive layer (vehiclelightson128,
                // bright). The V vehicle_lightsemissive shader has ONE DiffuseTex
                // slot and expects the emissive layer — using the dark off-texture
                // leaves the lens unlit (game test: only the corona dot glows).
                if (shader.Equals("vehicle_lightsemissive", StringComparison.OrdinalIgnoreCase)
                    && vehicle.Textures.Any(t => string.Equals(t.Name, "vehiclelightson128", StringComparison.OrdinalIgnoreCase)))
                {
                    diffuse = "vehiclelightson128";
                }

                shadersByKey.TryAdd(ShaderKey(shader, vehicle.Materials[i]), (shader, diffuse));
            }
        }

        // The wheel child is always drawn with the vehicle_tire shader, so those
        // shaders must be in the new set even when no SA material maps to the tyre
        // role. The wheel's own materials decide the diffuses (recorded by
        // ReplaceWheels).
        if (vehicle.Extras.TryGetValue("v.wheelShaders", out var wsObj)
            && wsObj is Dictionary<string, string?> wheelShaders)
        {
            foreach (var (key, diffuse) in wheelShaders)
            {
                shadersByKey.TryAdd(key, (WheelShaderRole, diffuse));
            }
        }

        var existing = drawable.ShaderGroup?.Shaders?.data_items ?? [];
        var newShaders = new List<ShaderFX>();
        var shaderIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // shader key -> index in the new set

        foreach (var (key, (shaderName, diffuse)) in shadersByKey)
        {
            var template = FindTemplateShader(existing, shaderName);
            if (template is not null)
            {
                shaderIndexByName[key] = newShaders.Count;
                newShaders.Add(CloneShaderWithTexture(template, UsesSaDiffuse(shaderName) ? diffuse : null, report));
                continue;
            }

            // No template shader of this role: reuse the first template shader's parameters but
            // stamp the new name; the parameter set may not match, so report it.
            var fallback = existing.FirstOrDefault();
            if (fallback is not null)
            {
                var clone = CloneShaderWithTexture(fallback, UsesSaDiffuse(shaderName) ? diffuse : null, report);
                clone.Name = new MetaHash(JenkHash.GenHash(shaderName));
                clone.FileName = new MetaHash(JenkHash.GenHash(shaderName + ".sps"));
                shaderIndexByName[key] = newShaders.Count;
                newShaders.Add(clone);
                report.Warn("VF-SAW-305",
                    $"Shader '{shaderName}' has no template match; cloned '{YftReader.ResolveShaderName(fallback.Name)}' parameters. " +
                    "The parameter set may not match what the game expects.", shaderName);
            }
        }

        if (newShaders.Count == 0)
        {
            report.Warn("VF-SAW-306", "No shaders were mapped; the template's shader set is kept unchanged.", vehicle.Name);
            return existing.Length;
        }

        var group = drawable.ShaderGroup ??= new ShaderGroup();
        group.Shaders = new ResourcePointerArray64<ShaderFX>();
        group.Shaders.data_items = newShaders.ToArray();
        group.ShadersCount1 = (ushort)newShaders.Count;

        // Assign shader ids to every rebuilt geometry (all LODs of the body, the wheel
        // drawable, and the damaged Drawable2 slots filled by ReplaceDamage) from the
        // shader key recorded for it in ReplaceGeometry; anything unmapped uses the
        // first shader.
        var geometryShader = vehicle.Extras.TryGetValue("v.geometryShader", out var gsObj)
            && gsObj is Dictionary<DrawableGeometry, string> gs ? gs : null;
        var wheelDrawable = vehicle.Extras.TryGetValue("v.wheelDrawable", out var wdObj) ? wdObj as FragDrawable : null;
        var damagedDrawables = vehicle.Extras.TryGetValue("v.damagedDrawables", out var ddObj)
            && ddObj is List<FragDrawable> dd ? dd : [];
        var remapTargets = new[] { drawable, wheelDrawable }
            .Where(t => t is not null)
            .Cast<FragDrawable>()
            .Concat(damagedDrawables);
        foreach (var target in remapTargets)
        {
            foreach (var models in LodModelSets(target))
            {
                foreach (var model in models ?? [])
                {
                    if (model?.Geometries is null)
                    {
                        continue;
                    }

                    foreach (var geometry in model.Geometries)
                    {
                        geometry.ShaderID = geometryShader is not null
                            && geometryShader.TryGetValue(geometry, out var shaderKey)
                            && shaderIndexByName.TryGetValue(shaderKey, out var shaderIndex)
                            ? (ushort)shaderIndex
                            : (ushort)0;
                    }

                    model.ShaderMapping = model.Geometries.Select(g => g.ShaderID).ToArray();
                }
            }
        }

        // The physics children (hubs, glass shards, ...) carry template geometry whose
        // shader ids index the OLD shader set. They are emptied the way stock vehicles
        // do it: the whole DrawableModels block is dropped (an empty-but-present LOD list
        // writes a block the reader chokes on, and a model with zero geometries breaks the
        // writer). The wheel drawable is the exception (ReplaceWheels); the damaged
        // Drawable2 drawables filled by ReplaceDamage keep their geometry, with shader
        // ids already remapped above into the new set.
        var children = FragmentChildren(fragment)
            .Where(c => !ReferenceEquals(c, wheelDrawable) && !damagedDrawables.Contains(c, ReferenceEqualityComparer.Instance))
            .ToList();
        foreach (var child in children)
        {
            child.DrawableModels = null;
            child.AllModels = [];
            child.BuildRenderMasks();
        }

        wheelDrawable?.BuildRenderMasks();
        drawable.BuildRenderMasks();
        report.Info("VF-SAW-314", $"Shader set replaced: {newShaders.Count} shaders ({string.Join(", ", newShaders.Select(s => YftReader.ResolveShaderName(s.Name)))}); {children.Count} template child drawables emptied.");
        return newShaders.Count;
    }

    /// <summary>
    /// The template shader to clone for a role. Among several of the same name, prefer the one
    /// whose diffuse is a stock shared-texture (vehicle_generic_*): it resolves in the game
    /// without the template vehicle's own .ytd (the sultan's "sultan_lights_glass" is not in
    /// ours, so a glass or light cloned from it renders black/blank).
    /// </summary>
    private static ShaderFX? FindTemplateShader(ShaderFX[] existing, string shaderName)
    {
        var candidates = existing.Where(s => s is not null).ToList();
        var family = shaderName.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        var matches = candidates
            .Where(s => YftReader.ResolveShaderName(s.Name).Equals(shaderName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 0)
        {
            matches = candidates
                .Where(s => YftReader.ResolveShaderName(s.Name).StartsWith(family, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return matches.FirstOrDefault(s => DiffuseTextureName(s)?.StartsWith("vehicle_generic", StringComparison.OrdinalIgnoreCase) == true)
            ?? matches.FirstOrDefault();
    }

    private static string? DiffuseTextureName(ShaderFX shader) =>
        shader.ParametersList?.Parameters?.Select(p => p.Data as TextureBase).FirstOrDefault(t => t is not null)?.Name;
    /// <summary>The fragment's physics child drawables (wheels, hubs, glass shards).</summary>
    private static IEnumerable<FragDrawable> FragmentChildren(FragType fragment)
    {
        var lodGroup = fragment.PhysicsLODGroup;
        if (lodGroup is null)
        {
            yield break;
        }

        foreach (var lod in new[] { lodGroup.PhysicsLOD1, lodGroup.PhysicsLOD2, lodGroup.PhysicsLOD3 })
        {
            if (lod?.Children?.data_items is not { } children)
            {
                continue;
            }

            foreach (var child in children)
            {
                if (child?.Drawable1 is { } d1)
                {
                    yield return d1;
                }

                if (child?.Drawable2 is { } d2)
                {
                    yield return d2;
                }
            }
        }

        if (fragment.DrawableArray?.data_items is { } array)
        {
            foreach (var child in array)
            {
                if (child is not null)
                {
                    yield return child;
                }
            }
        }
    }

    private static ShaderFX CloneShaderWithTexture(ShaderFX template, string? diffuseTexture, Report report)
    {
        // Clone the shader parameters: same layout, swap the DiffuseSampler's texture.
        var clone = new ShaderFX
        {
            Name = template.Name,
            FileName = template.FileName,
            RenderBucket = template.RenderBucket,
            RenderBucketMask = template.RenderBucketMask,
            ParameterCount = template.ParameterCount,
            ParameterSize = template.ParameterSize,
            ParameterDataSize = template.ParameterDataSize,
            TextureParametersCount = template.TextureParametersCount,
            Unknown_12h = template.Unknown_12h,
            Unknown_Ch = template.Unknown_Ch,
            Unknown_1Ch = template.Unknown_1Ch,
            Unknown_24h = template.Unknown_24h,
            Unknown_26h = template.Unknown_26h,
        };

        var templateParams = template.ParametersList?.Parameters ?? [];
        var templateHashes = template.ParametersList?.Hashes ?? [];
        var parameters = new ShaderParameter[templateParams.Length];
        var hashes = (MetaName[])templateHashes.Clone();
        for (var i = 0; i < templateParams.Length; i++)
        {
            var p = templateParams[i];
            var copy = new ShaderParameter
            {
                DataType = p.DataType,
                Unknown_1h = p.Unknown_1h,
                Unknown_2h = p.Unknown_2h,
                Unknown_4h = p.Unknown_4h,
                Data = p.Data,
            };

            // Texture parameters: the diffuse sampler (param hash 4059966321) takes the SA
            // texture. The normal and specular maps are replaced with the neutral ones:
            // SA surfaces have no normal maps, and V's body maps on SA UVs render as
            // speckled reflective noise (verified M5).
            if (p.DataType == 0 && p.Data is TextureBase tex)
            {
                var paramHash = hashes.Length > i ? (uint)hashes[i] : 0u;
                var swap = paramHash == ParamDiffuse && diffuseTexture is { Length: > 0 };

                var replacement = tex.Name;
                var replacementHash = tex.NameHash;
                if (!swap && diffuseTexture is { Length: > 0 })
                {
                    if (paramHash == ParamNormal)
                    {
                        replacement = NeutralNormalName;
                        replacementHash = JenkHash.GenHash(replacement);
                    }
                    else if (paramHash == ParamSpec)
                    {
                        replacement = NeutralSpecName;
                        replacementHash = JenkHash.GenHash(replacement);
                    }
                    else if (paramHash == ParamDirt)
                    {
                        replacement = NeutralDirtName;
                        replacementHash = JenkHash.GenHash(replacement);
                    }
                    else if (paramHash == ParamDamage)
                    {
                        replacement = NeutralDamageName;
                        replacementHash = JenkHash.GenHash(replacement);
                    }
                }

                copy.Data = new TextureBase
                {
                    Name = swap ? diffuseTexture! : replacement,
                    NameHash = swap ? JenkHash.GenHash(diffuseTexture!) : replacementHash,
                    UsageData = tex.UsageData,
                    ExtraFlags = tex.ExtraFlags,
                };
            }
            parameters[i] = copy;
        }

        clone.ParametersList = new ShaderParametersBlock
        {
            Parameters = parameters,
            Hashes = hashes,
            Count = parameters.Length,
            Owner = clone,
        };
        return clone;
    }

    // ---- bounds ----

    private static void UpdateBounds(FragDrawable drawable, Report report, string what = "Drawable")
    {
        var min = new SharpDX.Vector3(float.MaxValue);
        var max = new SharpDX.Vector3(float.MinValue);
        foreach (var model in drawable.DrawableModels?.High ?? [])
        {
            foreach (var geometry in model?.Geometries ?? [])
            {
                var vd = geometry.VertexBuffer?.Data1 ?? geometry.VertexBuffer?.Data2;
                for (var v = 0; v < geometry.VerticesCount; v++)
                {
                    var p = vd!.GetVector3(v, 0);
                    min = SharpDX.Vector3.Min(min, p);
                    max = SharpDX.Vector3.Max(max, p);
                }
            }
        }

        if (min.X <= max.X)
        {
            drawable.BoundingBoxMin = min;
            drawable.BoundingBoxMax = max;
            drawable.BoundingCenter = (min + max) / 2f;
            drawable.BoundingSphereRadius = SharpDX.Vector3.Distance(min, max) / 2f;
            report.Info("VF-SAW-315",
                $"{what} bounds: ({min.X:F2}..{max.X:F2}, {min.Y:F2}..{max.Y:F2}, {min.Z:F2}..{max.Z:F2}).");
        }
    }

    // ---- ytd ----

    private static byte[] BuildYtd(Vehicle vehicle, Report report)
    {
        var textures = new List<CodeWalker.GameFiles.Texture>();
        foreach (var irTexture in vehicle.Textures)
        {
            // Block-compressed only (the Enhanced conversion and the game expect it): BC1
            // (DXT1) opaque, BC3 (DXT5) where alpha matters. Tiny textures (32x32 rims, 128x
            // tyre treads) are enlarged with nearest-neighbour first, so each source pixel
            // becomes whole 4x4 blocks and survives the 565 quantisation without dots.
            var (pixels, width, height) = UpscaleSmall(irTexture.Pixels, irTexture.Width, irTexture.Height);
            byte[] data;
            CodeWalker.GameFiles.TextureFormat format;
            int stride;
            if (HasAlpha(pixels))
            {
                data = BcEncoder.EncodeBc3(pixels, width, height);
                format = CodeWalker.GameFiles.TextureFormat.D3DFMT_DXT5;
                stride = Math.Max(1, width / 4) * 16;
            }
            else
            {
                data = BcEncoder.EncodeBc1(pixels, width, height);
                format = CodeWalker.GameFiles.TextureFormat.D3DFMT_DXT1;
                stride = Math.Max(1, width / 4) * 8;
            }
            var cw = new CodeWalker.GameFiles.Texture
            {
                Name = irTexture.Name,
                NameHash = JenkHash.GenHash(irTexture.Name),
                Width = (ushort)width,
                Height = (ushort)height,
                Depth = 1,
                Format = format,
                Levels = 1,
                Stride = (ushort)stride,
                Data = new TextureData { FullData = data },
            };
            textures.Add(cw);
        }

        var dict = new TextureDictionary();
        dict.BuildFromTextureList(textures);

        var ytd = new YtdFile { TextureDict = dict };
        return ytd.Save();
    }

    /// <summary>Doubles a texture (nearest-neighbour) until its larger side reaches 128 pixels.</summary>
    private static (byte[] Pixels, int Width, int Height) UpscaleSmall(byte[] rgba, int width, int height)
    {
        while (Math.Max(width, height) < 128 && width * 2 <= 4096 && height * 2 <= 4096)
        {
            var nw = width * 2;
            var nh = height * 2;
            var next = new byte[nw * nh * 4];
            for (var y = 0; y < nh; y++)
            {
                for (var x = 0; x < nw; x++)
                {
                    Buffer.BlockCopy(rgba, ((y / 2) * width + x / 2) * 4, next, (y * nw + x) * 4, 4);
                }
            }

            (rgba, width, height) = (next, nw, nh);
        }

        return (rgba, width, height);
    }

    private static byte[] SwizzleRgbaToBgra(byte[] rgba)
    {
        var bgra = new byte[rgba.Length];
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }

        return bgra;
    }

    private static bool HasAlpha(byte[] rgba)
    {
        for (var i = 3; i < rgba.Length; i += 4)
        {
            if (rgba[i] < 250)
            {
                return true;
            }
        }

        return false;
    }
}
#else
using VehicleForge.Core;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>Stub used when the build has no local CodeWalker reference.</summary>
public sealed class SaToLegacyWriter
{
    public SaToLegacyWriter(string templateYftPath)
    {
    }

    public object Write(Vehicle vehicle, string outputDirectory, Report report, string? outputName = null)
    {
        report.Error("VF-SAW-200", "This build has no CodeWalker reference (SA to Legacy writing is unavailable).", vehicle.Name);
        throw new NotSupportedException("SA to Legacy writing requires the local CodeWalker.Core reference.");
    }
}
#endif




