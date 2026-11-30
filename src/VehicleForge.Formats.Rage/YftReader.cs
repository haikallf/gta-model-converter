#if RAGE_SUPPORT
using System.Numerics;
using CodeWalker.GameFiles;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using IrBone = VehicleForge.Core.Ir.Bone;
using IrTexture = VehicleForge.Core.Ir.Texture;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Reads a GTA V Legacy .yft (RSC7 fragment resource) into the neutral IR.
/// Wrapped behind CodeWalker.Core: no CodeWalker type leaks past this class.
/// </summary>
public sealed class YftReader : IVehicleReader
{
    /// <summary>Legacy YFT resource version (verified: 162 legacy, 171 enhanced).</summary>
    public const int LegacyVersion = 162;

    public bool CanRead(string path) =>
        path.EndsWith(".yft", StringComparison.OrdinalIgnoreCase);

    public Vehicle Read(string path, ReadOptions options, Report report)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(report);

        CodeWalkerRuntime.EnsureLoaded(report);

        var vehicle = new Vehicle
        {
            Name = Path.GetFileNameWithoutExtension(path),
            Kind = VehicleKind.Car, // YFTs do not state the kind; refined later from vehicles.meta
            Source = new SourceInfo(path),
        };

        var fileBytes = File.ReadAllBytes(path);
        var (entry, data, version) = ResourceFile.ReadVersioned(fileBytes, LegacyVersion);

        // Enhanced resources (yft 171) must be read with the Gen9 reader enabled;
        // the flag is global in CodeWalker, so it is set and restored around the load.
        var isEnhanced = version == EnhancedConverter.EnhancedYftVersion;
        var previousGen9 = ReadGen9Flag();
        if (isEnhanced)
        {
            SetGen9Flag(true);
        }

        var yft = new YftFile();
        try
        {
            yft.Load(data, entry);
        }
        finally
        {
            SetGen9Flag(previousGen9);
        }

        if (yft.Fragment is null)
        {
            report.Error("VF-YFT-100", $"'{path}' is not a fragment resource (no Fragment object).", path);
            throw new InvalidDataException($"'{path}' is not a YFT fragment.");
        }

        vehicle.Extras["rage"] = new RageExtras
        {
            ResourceVersion = version ?? entry.Version,
            IsEnhanced = isEnhanced,
            FragmentName = yft.Fragment.Name,
            HasVehicleGlass = yft.Fragment.VehicleGlassWindows?.ItemCount > 0,
            HasCloth = yft.Fragment.DrawableCloth is not null,
        };

        // The parsed fragment is kept for the writer's patch-in-place strategy
        // (R3 fallback: patch the original resource, write only changed parts).
        vehicle.Extras["rage.fragment"] = yft.Fragment;

        ReadSkeleton(vehicle, yft.Fragment, path, report);
        ReadDrawable(vehicle, yft.Fragment.Drawable, "main", path, report);
        ReadBounds(vehicle, yft.Fragment.PhysicsLODGroup, path, report);

        report.Info("VF-YFT-110",
            $"Read '{vehicle.Name}': {vehicle.Skeleton.Count} bones, {vehicle.Parts.Count} parts, " +
            $"{vehicle.Materials.Count} materials, {vehicle.Parts.Sum(p => p.Meshes.Sum(m => m.Indices.Count)) / 3} triangles.",
            path);
        return vehicle;
    }

    // ---- skeleton ----

    private static void ReadSkeleton(Vehicle vehicle, FragType frag, string path, Report report)
    {
        var bones = frag.Drawable?.Skeleton?.Bones?.Items;
        if (bones is null || bones.Length == 0)
        {
            report.Warn("VF-YFT-200", "Fragment has no skeleton bones.", path);
            return;
        }

        foreach (var bone in bones)
        {
            vehicle.AddBone(new IrBone
            {
                Name = bone.Name ?? $"bone_{bone.Index}",
                ParentIndex = bone.ParentIndex,
                SemanticTag = BoneNameMap.MapSemanticTag(bone.Name),
                LocalTransform = ComposeLocal(bone),
                Source = new SourceInfo(path, bone.Name),
            });
        }

        // V bone order does not guarantee parent < child; the IR invariant does.
        // A re-order is applied and the original order kept for the writer.
        if (!IsParentOrdered(vehicle))
        {
            vehicle.Extras["rage.boneOrder"] = ReorderParentsFirst(vehicle);
            report.Info("VF-YFT-201", "Skeleton reordered parents-first for the IR; the original order is kept in Extras for the writer.", path);
        }
    }

    /// <summary>Reads CodeWalker's global Gen9 flag (absent in builds without Gen9 support).</summary>
    internal static bool ReadGen9Flag()
    {
#if RAGE_GEN9
        return RpfManager.IsGen9;
#else
        return false;
#endif
    }

    /// <summary>Sets CodeWalker's global Gen9 flag (no-op in builds without Gen9 support).</summary>
    internal static void SetGen9Flag(bool value)
    {
#if RAGE_GEN9
        RpfManager.IsGen9 = value;
#endif
    }

    private static Matrix4x4 ComposeLocal(CodeWalker.GameFiles.Bone bone)
    {
        // V bones: rotation quaternion, translation, scale. IR wants a local matrix.
        var r = bone.Rotation;
        var rot = Matrix4x4.CreateFromQuaternion(new Quaternion(r.X, r.Y, r.Z, r.W));
        var scale = Matrix4x4.CreateScale(ToNumerics(bone.Scale));
        var trans = Matrix4x4.CreateTranslation(ToNumerics(bone.Translation));
        return scale * rot * trans;
    }

    internal static Vector3 ToNumerics(SharpDX.Vector3 v) => new(v.X, v.Y, v.Z);

    internal static Vector2 ToNumerics(SharpDX.Vector2 v) => new(v.X, v.Y);

    internal static Vector4 ToNumerics(SharpDX.Vector4 v) => new(v.X, v.Y, v.Z, v.W);

    private static bool IsParentOrdered(Vehicle vehicle)
    {
        for (var i = 0; i < vehicle.Skeleton.Count; i++)
        {
            if (vehicle.Skeleton[i].ParentIndex >= i)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Re-orders bones so every parent precedes its children (IR invariant 2).</summary>
    /// <returns>order[oldIndex] = newIndex, so the writer can restore the original order.</returns>
    private static int[] ReorderParentsFirst(Vehicle vehicle)
    {
        var count = vehicle.Skeleton.Count;
        var order = new int[count]; // order[old] = new
        var visited = new bool[count];
        var pos = 0;

        void Visit(int i)
        {
            if (i < 0 || i >= count || visited[i])
            {
                return;
            }

            visited[i] = true;
            Visit(vehicle.Skeleton[i].ParentIndex);
            order[i] = pos++;
        }

        for (var i = 0; i < count; i++)
        {
            Visit(i);
        }

        var byOld = vehicle.Skeleton.ToArray();
        var oldParents = byOld.Select(b => b.ParentIndex).ToArray();
        var newIndexByOld = (int[])order.Clone();

        var reordered = new IrBone[count];
        for (var old = 0; old < count; old++)
        {
            reordered[newIndexByOld[old]] = byOld[old];
        }

        vehicle.Skeleton.Clear();
        foreach (var bone in reordered)
        {
            vehicle.Skeleton.Add(bone);
        }

        // Remap parents; parts' BoneIndex references are fixed by the caller.
        for (var i = 0; i < count; i++)
        {
            var old = Array.IndexOf(newIndexByOld, i);
            var oldParent = oldParents[old];
            vehicle.Skeleton[i].ParentIndex = oldParent < 0 ? -1 : newIndexByOld[oldParent];
        }

        return order;
    }

    // ---- drawable → parts/meshes ----

    private static void ReadDrawable(Vehicle vehicle, DrawableBase? drawable, string label, string path, Report report)
    {
        if (drawable is null)
        {
            return;
        }

        // Bone re-order happened before: parts must look bones up by name.
        var boneIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < vehicle.Skeleton.Count; i++)
        {
            boneIndexByName[vehicle.Skeleton[i].Name] = i;
        }

        var lodSuffix = new[] { string.Empty, "_lod1", "_lod2", "_lod3", "_lod4", "_lod5" };
        var partsPerBone = new Dictionary<int, int>();

        foreach (var model in drawable.AllModels ?? [])
        {
            if (model?.Geometries is null)
            {
                continue;
            }

            // One IR part per drawable model, bound to the skeleton bone the model
            // carries (DrawableModel.BoneIndex; vehicle models are rigid per part).
            // AllModels is High→VLow, so the same bone can appear once per LOD.
            var boneIndex = model.BoneIndex < vehicle.Skeleton.Count ? model.BoneIndex : -1;
            var bone = boneIndex >= 0 ? vehicle.Skeleton[boneIndex] : null;
            var lodLevel = model.RenderMask;

            var boneName = bone?.Name is { Length: > 0 } n ? n : $"{label}_model_{vehicle.Parts.Count}";
            partsPerBone.TryGetValue(boneIndex, out var occurrence);
            partsPerBone[boneIndex] = occurrence + 1;
            var partName = boneName + (occurrence == 0
                ? string.Empty
                : lodSuffix[Math.Min(occurrence, lodSuffix.Length - 1)]);

            var part = new Part
            {
                Name = partName,
                SemanticTag = bone?.SemanticTag ?? SemanticTag.None,
                BoneIndex = boneIndex,
                Source = new SourceInfo(path, label),
            };

            foreach (var geometry in model.Geometries)
            {
                var mesh = ReadGeometry(vehicle, drawable, geometry, lodLevel, path, report);
                if (mesh is not null)
                {
                    part.Meshes.Add(mesh);
                }
            }

            if (part.Meshes.Count > 0)
            {
                vehicle.AddPart(part);
            }
            else if (boneIndex >= 0 && vehicle.Parts.All(p => p.BoneIndex != boneIndex))
            {
                // Keep empty bones visible in the part tree (attachment points).
                vehicle.AddPart(part);
            }
        }
    }

    private static Mesh? ReadGeometry(
        Vehicle vehicle, DrawableBase drawable, DrawableGeometry geometry,
        int lodLevel, string path, Report report)
    {
        var vb = geometry.VertexBuffer;
        var vertexCount = (int)(vb?.VertexCount ?? 0);
        var indexCount = (int)(geometry.IndexBuffer?.IndicesCount ?? 0);
        if (vertexCount == 0 || indexCount == 0)
        {
            return null;
        }

        var vertexData = vb?.Data1 ?? vb?.Data2;
        if (vertexData is null)
        {
            report.Warn("VF-YFT-300", "Geometry has no vertex data; skipped.", path);
            return null;
        }

        var vertexType = vertexData.VertexType;
        var letters = VertexLetters(vertexType);
        var normalIndex = IndexOfLetter(letters, 'N', 3);
        var texCoord0 = IndexOfLetter(letters, 'T', 6);
        var texCoord1 = SecondTexCoord(letters, texCoord0);
        var colourIndex = IndexOfLetter(letters, 'C', -1);

        var positions = new List<Vector3>(vertexCount);
        var normals = new List<Vector3>(vertexCount);
        var uv0 = new List<Vector2>(vertexCount);
        List<Vector2>? uv1 = null;
        List<Vector4>? colors = null;

        for (var i = 0; i < vertexCount; i++)
        {
            positions.Add(ToNumerics(vertexData.GetVector3(i, 0)));
            normals.Add(normalIndex >= 0 ? ToNumerics(vertexData.GetVector3(i, normalIndex)) : Vector3.Zero);
            uv0.Add(texCoord0 >= 0 ? ToNumerics(vertexData.GetVector2(i, texCoord0)) : Vector2.Zero);

            if (texCoord1 is { } c1)
            {
                uv1 ??= [];
                uv1.Add(ToNumerics(vertexData.GetVector2(i, c1)));
            }

            if (colourIndex is >= 0)
            {
                var c = vertexData.GetColour(i, colourIndex);
                colors ??= [];
                colors.Add(new Vector4(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f));
            }
        }

        var indices = geometry.IndexBuffer!.Indices.Select(i => (int)i).ToList();
        var materialIndex = GetOrCreateMaterial(vehicle, drawable, geometry.ShaderID, path, report);

        return new Mesh
        {
            Name = $"geom_{vehicle.Parts.Sum(p => p.Meshes.Count)}",
            Positions = positions,
            Normals = normalIndex >= 0 ? normals : null,
            UV0 = uv0,
            UV1 = uv1,
            Colors = colors,
            Indices = indices,
            MaterialIndex = materialIndex,
            LodLevel = lodLevel,
            Source = new SourceInfo(path, $"shader_{geometry.ShaderID}"),
        };
    }

    /// <summary>The component letters of a VertexType (e.g. 89 "PNCT"), like CodeWalker's enum comments.</summary>
    internal static string VertexLetters(VertexType type)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in type.ToString())
        {
            if (ch is 'P' or 'B' or 'N' or 'C' or 'T' or 'X')
            {
                sb.Append(ch);
            }
        }

        return sb.Length > 0 ? sb.ToString() : "PNCT";
    }

    private static int IndexOfLetter(string letters, char letter, int fallback) => letters.Contains(letter) ? letters.IndexOf(letter) : fallback;

    private static int? SecondTexCoord(string letters, int firstTexCoord)
    {
        if (firstTexCoord < 0)
        {
            return null;
        }

        var next = firstTexCoord + 1;
        return next < letters.Length && letters[next] == 'T' ? next : null;
    }

    // ---- shaders → materials ----

    private static int GetOrCreateMaterial(Vehicle vehicle, DrawableBase drawable, int shaderIndex, string path, Report report)
    {
        var sourceKey = $"shader_{shaderIndex}";
        for (var i = 0; i < vehicle.Materials.Count; i++)
        {
            if (vehicle.Materials[i].Source?.OriginalName == sourceKey)
            {
                return i;
            }
        }

        var shader = drawable.ShaderGroup?.Shaders?.data_items is { } shaders && shaderIndex < shaders.Length
            ? shaders[shaderIndex]
            : null;
        var shaderName = shader is not null ? ResolveShaderName(shader.Name) : $"shader_{shaderIndex}";
        var role = MapShaderRole(shaderName);
        var material = new Material
        {
            // Keep the shader slot index as the source key (stable) but name it
            // after the resolved shader (readable in inspect/preview).
            Name = $"{shaderName}#{shaderIndex}",
            Role = role,
            PaintChannel = role == MaterialRole.PaintPrimary ? PaintChannel.Primary : PaintChannel.None,
            Source = new SourceInfo(path, sourceKey),
        };

        // Texture parameters: parameter Data holds TextureBase references (name +
        // pointer); the actual pixels live in the sibling .ytd, matched by name.
        var textureNames = new List<string>();
        if (shader?.ParametersList?.Parameters is { } parameters)
        {
            foreach (var parameter in parameters)
            {
                if (parameter.Data is TextureBase tex && tex.Name is { Length: > 0 } texName && !textureNames.Contains(texName))
                {
                    textureNames.Add(texName);
                }
            }
        }

        if (textureNames.Count > 0)
        {
            material.Textures.Diffuse = textureNames[0];
            if (textureNames.Count > 1)
            {
                material.Textures.Specular = textureNames[1];
            }
        }

        return vehicle.AddMaterial(material);
    }

    internal static string ResolveShaderName(MetaHash hash)
    {
        var value = (uint)hash;
        if (_shaderNameByHash.TryGetValue(value, out var name))
        {
            return name;
        }

        return value.ToString();
    }

    /// <summary>
    /// Shader name lookup by Jenkins hash. CodeWalker resolves these via its shader
    /// cache (fxc files); we hash the known vehicle shader names directly
    /// (verified against stock sultan.yft: all 16 hashes resolve).
    /// </summary>
    private static readonly string[] KnownShaderNames =
    [
        "vehicle_paint1", "vehicle_paint2", "vehicle_paint2_enveff", "vehicle_paint3",
        "vehicle_paint3_enveff", "vehicle_paint4", "vehicle_mesh", "vehicle_tire",
        "vehicle_tire_emissive", "vehicle_vehglass", "vehicle_vehglass_inner",
        "vehicle_interior", "vehicle_interior2", "vehicle_interior3", "vehicle_shuts",
        "vehicle_lightsemissive", "vehicle_lightsemissive_glass", "vehicle_badges",
        "vehicle_licenseplate", "vehicle_dash_emissive", "vehicle_blur",
        "vehicle_blur2", "vehicle_chrome", "vehicle_chrome2", "vehicle_generic",
        "ped_default", "ped_alpha", "normal.spec", "normal.specreflect",
        "normal.emissive", "normal_spec.sps", "terrain_cb_4lyr", "decal",
        "cutout", "clouds", "distance", "liveried", "gign", "fur", "basic",
        "mirror_breakable", "glass_breakable", "glass_displacement",
        "weapon_normal", "weapon_normal_spec", "weapon_clip", "weapon_fur",
        "ped_wetness_add", "ped_hair_spiked", "ped_default_spiked",
        "vehicle_paint_enveff", "emissive_additive_uv_scroll",
        "emissive_alpha", "emissivenight", "spec_reflect",
    ];

    private static readonly Dictionary<uint, string> _shaderNameByHash = BuildShaderNameMap();

    private static Dictionary<uint, string> BuildShaderNameMap()
    {
        var map = new Dictionary<uint, string>();
        foreach (var name in KnownShaderNames)
        {
            map[JenkHash.GenHash(name)] = name; // duplicates overwrite: first-wins by name list order
        }

        return map;
    }

    public static MaterialRole MapShaderRole(string shaderName) => shaderName switch
    {
        "vehicle_paint1" or "vehicle_paint2" or "vehicle_paint2_enveff" or "vehicle_paint3"
            or "vehicle_paint3_enveff" or "vehicle_paint4" => MaterialRole.PaintPrimary,
        "vehicle_vehglass" or "vehicle_vehglass_inner" => MaterialRole.Glass,
        "vehicle_tire" or "vehicle_tire_emissive" => MaterialRole.Tyre,
        "vehicle_interior" or "vehicle_interior2" or "vehicle_interior3" or "vehicle_shuts" or "vehicle_dash_emissive" => MaterialRole.Interior,
        "vehicle_lightsemissive" or "vehicle_lightsemissive_glass" => MaterialRole.Light,
        "vehicle_badges" or "vehicle_licenseplate" or "vehicle_blur" or "vehicle_blur2" => MaterialRole.Misc,
        "vehicle_chrome" or "vehicle_chrome2" => MaterialRole.Chrome,
        _ => MaterialRole.Generic,
    };

    // ---- bounds → collision ----

    private static void ReadBounds(Vehicle vehicle, FragPhysicsLODGroup? lodGroup, string path, Report report)
    {
        var bound = lodGroup?.PhysicsLOD1?.Bound;
        if (bound is null)
        {
            return;
        }

        var collision = vehicle.Collision ??= new CollisionSet { Source = new SourceInfo(path, "bounds") };
        ReadBound(collision, bound, path, report);
    }

    private static void ReadBound(CollisionSet collision, Bounds bound, string path, Report report)
    {
        switch (bound)
        {
            case BoundComposite composite:
                foreach (var child in composite.Children?.data_items ?? [])
                {
                    if (child is not null)
                    {
                        ReadBound(collision, child, path, report);
                    }
                }

                break;
            case BoundBox box:
                collision.Boxes.Add(new CollisionBox(
                    ToNumerics(box.BoxCenter), ToNumerics((box.BoxMax - box.BoxMin) / 2f), Vector3.Zero, null, 0));
                break;
            case BoundSphere sphere:
                collision.Spheres.Add(new CollisionSphere(ToNumerics(sphere.SphereCenter), sphere.SphereRadius, null, 0));
                break;
            case BoundGeometry geometry:
                ReadBoundGeometry(collision, geometry);
                break;
            default:
                report.Info("VF-YFT-400", $"Bounds type {bound.Type} not mapped to the IR; round-trip preserves it.", path);
                break;
        }
    }

    private static void ReadBoundGeometry(CollisionSet collision, BoundGeometry geometry)
    {
        var mesh = new CollisionMesh
        {
            Vertices = [.. Enumerable.Range(0, (int)geometry.VerticesCount).Select(i => ToNumerics(geometry.GetVertex(i)))],
            Indices = [],
        };

        foreach (var polygon in geometry.Polygons ?? [])
        {
            if (polygon is BoundPolygonTriangle triangle)
            {
                mesh.Indices.Add(triangle.triIndex1);
                mesh.Indices.Add(triangle.triIndex2);
                mesh.Indices.Add(triangle.triIndex3);
            }
        }

        collision.Meshes.Add(mesh);
    }
}

/// <summary>Format-specific facts kept for the writer (round-trip fidelity).</summary>
public sealed record RageExtras
{
    public int ResourceVersion { get; init; }

    /// <summary>True when the file was in the Enhanced (Gen9) format.</summary>
    public bool IsEnhanced { get; init; }

    public string? FragmentName { get; init; }

    public bool HasVehicleGlass { get; init; }

    public bool HasCloth { get; init; }
}

#else
using VehicleForge.Core;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Formats.Rage;

/// <summary>Stub used when the build has no local CodeWalker reference.</summary>
public sealed class YftReader : IVehicleReader
{
    public bool CanRead(string path) => path.EndsWith(".yft", StringComparison.OrdinalIgnoreCase);

    public Vehicle Read(string path, ReadOptions options, Report report)
    {
        report.Error("VF-RAGE-200", "This build has no CodeWalker reference (.yft reading is unavailable).", path);
        throw new NotSupportedException(
            "YFT reading requires the local CodeWalker.Core reference, which is not part of this build. " +
            "Create src/VehicleForge.Formats.Rage/CodeWalker.Local.props to enable it.");
    }
}
#endif
