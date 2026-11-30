#if RAGE_SUPPORT
using System.Numerics;
using CodeWalker.GameFiles;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Core.Transforms;
using IrBone = VehicleForge.Core.Ir.Bone;
using IrTexture = VehicleForge.Core.Ir.Texture;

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

        // 2. Patch skeleton transforms from the SA frame positions (wheel bones first:
        //    the game positions wheels from the skeleton).
        var world = ComputeWorldByIndex(vehicle);
        var placed = CollectMeshes(vehicle, rig, world);
        var lift = ComputeGroundLift(placed);
        PatchSkeleton(vehicle, skeleton, rig, lift, report);

        // 3. Replace the geometry of every LOD with the IR meshes (model space, skinned
        //    to the template bone each part maps to).
        var triangles = ReplaceGeometry(vehicle, drawable, placed, lift, report);

        // 4. Replace the shader set from the IR materials (MaterialMap shader roles).
        //    The fragment's physics children (wheels, hubs, glass shards) keep their
        //    template geometry: their shader ids must be remapped into the new set,
        //    or CodeWalker/the game dereference a null shader (crash, verified M5).
        var shaderCount = ReplaceShaders(vehicle, drawable, fragment, report);

        // 5. Bounding boxes of the drawable: recompute from the new geometry.
        UpdateBounds(drawable, report);

        // 6. Write the .yft (Legacy 162; this CodeWalker build writes legacy only).
        var yftBytes = new YftFile { Fragment = fragment }.Save();
        var yftPath = Path.Combine(outputDirectory, name + ".yft");
        File.WriteAllBytes(yftPath, yftBytes);
        report.Info("VF-SAW-310", $"Wrote {yftBytes.Length} bytes to '{yftPath}' ({skeleton.Bones?.Items?.Length ?? 0} bones, {shaderCount} shaders).", yftPath);

        // 7. The .ytd: build a fresh dictionary from the IR textures.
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

    /// <summary>
    /// Move the template's wheel bones to the SA wheel positions. Only wheels are
    /// moved: the template's body bones (chassis etc.) already form a valid V
    /// skeleton, and SA frame transforms for doors/hoods would need pivot math
    /// (RigBuild pivots) that is only trustworthy for doors on real test.
    /// SA-to-V body offsets are applied at the geometry level instead.
    /// </summary>
    private static void PatchSkeleton(Vehicle vehicle, Skeleton skeleton, VBoneRig? rig, float lift, Report report)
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

        var moved = 0;

        // Wheels: template bone translation := SA wheel world position (relative to
        // the wheel's parent bone in the template).
        foreach (var bone in bones)
        {
            if (bone.Name is null || !rig.WheelPositions.TryGetValue(bone.Name, out var saPosition))
            {
                continue;
            }

            // Compute the target local translation: subtract the parent's world
            // translation (parents are assumed to carry no rotation for wheels —
            // verified on stock vehicles where wheel parents are the root/chassis).
            var parentWorld = bone.ParentIndex >= 0 && bone.ParentIndex < bones.Length
                ? AbsoluteTranslation(bones, bone.ParentIndex)
                : SharpDX.Vector3.Zero;

            bone.Translation = new SharpDX.Vector3(saPosition.X, saPosition.Y, saPosition.Z + lift) - parentWorld;
            bone.Scale = new SharpDX.Vector3(1, 1, 1);
            moved++;
        }

        if (moved > 0)
        {
            skeleton.BuildTransformations();
            report.Info("VF-SAW-312", $"Moved {moved} wheel bones to the SA positions.");
        }
        else
        {
            report.Warn("VF-SAW-303", "No wheel bones matched the SA wheel positions; the template's skeleton is kept as-is.");
        }
    }

    private static SharpDX.Vector3 AbsoluteTranslation(CodeWalker.GameFiles.Bone[] bones, int index)
    {
        var position = new SharpDX.Vector3();
        var current = bones[index];
        var guard = 0;
        while (current is not null && guard++ < 128)
        {
            position += SharpDX.Vector3.Transform(current.Translation, current.Rotation);
            current = current.ParentIndex >= 0 && current.ParentIndex < bones.Length ? bones[current.ParentIndex] : null;
        }

        return position;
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
    private sealed record PlacedMesh(Mesh Mesh, Matrix4x4 World, string VBone);

    /// <summary>
    /// All renderable IR meshes: intact, highest-detail parts only. Mesh positions are
    /// frame-local in the IR, so each carries its frame's world matrix.
    /// </summary>
    private static List<PlacedMesh> CollectMeshes(Vehicle vehicle, VBoneRig? rig, Matrix4x4[] world)
    {
        var placed = new List<PlacedMesh>();
        foreach (var part in vehicle.Parts)
        {
            if (part.State != PartState.Intact || part.BoneIndex < 0 || part.BoneIndex >= vehicle.Skeleton.Count)
            {
                continue;
            }

            var boneName = vehicle.Skeleton[part.BoneIndex].Name;
            var vBone = rig?.BoneMap.GetValueOrDefault(boneName, boneName) ?? boneName;
            foreach (var mesh in part.Meshes.Where(m => m.LodLevel == 0 && m.Positions.Count > 0 && m.Indices.Count >= 3))
            {
                placed.Add(new PlacedMesh(mesh, world[part.BoneIndex], vBone));
            }
        }

        return placed;
    }

    /// <summary>V vehicles stand with the wheels' lowest point at z=0; SA models usually do not.</summary>
    private static float ComputeGroundLift(List<PlacedMesh> placed)
    {
        var minZ = float.MaxValue;
        foreach (var item in placed)
        {
            foreach (var p in item.Mesh.Positions)
            {
                minZ = MathF.Min(minZ, Vector3.Transform(p, item.World).Z);
            }
        }

        return minZ == float.MaxValue ? 0f : -minZ;
    }

    private static DrawableModel[]?[] LodModelSets(FragDrawable drawable) =>
    [
        drawable.DrawableModels?.High,
        drawable.DrawableModels?.Med,
        drawable.DrawableModels?.Low,
        drawable.DrawableModels?.VLow,
    ];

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

    private static T? FindByShaderName<T>(IReadOnlyDictionary<string, T> byName, string? shaderName) where T : class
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
    private static int ReplaceGeometry(Vehicle vehicle, FragDrawable drawable, List<PlacedMesh> placed, float lift, Report report)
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

        var shaderMap = vehicle.Extras.TryGetValue("v.shaderMap", out var mapObj) && mapObj is Dictionary<string, string> map
            ? map
            : [];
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

            var newGeometries = new List<DrawableGeometry>();
            foreach (var group in placed.GroupBy(p => p.Mesh.MaterialIndex).OrderBy(g => g.Key))
            {
                var materialName = group.Key >= 0 && group.Key < vehicle.Materials.Count ? vehicle.Materials[group.Key].Name : null;
                var shaderName = materialName is not null && shaderMap.TryGetValue(materialName, out var s) ? s : null;
                var template = FindByShaderName(templateByShader, shaderName) ?? fallbackTemplate;

                foreach (var chunk in ChunkByVertexLimit(group.ToList()))
                {
                    var geometry = BuildGeometry(chunk, template, boneIndexByName, lift, drawable, unmapped, report);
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
                target.Geometries = newGeometries.ToArray();
                target.GeometriesCount1 = (ushort)newGeometries.Count;
                target.GeometriesCount2 = (ushort)newGeometries.Count;
                target.GeometriesCount3 = (ushort)newGeometries.Count;
                target.ShaderMapping = newGeometries.Select(g => g.ShaderID).ToArray();
                target.BoundsData = BuildBoundsData(newGeometries);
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

        report.Info("VF-SAW-313", $"Replaced geometry from {placed.Count} IR meshes, {highTriangles} triangles in the High LOD, ground lift {lift:F2} m.");
        if (highTriangles == 0)
        {
            report.Warn("VF-SAW-304", "No IR geometry could be written; output equals the template.", vehicle.Name);
        }

        return highTriangles;
    }

    private static string ShaderKey(string role, Material material) => $"{role}|{material.Textures.Diffuse}";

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
        float lift,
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
        var liftVector = new Vector3(0, 0, lift);

        foreach (var item in meshes)
        {
            var mesh = item.Mesh;
            var baseVertex = positions.Count;

            var boneIndex = 0;
            if (!boneIndexByName.TryGetValue(item.VBone, out boneIndex))
            {
                boneIndex = 0;
                unmapped.Add(item.VBone);
            }

            // Skin indices refer to the geometry's palette, not to the skeleton.
            var slot = Array.IndexOf(bonePalette, (ushort)boneIndex);
            if (slot < 0)
            {
                slot = 0;
                unmapped.Add(item.VBone);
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
                positions.Add(Vector3.Transform(mesh.Positions[i], item.World) + liftVector);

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
    /// Replaces the shader list with one ShaderFX per distinct IR shader role
    /// (from MaterialMap). Each shader gets the stock parameter layout from
    /// the template's shader of the same role when available; otherwise the
    /// first texture parameter set is kept and the diffuse texture swapped.
    /// </summary>
    private static int ReplaceShaders(Vehicle vehicle, FragDrawable drawable, FragType fragment, Report report)
    {
        var shaderMap = vehicle.Extras.TryGetValue("v.shaderMap", out var mapObj) && mapObj is Dictionary<string, string> map
            ? map
            : [];

        // One shader per distinct (role, diffuse texture): the texture lives in the shader
        // parameters, so materials sharing a role but not a texture need separate shaders.
        var shadersByKey = new Dictionary<string, (string Role, string? Diffuse)>(StringComparer.OrdinalIgnoreCase);
        foreach (var material in vehicle.Materials)
        {
            if (!shaderMap.TryGetValue(material.Name, out var shader))
            {
                continue;
            }

            shadersByKey.TryAdd(ShaderKey(shader, material), (shader, material.Textures.Diffuse));
        }

        var existing = drawable.ShaderGroup?.Shaders?.data_items ?? [];
        var existingByName = existing
            .Where(s => s is not null)
            .GroupBy(s => YftReader.ResolveShaderName(s!.Name), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First()!, StringComparer.OrdinalIgnoreCase);
        var newShaders = new List<ShaderFX>();
        var shaderIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // shader key -> index in the new set

        foreach (var (key, (shaderName, diffuse)) in shadersByKey)
        {
            // Find a template shader of the same name or family; clone it so the parameter
            // layout (all the CBuffer defaults the game expects) is preserved.
            var template = FindByShaderName(existingByName, shaderName);

            if (template is not null)
            {
                shaderIndexByName[key] = newShaders.Count;
                newShaders.Add(CloneShaderWithTexture(template, diffuse, report));
            }
            else
            {
                // No template shader of this role: reuse the first template shader's
                // parameters but stamp the new name — the game's shader cache is keyed
                // by name, and unknown-parameter mismatches are risky, so report it.
                var fallback = existing.FirstOrDefault();
                if (fallback is not null)
                {
                    var clone = CloneShaderWithTexture(fallback, diffuse, report);
                    clone.Name = new MetaHash(JenkHash.GenHash(shaderName));
                    clone.FileName = new MetaHash(JenkHash.GenHash(shaderName + ".sps"));
                    shaderIndexByName[key] = newShaders.Count;
                    newShaders.Add(clone);
                    report.Warn("VF-SAW-305",
                        $"Shader '{shaderName}' has no template match; cloned '{YftReader.ResolveShaderName(fallback.Name)}' parameters. " +
                        "The parameter set may not match the shader.", shaderName);
                }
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

        // Assign shader ids to every rebuilt geometry (all LODs) from the shader name
        // recorded for it in ReplaceGeometry; anything unmapped uses the first shader.
        var geometryShader = vehicle.Extras.TryGetValue("v.geometryShader", out var gsObj)
            && gsObj is Dictionary<DrawableGeometry, string> gs ? gs : null;
        foreach (var models in LodModelSets(drawable))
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
                        && geometryShader.TryGetValue(geometry, out var shaderName)
                        && shaderIndexByName.TryGetValue(shaderName, out var shaderIndex)
                        ? (ushort)shaderIndex
                        : (ushort)0;
                }

                model.ShaderMapping = model.Geometries.Select(g => g.ShaderID).ToArray();
            }
        }

        // The physics children (wheels, hubs, glass shards) keep their template
        // geometry with ids from the OLD shader set. Two-step fix:
        //   1. append every old shader the children still reference to the new list;
        //   2. remap the children's geometry ids to the appended copies.
        // Without this, AssignGeometryShaders resolves the old id to null and the
        // renderer NREs (CodeWalker crash, game crash — verified M5).
        var children = FragmentChildren(fragment).ToList();
        var oldIndexToNew = new Dictionary<int, int>();
        foreach (var child in children)
        {
            // NOTE: `existing` (the ORIGINAL template shader list) is used here, not
            // the live ShaderGroup — the group was already replaced with the new list.
            foreach (var models in new[] { child.DrawableModels?.High, child.DrawableModels?.Med, child.DrawableModels?.Low, child.DrawableModels?.VLow })
            {
                foreach (var model in models ?? [])
                {
                    if (model?.Geometries is null)
                    {
                        continue;
                    }

                    foreach (var geometry in model.Geometries)
                    {
                        var oldId = geometry.ShaderID;
                        if (oldId >= existing.Length || existing[oldId] is null)
                        {
                            continue;
                        }

                        if (!oldIndexToNew.TryGetValue(oldId, out var newId))
                        {
                            // Append a copy of the old shader so its parameters survive.
                            oldIndexToNew[oldId] = newId = newShaders.Count;
                            newShaders.Add(existing[oldId]);
                        }

                        geometry.ShaderID = (ushort)newId;
                    }

                    model.ShaderMapping = model.Geometries.Select(g => g.ShaderID).ToArray();
                }
            }

            child.BuildRenderMasks();
        }

        // The shader list grew: re-assign the array on the group (counts included).
        group.Shaders.data_items = newShaders.ToArray();
        group.ShadersCount1 = (ushort)newShaders.Count;

        drawable.BuildRenderMasks();
        report.Info("VF-SAW-314", $"Shader set replaced: {newShaders.Count} shaders ({string.Join(", ", newShaders.Select(s => YftReader.ResolveShaderName(s.Name)))}); {oldIndexToNew.Count} child shaders carried over.");
        return newShaders.Count;
    }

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
        var hashes = new MetaName[templateHashes.Length];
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

            // Texture parameters: swap the diffuse sampler's TextureBase to the new name.
            if (p.DataType == 0 && p.Data is TextureBase tex)
            {
                var name = ShaderParamNameLookup.Resolve((uint)(hashes.Length > i ? hashes[i] : default));
                if (diffuseTexture is { Length: > 0 } && name.Contains("diffuse", StringComparison.OrdinalIgnoreCase))
                {
                    copy.Data = new TextureBase
                    {
                        Name = diffuseTexture,
                        NameHash = JenkHash.GenHash(diffuseTexture),
                        UsageData = tex.UsageData,
                        ExtraFlags = tex.ExtraFlags,
                    };
                }
                else
                {
                    copy.Data = new TextureBase
                    {
                        Name = tex.Name,
                        NameHash = tex.NameHash,
                        UsageData = tex.UsageData,
                        ExtraFlags = tex.ExtraFlags,
                    };
                }
            }

            parameters[i] = copy;
        }

        Array.Copy(templateHashes, hashes, templateHashes.Length);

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

    private static void UpdateBounds(FragDrawable drawable, Report report)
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
                $"Drawable bounds: ({min.X:F2}..{max.X:F2}, {min.Y:F2}..{max.Y:F2}, {min.Z:F2}..{max.Z:F2}).");
        }
    }

    // ---- ytd ----

    private static byte[] BuildYtd(Vehicle vehicle, Report report)
    {
        var textures = new List<CodeWalker.GameFiles.Texture>();
        foreach (var irTexture in vehicle.Textures)
        {
            // BC1 (DXT1) for opaque textures, BC3 (DXT5) where alpha matters.
            var hasAlpha = HasAlpha(irTexture.Pixels);
            var format = hasAlpha ? CodeWalker.GameFiles.TextureFormat.D3DFMT_DXT5 : CodeWalker.GameFiles.TextureFormat.D3DFMT_DXT1;
            var encoded = hasAlpha ? BcEncoder.EncodeBc3(irTexture.Pixels, irTexture.Width, irTexture.Height) : BcEncoder.EncodeBc1(irTexture.Pixels, irTexture.Width, irTexture.Height);

            var cw = new CodeWalker.GameFiles.Texture
            {
                Name = irTexture.Name,
                NameHash = JenkHash.GenHash(irTexture.Name),
                Width = (ushort)irTexture.Width,
                Height = (ushort)irTexture.Height,
                Depth = 1,
                Format = format,
                Levels = 1,
                Stride = (ushort)(Math.Max(1, irTexture.Width / 4) * (hasAlpha ? 16 : 8)),
                Data = new TextureData { FullData = encoded },
            };
            textures.Add(cw);
        }

        var dict = new TextureDictionary();
        dict.BuildFromTextureList(textures);

        var ytd = new YtdFile { TextureDict = dict };
        return ytd.Save();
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
