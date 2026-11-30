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
        PatchSkeleton(vehicle, skeleton, rig, report);

        // 3. Replace geometry per bone: map IR parts to template bones by V bone name,
        //    rebuild each DrawableModel's geometries from the IR meshes.
        var triangles = ReplaceGeometry(vehicle, drawable, rig, report);

        // 4. Replace the shader set from the IR materials (MaterialMap shader roles).
        var shaderCount = ReplaceShaders(vehicle, drawable, report);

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
    private static void PatchSkeleton(Vehicle vehicle, Skeleton skeleton, VBoneRig? rig, Report report)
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

        var world = ComputeWorldTransforms(vehicle);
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

            bone.Translation = new SharpDX.Vector3(saPosition.X, saPosition.Y, saPosition.Z) - parentWorld;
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

    private static Dictionary<string, Matrix4x4> ComputeWorldTransforms(Vehicle vehicle)
    {
        var world = new Dictionary<string, Matrix4x4>(StringComparer.OrdinalIgnoreCase);
        var byIndex = new Matrix4x4[vehicle.Skeleton.Count];

        Matrix4x4 World(int i)
        {
            if (i < 0)
            {
                return Matrix4x4.Identity;
            }

            if (byIndex[i] == default)
            {
                var bone = vehicle.Skeleton[i];
                byIndex[i] = bone.LocalTransform * World(bone.ParentIndex);
            }

            return byIndex[i];
        }

        for (var i = 0; i < vehicle.Skeleton.Count; i++)
        {
            world[vehicle.Skeleton[i].Name] = World(i);
        }

        return world;
    }

    // ---- geometry ----

    /// <summary>
    /// For each template DrawableModel bound to a bone the IR maps to, replace the
    /// geometries with IR meshes. Unmapped template models (hubs, glass meshes,
    /// LOD shells) keep their template geometry — the vehicle keeps a valid V body;
    /// the SA mesh overlays it. This is the replace tier: geometry that maps is SA,
    /// everything else stays stock.
    /// </summary>
    private static int ReplaceGeometry(Vehicle vehicle, FragDrawable drawable, VBoneRig? rig, Report report)
    {
        if (rig is null)
        {
            return 0;
        }

        // IR meshes grouped by V bone name (via the rig); each part's meshes go to
        // the mapped template bone. Multiple parts on one bone merge.
        var meshesByBone = new Dictionary<string, List<Mesh>>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in vehicle.Parts.Where(p => p.Meshes.Count > 0 && p.State == PartState.Intact))
        {
            var boneName = part.BoneIndex >= 0 && part.BoneIndex < vehicle.Skeleton.Count
                ? vehicle.Skeleton[part.BoneIndex].Name
                : part.Name;
            var vBone = rig.BoneMap.GetValueOrDefault(boneName, boneName);
            if (!meshesByBone.TryGetValue(vBone, out var list))
            {
                meshesByBone[vBone] = list = [];
            }

            list.AddRange(part.Meshes);
        }

        // Geometry order: bone model order (the loop below), then material group order
        // within each model. Record the IR material index of each new geometry so
        // ReplaceShaders can map it to a shader; index = sequence over all models.
        var shaderMap = vehicle.Extras.TryGetValue("v.shaderMap", out var mapObj) && mapObj is Dictionary<string, string> map
            ? map
            : [];
        var geometryShaderBySequence = new Dictionary<int, string>();

        var replaced = 0;
        var geometrySequence = 0;
        foreach (var model in drawable.DrawableModels?.High ?? [])
        {
            if (model?.Geometries is null)
            {
                continue;
            }

            var boneIndex = model.BoneIndex;
            var boneName = boneIndex >= 0 && drawable.Skeleton?.Bones?.Items is { } items && boneIndex < items.Length
                ? items[boneIndex].Name
                : null;
            if (boneName is null || !meshesByBone.TryGetValue(boneName, out var meshes) || meshes.Count == 0)
            {
                geometrySequence += model.Geometries.Length; // untouched template geometries keep their slots
                continue;
            }

            // Keep the template's geometry layout (PNCT etc.) but rebuild the vertex
            // and index buffers from the IR mesh. IR meshes with the same bone merge
            // into one geometry per material.
            var newGeometries = new List<DrawableGeometry>();
            foreach (var group in meshes.GroupBy(m => m.MaterialIndex))
            {
                var geometry = BuildGeometry(group.ToList(), drawable, boneIndex, report);
                if (geometry is not null)
                {
                    newGeometries.Add(geometry);
                    var materialName = group.Key >= 0 && group.Key < vehicle.Materials.Count
                        ? vehicle.Materials[group.Key].Name
                        : null;
                    if (materialName is not null && shaderMap.TryGetValue(materialName, out var shaderName))
                    {
                        geometryShaderBySequence[geometrySequence + newGeometries.Count - 1] = shaderName;
                    }
                }
            }

            if (newGeometries.Count == 0)
            {
                geometrySequence += model.Geometries.Length;
                continue;
            }

            model.Geometries = newGeometries.ToArray();
            model.GeometriesCount1 = (ushort)newGeometries.Count;
            model.GeometriesCount2 = (ushort)newGeometries.Count;
            model.GeometriesCount3 = (ushort)newGeometries.Count;
            model.ShaderMapping = BuildShaderMapping(vehicle, newGeometries);
            model.BoundsData = BuildBoundsData(newGeometries);
            replaced += newGeometries.Sum(g => (int)g.TrianglesCount);
            geometrySequence += newGeometries.Count;
        }

        vehicle.Extras["v.geometryShader"] = geometryShaderBySequence;

        report.Info("VF-SAW-313", $"Replaced geometry on {meshesByBone.Count} bones, {replaced} triangles total.");
        if (replaced == 0)
        {
            report.Warn("VF-SAW-304", "No IR geometry matched any template bone; output equals the template.", vehicle.Name);
        }

        return replaced;
    }

    private static ushort[] BuildShaderMapping(Vehicle vehicle, List<DrawableGeometry> geometries)
    {
        // Geometry shader ids were assigned during BuildGeometry (index into the
        // shader array built by ReplaceShaders — stored on the geometry already).
        var mapping = new ushort[geometries.Count];
        for (var i = 0; i < geometries.Count; i++)
        {
            mapping[i] = geometries[i].ShaderID;
        }

        return mapping;
    }

    private static AABB_s[] BuildBoundsData(List<DrawableGeometry> geometries)
    {
        var bounds = new AABB_s[geometries.Count + 1];
        var min = new SharpDX.Vector3(float.MaxValue);
        var max = new SharpDX.Vector3(float.MinValue);
        for (var i = 0; i < geometries.Count; i++)
        {
            var geom = geometries[i];
            var vd = geom.VertexBuffer?.Data1 ?? geom.VertexBuffer?.Data2;
            for (var v = 0; v < geom.VerticesCount; v++)
            {
                var p = vd!.GetVector3(v, 0);
                min = SharpDX.Vector3.Min(min, p);
                max = SharpDX.Vector3.Max(max, p);
            }

            bounds[i + 1] = new AABB_s { Min = new SharpDX.Vector4(min, 0), Max = new SharpDX.Vector4(max, 0) };
        }

        bounds[0] = new AABB_s { Min = new SharpDX.Vector4(min, 0), Max = new SharpDX.Vector4(max, 0) }; // model-level bound
        return bounds;
    }

    /// <summary>Builds one DrawableGeometry from IR meshes of one material.</summary>
    private static DrawableGeometry? BuildGeometry(List<Mesh> meshes, FragDrawable drawable, int boneIndex, Report report)
    {
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        var hasNormals = meshes.All(m => m.Normals is not null);
        var hasUvs = meshes.All(m => m.UV0 is not null);

        foreach (var mesh in meshes)
        {
            var baseVertex = positions.Count;
            for (var i = 0; i < mesh.Positions.Count; i++)
            {
                positions.Add(mesh.Positions[i]);
                normals.Add(mesh.Normals is { } n && i < n.Count ? n[i] : Vector3.UnitZ);
                uvs.Add(mesh.UV0 is { } u && i < u.Count ? u[i] : Vector2.Zero);
            }

            foreach (var index in mesh.Indices)
            {
                indices.Add(baseVertex + index);
            }
        }

        if (positions.Count == 0 || indices.Count == 0)
        {
            return null;
        }

        if (positions.Count > ushort.MaxValue)
        {
            report.Error("VF-SAW-101", $"Merged mesh has {positions.Count} vertices (max {ushort.MaxValue}); split by material failed.", drawable.Name);
            return null;
        }

        // The geometry's bone palette: skin indices refer to entries of this list,
        // not to the skeleton directly. The template's palette (all 80 bones) is
        // inherited; an empty palette makes the skinned mesh unrenderable.
        var templateGeom = drawable.DrawableModels?.High?.FirstOrDefault()?.Geometries?.FirstOrDefault();
        var info = templateGeom?.VertexBuffer?.Info;
        var bonePalette = templateGeom?.BoneIds ?? [];
        var paletteSlot = Array.IndexOf(bonePalette, (ushort)Math.Clamp(boneIndex, 0, ushort.MaxValue));
        if (paletteSlot < 0)
        {
            // The model's bone is not in the palette: fall back to the first entry.
            paletteSlot = 0;
            report.Warn("VF-SAW-307",
                $"Bone {boneIndex} is not in the template's bone palette; the geometry binds to palette entry 0.",
                drawable.Name);
        }

        var vertexStride = info?.Stride ?? 36;
        var vertexBytes = new byte[positions.Count * vertexStride];
        var declaration = info;

        if (declaration is null)
        {
            report.Error("VF-SAW-102", "Template has no vertex declaration to inherit.", drawable.Name);
            return null;
        }

        var vd = new VertexData
        {
            VertexStride = vertexStride,
            VertexCount = positions.Count,
            Info = declaration,
            VertexType = (VertexType)declaration.Flags,
            VertexBytes = vertexBytes,
        };

        // Component indices from the declaration's semantic bits (VertexSemantics:
        // 0=Position, 1=BlendWeights, 2=BlendIndices, 3=Normal, 4/5=Colour, 6=TexCoord).
        // The template's vehicle layout is skinned (PBBNCTT), so the blend weights
        // and indices MUST be written: a vertex with zero weights collapses to the
        // origin and does not render at all (verified M5).
        var normalIndex = ComponentIndex(declaration.Flags, VertexSemantics.Normal);
        var texIndex = ComponentIndex(declaration.Flags, VertexSemantics.TexCoord0);
        var colourIndex = ComponentIndex(declaration.Flags, VertexSemantics.Colour0);
        var weightsIndex = ComponentIndex(declaration.Flags, VertexSemantics.BlendWeights);
        var indicesIndex = ComponentIndex(declaration.Flags, VertexSemantics.BlendIndices);
        var positionIndex = ComponentIndex(declaration.Flags, VertexSemantics.Position);

        for (var i = 0; i < positions.Count; i++)
        {
            vd.SetVector3(i, positionIndex, new SharpDX.Vector3(positions[i].X, positions[i].Y, positions[i].Z));
            if (normalIndex >= 0)
            {
                var n = normals[i];
                vd.SetVector3(i, normalIndex, new SharpDX.Vector3(n.X, n.Y, n.Z));
            }

            if (texIndex >= 0)
            {
                var uv = uvs[i];
                vd.SetVector2(i, texIndex, new SharpDX.Vector2(uv.X, uv.Y));
            }

            // Blend data: rigid bind to the model's bone with full weight. The
            // stock layout puts the single influence in slot 2 (weights
            // (0,0,255,0), indices (0,0,bone,0)) — the renderer expects that
            // exact shape (verified against stock sultan).
            if (weightsIndex >= 0)
            {
                vd.SetColour(i, weightsIndex, new SharpDX.Color(0, 0, 255, 0));
            }

            if (indicesIndex >= 0)
            {
                vd.SetColour(i, indicesIndex, new SharpDX.Color(0, 0, paletteSlot, 0));
            }

            // Vertex colour: opaque white (alpha 255) — a zero alpha hides the mesh.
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
            Indices = indices.Select(i => (ushort)i).ToArray(),
            IndicesCount = (uint)indices.Count,
        };

        var geometry = new DrawableGeometry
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
        };

        _ = hasNormals;
        _ = hasUvs;
        return geometry;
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
    private static int ReplaceShaders(Vehicle vehicle, FragDrawable drawable, Report report)
    {
        var shaderMap = vehicle.Extras.TryGetValue("v.shaderMap", out var mapObj) && mapObj is Dictionary<string, string> map
            ? map
            : [];

        // Distinct shaders by name, with the diffuse texture each maps to.
        var shadersByRole = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase); // role shader -> diffuse texture
        foreach (var material in vehicle.Materials)
        {
            if (!shaderMap.TryGetValue(material.Name, out var shader))
            {
                continue;
            }

            if (!shadersByRole.ContainsKey(shader))
            {
                shadersByRole[shader] = material.Textures.Diffuse;
            }
        }

        var existing = drawable.ShaderGroup?.Shaders?.data_items ?? [];
        var newShaders = new List<ShaderFX>();

        foreach (var (shaderName, diffuse) in shadersByRole)
        {
            // Find a template shader with the same name; clone it so the parameter
            // layout (all the CBuffer defaults the game expects) is preserved.
            var template = existing.FirstOrDefault(s =>
                YftReader.ResolveShaderName(s!.Name) == shaderName);

            if (template is not null)
            {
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

        // Assign shader ids to the geometries we created: each rebuilt geometry carried
        // its IR material's shader name through Extras (set in ReplaceGeometry).
        var shaderIndexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < newShaders.Count; i++)
        {
            shaderIndexByName[YftReader.ResolveShaderName(newShaders[i].Name)] = i;
        }

        var geometryShader = vehicle.Extras.TryGetValue("v.geometryShader", out var gsObj) && gsObj is Dictionary<int, string> gs ? gs : null;
        var geometrySequence = 0;
        foreach (var model in drawable.DrawableModels?.High ?? [])
        {
            foreach (var geometry in model?.Geometries ?? [])
            {
                if (geometryShader is not null && geometrySequence < geometryShader.Count
                    && geometryShader.TryGetValue(geometrySequence, out var shaderName)
                    && shaderIndexByName.TryGetValue(shaderName, out var shaderIndex))
                {
                    geometry.ShaderID = (ushort)shaderIndex;
                }

                geometrySequence++;
            }
        }

        // Remap ShaderMapping arrays to the new ids.
        foreach (var model in drawable.DrawableModels?.High ?? [])
        {
            if (model?.Geometries is null)
            {
                continue;
            }

            model.ShaderMapping = new ushort[model.Geometries.Length];
            for (var i = 0; i < model.Geometries.Length; i++)
            {
                model.ShaderMapping[i] = model.Geometries[i].ShaderID;
            }
        }

        drawable.BuildRenderMasks();
        report.Info("VF-SAW-314", $"Shader set replaced: {newShaders.Count} shaders ({string.Join(", ", shaderIndexByName.Keys)}).");
        return newShaders.Count;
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
