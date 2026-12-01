using System.Numerics;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Preview;

/// <summary>
/// Exports a Vehicle IR to a .glb for the preview UI and external viewers.
/// IR is right-handed Z-up; glTF is right-handed Y-up, so the whole scene is
/// wrapped in a Z-up→Y-up basis transform (R12).
/// </summary>
public sealed class GltfExporter
{
    private static readonly Matrix4x4 ZupToYup = Matrix4x4.CreateRotationX(-MathF.PI / 2f);

    public string Export(Vehicle vehicle, string outputPath, Report report)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(report);

        var scene = new SceneBuilder(vehicle.Name);

        // Node hierarchy from bones.
        var nodeBuilders = new NodeBuilder[vehicle.Skeleton.Count];
        for (var i = 0; i < vehicle.Skeleton.Count; i++)
        {
            var bone = vehicle.Skeleton[i];
            var node = new NodeBuilder(bone.Name);
            nodeBuilders[i] = node;
            SetLocalTransform(node, bone.LocalTransform);
        }

        for (var i = 0; i < nodeBuilders.Length; i++)
        {
            var parent = vehicle.Skeleton[i].ParentIndex;
            if (parent >= 0 && parent < nodeBuilders.Length)
            {
                nodeBuilders[parent].AddNode(nodeBuilders[i]);
            }
            else
            {
                scene.AddNode(nodeBuilders[i]);
            }
        }

        // Materials.
        var materialBuilders = vehicle.Materials
            .Select(m => CreateMaterial(m, vehicle, report))
            .ToArray();

        // Meshes per part, bound to their bone node.
        var previewWheels = BuildPreviewWheels(vehicle, report);
        foreach (var part in vehicle.Parts)
        {
            var partMeshes = previewWheels.TryGetValue(part, out var wheelMeshes) ? wheelMeshes : part.Meshes;
            if (partMeshes.Count == 0) continue;

            // Low-detail variants overlap the intact parts and the game shows only one at
            // a time, so they are skipped. Damaged variants ARE exported (as their own
            // node) so the viewer can switch between intact and damaged.
            if (Core.Mapping.FrameNameMap.IsLowDetail(part.Name)) continue;

            var node = part.BoneIndex >= 0 && part.BoneIndex < nodeBuilders.Length
                ? nodeBuilders[part.BoneIndex]
                : null;

            // Both variants get their own child node under the bone node: the frame
            // transform is inherited and each variant can be toggled independently.
            // The name is the frame name for both; SharpGLTF dedupes duplicates and
            // the tree/pairing logic reads vfVariantBase from the extras instead.
            if (part.State == PartState.Damaged || node is not null)
            {
                var variantNode = new NodeBuilder(part.Name);
                variantNode.Extras = new System.Text.Json.Nodes.JsonObject
                {
                    ["vfPartState"] = part.State == PartState.Damaged ? "Damaged" : "Intact",
                    ["vfPartName"] = part.Name,
                    ["vfVariantBase"] = Core.Mapping.FrameNameMap.VariantBaseName(part.Name),
                    ["vfLodLevel"] = part.Meshes.Count > 0 ? part.Meshes.Max(m => m.LodLevel) : 0,
                };
                foreach (var mesh in partMeshes)
                {
                    scene.AddRigidMesh(BuildMesh(mesh, materialBuilders, report), variantNode);
                }

                node!.AddNode(variantNode);
                continue;
            }

            foreach (var mesh in partMeshes)
            {
                // Part without a bone: a standalone root node.
                var looseNode = new NodeBuilder(part.Name);
                looseNode.Extras = new System.Text.Json.Nodes.JsonObject
                {
                    ["vfPartState"] = "Intact",
                    ["vfPartName"] = part.Name,
                    ["vfVariantBase"] = Core.Mapping.FrameNameMap.VariantBaseName(part.Name),
                };
                scene.AddRigidMesh(BuildMesh(mesh, materialBuilders, report), looseNode);
                scene.AddNode(looseNode);
            }
        }

        // M7 task 9: collision overlay — the collision set as its own named node
        // the viewer can toggle (vfCollision=true in the node extras).
        if (vehicle.Collision is { Meshes.Count: > 0 } collision)
        {
            var collisionNode = new NodeBuilder("vf_collision");
            collisionNode.Extras = new System.Text.Json.Nodes.JsonObject
            {
                ["vfCollision"] = true,
            };
            foreach (var mesh in collision.Meshes)
            {
                var material = new MaterialBuilder("vf_collision_mat")
                    .WithDoubleSide(true)
                    .WithAlpha(SharpGLTF.Materials.AlphaMode.BLEND);
                material.WithMetallicRoughnessShader();
                material.UseChannel(KnownChannel.BaseColor).Parameters.CombinedVector = new Vector4(0, 1, 1, 0.25f);
                scene.AddRigidMesh(BuildCollisionMesh(mesh, material, report), collisionNode);
            }

            scene.AddNode(collisionNode);
        }

        scene.ApplyBasisTransform(ZupToYup, "vf_basis");

        var model = scene.ToGltf2();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        model.SaveGLB(outputPath);
        report.Info("VF-GLTF-100", $"Exported glTF to '{outputPath}'.");
        return outputPath;
    }

    private static readonly SemanticTag[] WheelCorners =
    [
        SemanticTag.WheelFrontLeft, SemanticTag.WheelFrontRight,
        SemanticTag.WheelRearLeft, SemanticTag.WheelRearRight,
    ];

    /// <summary>
    /// Preview only; the IR stays as in the file. Stock SA DFFs hold one wheel mesh on the
    /// generic "wheel" frame and empty wheel dummies, and the game clones the wheel onto each
    /// dummy at load. To show that in the GLB, returns per-part mesh lists for the empty wheel
    /// dummies (mirrored on the left) and an empty list for the template so it is not drawn
    /// at its own frame. Parts that already carry a wheel mesh are left alone.
    /// </summary>
    private static Dictionary<Part, List<Core.Ir.Mesh>> BuildPreviewWheels(Vehicle vehicle, Report report)
    {
        var result = new Dictionary<Part, List<Core.Ir.Mesh>>();
        var template = vehicle.Parts.FirstOrDefault(p => p.SemanticTag == SemanticTag.Wheel && p.Meshes.Count > 0);
        if (template is null)
        {
            return result;
        }

        foreach (var part in vehicle.Parts)
        {
            if (part.Meshes.Count > 0 || !WheelCorners.Contains(part.SemanticTag))
            {
                continue;
            }

            var isLeft = part.SemanticTag is SemanticTag.WheelFrontLeft or SemanticTag.WheelRearLeft;
            result[part] = template.Meshes.Select(source => new Core.Ir.Mesh
            {
                Name = $"{part.Name}/{source.Name}",
                Positions = isLeft ? source.Positions.Select(p => new Vector3(-p.X, p.Y, p.Z)).ToList() : source.Positions,
                Indices = isLeft ? FlipWinding(source.Indices) : source.Indices,
                Normals = isLeft ? source.Normals?.Select(n => new Vector3(-n.X, n.Y, n.Z)).ToList() : source.Normals,
                UV0 = source.UV0,
                UV1 = source.UV1,
                Colors = source.Colors,
                MaterialIndex = source.MaterialIndex,
                Source = source.Source,
            }).ToList();
        }

        if (result.Count > 0)
        {
            result[template] = [];
            report.Info("VF-GLTF-110", $"Preview: placed wheel template '{template.Name}' on {result.Count - 1} wheel dummies.");
        }

        return result;
    }

    private static List<int> FlipWinding(List<int> indices)
    {
        var flipped = new List<int>(indices.Count);
        for (var i = 0; i + 2 < indices.Count; i += 3)
        {
            flipped.Add(indices[i]);
            flipped.Add(indices[i + 2]);
            flipped.Add(indices[i + 1]);
        }

        return flipped;
    }

    private static MeshBuilder<MaterialBuilder, VertexPositionNormal, VertexTexture1, VertexEmpty> BuildMesh(Core.Ir.Mesh mesh, MaterialBuilder[] materials, Report report)
    {
        var builder = new MeshBuilder<MaterialBuilder, VertexPositionNormal, VertexTexture1, VertexEmpty>(mesh.Name);

        MaterialBuilder material;
        if (mesh.MaterialIndex >= 0 && mesh.MaterialIndex < materials.Length)
        {
            material = materials[mesh.MaterialIndex];
        }
        else
        {
            material = new MaterialBuilder(mesh.Name + "_default").WithDefaultColor();
            report.Warn("VF-GLTF-101", $"Mesh '{mesh.Name}' has no valid material; using a default.", mesh.Name);
        }

        var prim = builder.UsePrimitive(material);

        // RW triangle order in the struct is (v2, v1, v3) per 8-byte triangle record;
        // the reader already normalized to (v0, v1, v2) CCW-compatible order.
        var positions = mesh.Positions;
        var normals = mesh.Normals;
        var uv0 = mesh.UV0;

        if (normals is null or { Count: 0 })
        {
            // Compute flat normals from the triangle plane so the mesh still shades.
            normals = ComputeFlatNormals(positions, mesh.Indices).ToList();
        }
        else
        {
            // SA normals are not guaranteed unit length; glTF requires it.
            for (var i = 0; i < normals.Count; i++)
            {
                var n = normals[i];
                var length = n.Length();
                if (length > 1e-6f && MathF.Abs(length - 1f) > 1e-3f)
                {
                    normals[i] = n / length;
                }
            }
        }

        if (uv0 is { Count: > 0 })
        {
            for (var i = 0; i + 2 < mesh.Indices.Count; i += 3)
            {
                var a = mesh.Indices[i];
                var b = mesh.Indices[i + 1];
                var c = mesh.Indices[i + 2];
                prim.AddTriangle(
                    BuildVertex(positions[a], normals[a], uv0[a]),
                    BuildVertex(positions[b], normals[b], uv0[b]),
                    BuildVertex(positions[c], normals[c], uv0[c]));
            }
        }
        else
        {
            for (var i = 0; i + 2 < mesh.Indices.Count; i += 3)
            {
                var a = mesh.Indices[i];
                var b = mesh.Indices[i + 1];
                var c = mesh.Indices[i + 2];
                prim.AddTriangle(
                    BuildVertex(positions[a], normals[a]),
                    BuildVertex(positions[b], normals[b]),
                    BuildVertex(positions[c], normals[c]));
            }
        }

        return builder;
    }

    /// <summary>Collision mesh: untextured, flat-shaded (the viewer draws it translucent).</summary>
    private static MeshBuilder<MaterialBuilder, VertexPositionNormal, VertexEmpty, VertexEmpty> BuildCollisionMesh(CollisionMesh mesh, MaterialBuilder material, Report report)
    {
        var builder = new MeshBuilder<MaterialBuilder, VertexPositionNormal, VertexEmpty, VertexEmpty>("vf_collision_mesh");
        var prim = builder.UsePrimitive(material);
        var positions = mesh.Vertices;

        // Collision meshes from the YFT reader may reference vertex slots beyond the
        // visible vertex list (physics buffers are separate): clamp, and only emit
        // triangles whose indices are all valid.
        var emitted = 0;
        for (var i = 0; i + 2 < mesh.Indices.Count; i += 3)
        {
            var a = mesh.Indices[i];
            var b = mesh.Indices[i + 1];
            var c = mesh.Indices[i + 2];
            if (a >= positions.Count || b >= positions.Count || c >= positions.Count)
            {
                continue;
            }

            var normal = Vector3.Normalize(Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]));
            prim.AddTriangle(
                new VertexBuilder<VertexPositionNormal, VertexEmpty, VertexEmpty>(new VertexPositionNormal(positions[a], normal)),
                new VertexBuilder<VertexPositionNormal, VertexEmpty, VertexEmpty>(new VertexPositionNormal(positions[b], normal)),
                new VertexBuilder<VertexPositionNormal, VertexEmpty, VertexEmpty>(new VertexPositionNormal(positions[c], normal)));
            emitted++;
        }

        if (emitted == 0)
        {
            report.Info("VF-GLTF-110", "The collision mesh had no valid triangles; the collision overlay is empty.");
        }

        return builder;
    }

    private static VertexBuilder<VertexPositionNormal, VertexTexture1, VertexEmpty> BuildVertex(Vector3 position, Vector3 normal, Vector2 uv) =>
        new(new VertexPositionNormal(position, normal), new VertexTexture1(uv));

    private static VertexBuilder<VertexPositionNormal, VertexEmpty, VertexEmpty> BuildVertex(Vector3 position, Vector3 normal) =>
        new(new VertexPositionNormal(position, normal));

    private static Vector3[] ComputeFlatNormals(List<Vector3> positions, List<int> indices)
    {
        var normals = new Vector3[positions.Count];
        for (var i = 0; i + 2 < indices.Count; i += 3)
        {
            var a = positions[indices[i]];
            var b = positions[indices[i + 1]];
            var c = positions[indices[i + 2]];
            var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            normals[indices[i]] = normal;
            normals[indices[i + 1]] = normal;
            normals[indices[i + 2]] = normal;
        }

        return normals;
    }

    /// <summary>
    /// Preview tint for SA marker-colour materials, whose real colour is chosen by the game
    /// at runtime (paint from carcols, lights from the light state). Null for ordinary materials.
    /// </summary>
    private static Vector4? MarkerPreviewColor(Core.Ir.Material material)
    {
        switch (material.Role)
        {
            case MaterialRole.PaintPrimary:
            case MaterialRole.PaintSecondary:
                return Vector4.One;
            case MaterialRole.Light:
                var c = material.BaseColor;
                var isRear = c.X > 0.5f && c.Y < 0.3f || c.X is > 0.7f and < 0.75f;
                return isRear ? new Vector4(0.8f, 0.05f, 0.05f, 1f) : new Vector4(1f, 0.96f, 0.82f, 1f);
            default:
                return null;
        }
    }

    private static MaterialBuilder CreateMaterial(Core.Ir.Material material, Vehicle vehicle, Report report)
    {
        var builder = new MaterialBuilder(material.Name)
            .WithMetallicRoughnessShader();

        var baseColor = material.BaseColor;
        var marker = MarkerPreviewColor(material);
        var channel = builder.UseChannel(KnownChannel.BaseColor);

        // SA models carry placeholder material slots: black, no texture, no name.
        // They are not drawn in the game either - skip them instead of painting
        // the panels black.
        if (material.Textures.Diffuse is null && material.Name == "material:0")
        {
            channel.Parameters.CombinedVector = new Vector4(0, 0, 0, 0);
            builder.WithAlpha(SharpGLTF.Materials.AlphaMode.BLEND);
            return builder;
        }

        if (material.Textures.Diffuse is { } diffuseName)
        {
            var texture = vehicle.Textures.FirstOrDefault(t =>
                string.Equals(t.Name, diffuseName, StringComparison.OrdinalIgnoreCase));
            if (texture is not null)
            {
                try
                {
                    var image = SharpGLTF.Materials.ImageBuilder.From(
                        new SharpGLTF.Memory.MemoryImage(PngEncoder.EncodeRgba(texture.Width, texture.Height, texture.Pixels)),
                        texture.Name + ".png");
                    channel.UseTexture().WithPrimaryImage(image);

                    // glTF multiplies baseColorFactor with the texture. Ordinary SA colours
                    // are tints, so keep the factor white (plus alpha); marker materials get
                    // their preview tint.
                    channel.Parameters.CombinedVector = marker ?? new Vector4(1, 1, 1, baseColor.W);
                }
                catch (Exception ex)
                {
                    report.Warn("VF-GLTF-200", $"Could not attach texture '{diffuseName}': {ex.Message}", material.Name);
                    channel.Parameters.CombinedVector = new Vector4(baseColor.X, baseColor.Y, baseColor.Z, baseColor.W);
                }
            }
            else
            {
                report.Warn("VF-GLTF-201", $"Diffuse texture '{diffuseName}' not found in texture set; using base colour.", material.Name);
                channel.Parameters.CombinedVector = new Vector4(baseColor.X, baseColor.Y, baseColor.Z, baseColor.W);
            }
        }
        else
        {
            channel.Parameters.CombinedVector = marker ?? new Vector4(baseColor.X, baseColor.Y, baseColor.Z, baseColor.W);
        }

        if (material.Flags.HasFlag(MaterialFlags.DoubleSided))
        {
            builder.WithDoubleSide(true);
        }

        if (material.Flags.HasFlag(MaterialFlags.AlphaBlend))
        {
            builder.WithAlpha(SharpGLTF.Materials.AlphaMode.BLEND);
        }
        else if (material.Flags.HasFlag(MaterialFlags.AlphaTest))
        {
            builder.WithAlpha(SharpGLTF.Materials.AlphaMode.MASK, 0.5f);
        }

        if (material.Role is MaterialRole.PaintPrimary or MaterialRole.PaintSecondary)
        {
            builder.Extras = new System.Text.Json.Nodes.JsonObject
            {
                ["paintChannel"] = material.PaintChannel.ToString(),
            };
        }

        return builder;
    }

    private static void SetLocalTransform(NodeBuilder node, Matrix4x4 local)
    {
        // RW frame matrices: rows are right/up/forward basis vectors with translation in the last row.
        // System.Numerics uses column-vector convention; build the same matrix via rows.
        var right = new Vector3(local.M11, local.M12, local.M13);
        var up = new Vector3(local.M21, local.M22, local.M23);
        var forward = new Vector3(local.M31, local.M32, local.M33);
        var translation = new Vector3(local.M41, local.M42, local.M43);

        var rotation = Quaternion.CreateFromRotationMatrix(
            new Matrix4x4(
                right.X, up.X, forward.X, 0,
                right.Y, up.Y, forward.Y, 0,
                right.Z, up.Z, forward.Z, 0,
                0, 0, 0, 1));

        node.WithLocalTranslation(translation);
        node.WithLocalRotation(rotation);
    }
}

file static class MaterialBuilderExtensions
{
    /// <summary>Default grey material for meshes without a valid material reference.</summary>
    public static MaterialBuilder WithDefaultColor(this MaterialBuilder builder)
    {
        builder.WithMetallicRoughnessShader();
        builder.UseChannel(KnownChannel.BaseColor).Parameters.CombinedVector = new Vector4(0.6f, 0.6f, 0.6f, 1);
        return builder;
    }
}


