using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using VehicleForge.Core;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Mapping;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rw.Chunks;

namespace VehicleForge.Formats.Rw.Dff;

/// <summary>
/// Reads a RenderWare .dff (clump) into the neutral IR.
/// Tolerant: unknown chunks are skipped with a warning and their code recorded.
/// </summary>
public sealed class DffReader : IVehicleReader
{
    public bool CanRead(string path) =>
        path.EndsWith(".dff", StringComparison.OrdinalIgnoreCase);

    public Vehicle Read(string path, ReadOptions options, Report report)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(report);

        var data = File.ReadAllBytes(path);
        var parsed = ChunkParser.Parse(data);
        if (parsed.Id != ChunkIds.Clump)
        {
            report.Error("VF-DFF-100", $"Root chunk is {parsed.TypeName}, expected Clump.", path);
            throw new InvalidDataException($"'{path}' is not a RenderWare clump (root chunk {parsed.TypeName}).");
        }

        var clumpStruct = parsed.Children.FirstOrDefault(c => c.Id == ChunkIds.Struct);
        if (clumpStruct is null)
        {
            throw new InvalidDataException($"Clump at '{path}' has no struct chunk.");
        }

        var vehicle = new Vehicle
        {
            Name = Path.GetFileNameWithoutExtension(path),
            Kind = VehicleKind.Car, // SA DFFs do not state the kind; refined later from handling/vehicle meta
            Source = new SourceInfo(path),
        };

        // Clump struct: 3.x = 12 bytes (numAtomics? + ...). Not needed for parsing.

        foreach (var child in parsed.Children)
        {
            switch (child.Id)
            {
                case ChunkIds.FrameList:
                    ReadFrameList(vehicle, child, path, report);
                    break;
                case ChunkIds.GeometryList:
                    ReadGeometryList(vehicle, child, path, report);
                    break;
                case ChunkIds.AtomicSection:
                    ReadAtomic(vehicle, child, path, report);
                    break;
                default:
                    SkipUnknown(child, "Clump", path, report);
                    break;
            }
        }

        // SA vehicles carry one wheel template mesh; clone it onto the empty wheel dummies.
        InstantiateWheelTemplates(vehicle, path, report);

        // Different SA exporters write vertex components in different orders (verified:
        // stock SA DFFs are in frame space; one real mod needed a cyclic permutation).
        // Detect per file and normalize into the IR/frame convention.
        ResolveVertexAxes(vehicle, report);

        return vehicle;
    }

    /// <summary>Geometry format flag bits (verified by size arithmetic across 4 real DFFs):
    /// 0x01 tristrip-labeled, 0x08 native, 0x20 normals, 0x80 adds a second UV set.
    /// Every observed geometry has at least one UV set. Bits 0x02/0x10/0x10000/0x20000
    /// add no vertex data.</summary>
    private const uint FlagIsNative = 0x08;
    private const uint FlagHasNormals = 0x20;
    private const uint FlagHasUV1 = 0x80;

    // ---- Frame list ----

    private void ReadFrameList(Vehicle vehicle, ChunkParser.ParsedChunk frameList, string path, Report report)
    {
        var structChunk = frameList.Children.FirstOrDefault(c => c.Id == ChunkIds.Struct);
        if (structChunk is null)
        {
            report.Error("VF-DFF-201", "FrameList has no struct chunk.", path);
            return;
        }

        var content = structChunk.Content;
        // FrameList struct layout (verified against a real SA DFF):
        // u32 frame count, then N entries of 56 bytes:
        // rotation 3x3 (36 bytes), translation (12 bytes), parent index (4), flags (4).
        const int entrySize = 56;
        if (content.Length < 4)
        {
            report.Error("VF-DFF-201", "FrameList struct is too small.", path);
            return;
        }

        var declaredCount = BinaryPrimitives.ReadInt32LittleEndian(content.AsSpan(0, 4));
        var frameCount = (content.Length - 4) / entrySize;
        if (declaredCount != frameCount)
        {
            report.Warn("VF-DFF-202", $"FrameList says {declaredCount} frames, struct size fits {frameCount}.", path);
        }

        var names = ReadFrameNames(frameList, report);

        for (var i = 0; i < frameCount; i++)
        {
            var entry = content.AsSpan(4 + i * entrySize, entrySize);
            var frameName = i < names.Count ? names[i] : $"frame_{i}";
            var local = ReadFrameTransform(entry);

            var bone = new Bone
            {
                Name = frameName,
                LocalTransform = local,
                SemanticTag = FrameNameMap.Lookup(frameName),
                Source = new SourceInfo(path, frameName),
            };
            var boneIndex = vehicle.AddBone(bone);

            // Each frame beyond the first creates an (empty) part bound to that bone;
            // atomics fill the meshes by frame index later.
            vehicle.AddPart(new Part
            {
                Name = frameName,
                SemanticTag = bone.SemanticTag,
                BoneIndex = boneIndex,
                State = FrameNameMap.StateOf(frameName),
                Source = new SourceInfo(path, frameName),
            });
        }

        // Parent indices are at offset 48 in each entry; applied after all bones exist.
        for (var i = 0; i < frameCount; i++)
        {
            var entry = content.AsSpan(4 + i * entrySize, entrySize);
            var parentIndex = BinaryPrimitives.ReadInt32LittleEndian(entry[48..52]);
            if (i < vehicle.Skeleton.Count)
            {
                vehicle.Skeleton[i].ParentIndex = parentIndex;
            }
        }

        vehicle.Extras["frameCount"] = frameCount;
    }

    private static Matrix4x4 ReadFrameTransform(ReadOnlySpan<byte> entry)
    {
        // Layout: 40 bytes rw matrix (9 rot floats + 3 pos floats + ...), parent at 52.
        // RW frame struct: right(3), up(3), at(3) as rows? Actually RW stores rotation as
        // 3x3 matrix rows: [right, up, at] then translation, then parent index, then flags.
        // Bytes 0..36: rotation matrix (9 floats, row-major: m00,m01,m02,m10,m11,m12,m20,m21,m22)
        // Bytes 36..48: translation x,y,z
        var r = ReadMatrix3(entry[0..36]);
        var t = new Vector3(
            BinaryPrimitives.ReadSingleLittleEndian(entry[36..40]),
            BinaryPrimitives.ReadSingleLittleEndian(entry[40..44]),
            BinaryPrimitives.ReadSingleLittleEndian(entry[44..48]));

        // RW frame matrices store basis vectors row-wise:
        // row0 = right, row1 = up, row2 = at (forward). Build with rows as basis.
        return new Matrix4x4(
            r.M11, r.M12, r.M13, 0,
            r.M21, r.M22, r.M23, 0,
            r.M31, r.M32, r.M33, 0,
            t.X, t.Y, t.Z, 1);
    }

    private static Matrix4x4 ReadMatrix3(ReadOnlySpan<byte> bytes)
    {
        float m11 = BinaryPrimitives.ReadSingleLittleEndian(bytes[0..4]);
        float m12 = BinaryPrimitives.ReadSingleLittleEndian(bytes[4..8]);
        float m13 = BinaryPrimitives.ReadSingleLittleEndian(bytes[8..12]);
        float m21 = BinaryPrimitives.ReadSingleLittleEndian(bytes[12..16]);
        float m22 = BinaryPrimitives.ReadSingleLittleEndian(bytes[16..20]);
        float m23 = BinaryPrimitives.ReadSingleLittleEndian(bytes[20..24]);
        float m31 = BinaryPrimitives.ReadSingleLittleEndian(bytes[24..28]);
        float m32 = BinaryPrimitives.ReadSingleLittleEndian(bytes[28..32]);
        float m33 = BinaryPrimitives.ReadSingleLittleEndian(bytes[32..36]);
        return new Matrix4x4(m11, m12, m13, 0, m21, m22, m23, 0, m31, m32, m33, 0, 0, 0, 0, 1);
    }

    private static List<string> ReadFrameNames(ChunkParser.ParsedChunk frameList, Report report)
    {
        var names = new List<string>();
        // After the struct, the FrameList carries one Extension per frame, each with a
        // Node Name plugin chunk (0x011F, or SA's 0x0253F2FE encoding) holding the name.
        foreach (var ext in frameList.Children.Where(c => c.Id == ChunkIds.Extension))
        {
            var node = ext.Children.FirstOrDefault(c =>
                c.Id == ChunkIds.NodeName || c.Id == ChunkIds.NodeNameSA);
            if (node is null)
            {
                continue;
            }

            names.Add(ReadNullTerminatedString(node.Content));
        }

        return names;
    }

    internal static string ReadNullTerminatedString(byte[] bytes)
    {
        var end = Array.IndexOf(bytes, (byte)0);
        if (end < 0) end = bytes.Length;
        return Encoding.ASCII.GetString(bytes, 0, end);
    }

    // ---- Geometry list ----

    private sealed class GeometryData
    {
        public required List<Mesh> Meshes { get; init; }

        public required List<string> TextureNames { get; init; }
    }

    private readonly List<GeometryData> _geometries = [];

    private void ReadGeometryList(Vehicle vehicle, ChunkParser.ParsedChunk geometryList, string path, Report report)
    {
        var structChunk = geometryList.Children.FirstOrDefault(c => c.Id == ChunkIds.Struct);
        if (structChunk is null)
        {
            report.Error("VF-DFF-301", "GeometryList has no struct chunk.", path);
            return;
        }

        var count = BinaryPrimitives.ReadInt32LittleEndian(structChunk.Content.AsSpan(0, 4));
        var geometries = geometryList.Children.Where(c => c.Id == ChunkIds.Geometry).ToArray();
        if (count != geometries.Length)
        {
            report.Warn("VF-DFF-302", $"GeometryList struct says {count} geometries, found {geometries.Length}.", path);
        }

        var geometryIndex = 0;
        foreach (var geometry in geometries)
        {
            var mesh = ReadGeometry(vehicle, geometry, geometryIndex, path, report);
            if (mesh is not null)
            {
                // Materials were registered into vehicle.Materials by ReadGeometry; mesh.MaterialIndex set there.
                _geometries.Add(mesh);
            }

            geometryIndex++;
        }
    }

    private GeometryData? ReadGeometry(Vehicle vehicle, ChunkParser.ParsedChunk geometry, int index, string path, Report report)
    {
        var structChunk = geometry.Children.FirstOrDefault(c => c.Id == ChunkIds.Struct);
        if (structChunk is null)
        {
            report.Error("VF-DFF-401", $"Geometry {index} has no struct chunk.", path);
            return null;
        }

        var s = structChunk.Content;
        // Geometry struct layout (RW 3.x, verified against a real SA DFF):
        // header(16): flags u32, numTriangles i32, numVertices i32, numMorphTargets i32;
        // then (non-native): UV sets (8 bytes/vertex per set), triangles (8 bytes each:
        // v2, v1, v3 u16 + materialId u16), then per morph target:
        // bounding sphere (16 bytes: center xyz + radius) + positions (12/vertex)
        // + normals (12/vertex, if flag).
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(s.AsSpan(0, 4));
        var numTriangles = BinaryPrimitives.ReadInt32LittleEndian(s.AsSpan(4, 4));
        var numVertices = BinaryPrimitives.ReadInt32LittleEndian(s.AsSpan(8, 4));
        var numMorphTargets = BinaryPrimitives.ReadInt32LittleEndian(s.AsSpan(12, 4));

        if (numMorphTargets > 1)
        {
            report.Info("VF-DFF-402", $"Geometry {index} has {numMorphTargets} morph targets; using the first.", path);
        }

        var isNative = (flags & FlagIsNative) != 0;
        if (isNative)
        {
            report.Warn("VF-DFF-403", $"Geometry {index} uses native (PS2) vertex data, which is not supported yet; geometry skipped.", path);
            return null;
        }

        var positions = new List<Vector3>(numVertices);
        var normals = (flags & FlagHasNormals) != 0 ? new List<Vector3>(numVertices) : null;
        var uv0 = new List<Vector2>(numVertices);
        var uv1 = (flags & FlagHasUV1) != 0 ? new List<Vector2>(numVertices) : null;

        var pos = 16;

        // UV sets first (every observed geometry has at least one; 0x80 adds a second),
        // then triangles, then morph target data.
        for (var i = 0; i < numVertices; i++)
        {
            var u = BinaryPrimitives.ReadSingleLittleEndian(s.AsSpan(pos, 4));
            var v = BinaryPrimitives.ReadSingleLittleEndian(s.AsSpan(pos + 4, 4));
            uv0.Add(new Vector2(u, v));
            pos += 8;
        }

        if (uv1 is not null)
        {
            for (var i = 0; i < numVertices; i++)
            {
                var u = BinaryPrimitives.ReadSingleLittleEndian(s.AsSpan(pos, 4));
                var v = BinaryPrimitives.ReadSingleLittleEndian(s.AsSpan(pos + 4, 4));
                uv1.Add(new Vector2(u, v));
                pos += 8;
            }
        }

        // Triangles: 8 bytes each (verified layout): v2 u16, v1 u16, matId u16, v3 u16.
        // (The modded sample coincidentally parsed with the old v2/v1/v3/mat order because
        // its matId equaled the third vertex index; stock files disambiguated it.)
        var indices = new List<int>(numTriangles * 3);
        var matIds = new List<ushort>(numTriangles);
        for (var i = 0; i < numTriangles && pos + 8 <= s.Length; i++)
        {
            var v2 = BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(pos, 2));
            var v1 = BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(pos + 2, 2));
            var matId = BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(pos + 4, 2));
            var v3 = BinaryPrimitives.ReadUInt16LittleEndian(s.AsSpan(pos + 6, 2));
            pos += 8;

            indices.Add(v1);
            indices.Add(v2);
            indices.Add(v3);
            matIds.Add(matId);
        }

        // Morph target 0: bounding sphere (16 bytes: center xyz + radius) + 8 bytes slack
        // (verified by exact size arithmetic across 4 real DFFs), then positions, then normals.
        pos += 24;

        // Guard: morph target data must fit in the struct.
        var needed = numVertices * 12 + (normals is not null ? numVertices * 12 : 0);
        if (pos + needed > s.Length)
        {
            report.Error("VF-DFF-405", $"Geometry {index}: morph target data ({needed} bytes at offset {pos}) exceeds struct size {s.Length}; flags=0x{flags:X}, verts={numVertices}, tris={numTriangles}, morphs={numMorphTargets}.", path);
            return null;
        }
        for (var i = 0; i < numVertices; i++)
        {
            var x = BinaryPrimitives.ReadSingleLittleEndian(s.AsSpan(pos, 4));
            var y = BinaryPrimitives.ReadSingleLittleEndian(s.AsSpan(pos + 4, 4));
            var z = BinaryPrimitives.ReadSingleLittleEndian(s.AsSpan(pos + 8, 4));
            positions.Add(new Vector3(x, y, z));
            pos += 12;
        }

        if (normals is not null)
        {
            for (var i = 0; i < numVertices; i++)
            {
                var x = BinaryPrimitives.ReadSingleLittleEndian(s.AsSpan(pos, 4));
                var y = BinaryPrimitives.ReadSingleLittleEndian(s.AsSpan(pos + 4, 4));
                var z = BinaryPrimitives.ReadSingleLittleEndian(s.AsSpan(pos + 8, 4));
                normals.Add(new Vector3(x, y, z));
                pos += 12;
            }
        }

        // Sanity check: all indices within the vertex range.
        var maxIndex = indices.Count == 0 ? 0 : indices.Max();
        if (maxIndex >= numVertices)
        {
            report.Error("VF-DFF-404", $"Geometry {index}: max index {maxIndex} >= vertex count {numVertices}; the layout guess was wrong for this file.", path);
            return null;
        }

        // Read materials from the geometry's MaterialList child.
        var materialList = geometry.Children.FirstOrDefault(c => c.Id == ChunkIds.MaterialList);
        var textureNames = new List<string>();
        var materialIndices = new List<int>();
        if (materialList is not null)
        {
            materialIndices = ReadMaterialList(vehicle, materialList, textureNames, index, path, report);
        }

        // Extensions on the geometry: Bin Mesh PLG, Skin, etc.
        foreach (var ext in geometry.Children.Where(c => c.Id == ChunkIds.Extension))
        {
            foreach (var node in ext.Children)
            {
                switch (node.Id)
                {
                    case ChunkIds.BinMeshPLG:
                        // Bin mesh data is a triangle-op split; the base triangle list already covers it.
                        report.Info("VF-DFF-410", $"Geometry {index}: BinMeshPLG present; using the base triangle list.", path);
                        break;
                    default:
                        SkipUnknown(node, $"Geometry {index}", path, report);
                        break;
                }
            }
        }

        // SA geometries are material-split: every triangle carries a material id.
        // Split into one mesh per material so each panel gets its own texture.
        var meshes = new List<Mesh>();
        var usedMaterials = matIds.Select((m, i) => (m, i))
            .Where(x => x.m < materialIndices.Count)
            .GroupBy(x => x.m)
            .OrderBy(g => g.Key)
            .ToList();

        if (usedMaterials.Count == 0)
        {
            // No material ids (or no material list): keep a single mesh.
            meshes.Add(new Mesh
            {
                Name = $"geometry_{index}",
                Positions = positions,
                Indices = indices,
                Normals = normals,
                UV0 = uv0,
                UV1 = uv1,
                MaterialIndex = materialIndices.Count > 0 ? materialIndices[0] : -1,
                Source = new SourceInfo(path, $"geometry_{index}"),
            });
        }
        else
        {
            foreach (var group in usedMaterials)
            {
                var splitIndices = new List<int>(group.Count() * 3);
                foreach (var (_, triIndex) in group)
                {
                    splitIndices.Add(indices[triIndex * 3]);
                    splitIndices.Add(indices[triIndex * 3 + 1]);
                    splitIndices.Add(indices[triIndex * 3 + 2]);
                }

                meshes.Add(new Mesh
                {
                    Name = $"geometry_{index}_mat{group.Key}",
                    Positions = positions,
                    Indices = splitIndices,
                    Normals = normals,
                    UV0 = uv0,
                    UV1 = uv1,
                    MaterialIndex = materialIndices[group.Key],
                    Source = new SourceInfo(path, $"geometry_{index}_mat{group.Key}"),
                });
            }
        }

        return new GeometryData { Meshes = meshes, TextureNames = textureNames };
    }

    private List<int> ReadMaterialList(Vehicle vehicle, ChunkParser.ParsedChunk materialList, List<string> textureNames, int geometryIndex, string path, Report report)
    {
        var structChunk = materialList.Children.FirstOrDefault(c => c.Id == ChunkIds.Struct);
        if (structChunk is null)
        {
            report.Error("VF-DFF-501", $"MaterialList of geometry {geometryIndex} has no struct.", path);
            return [];
        }

        var materialCount = BinaryPrimitives.ReadInt32LittleEndian(structChunk.Content.AsSpan(0, 4));
        var materials = materialList.Children.Where(c => c.Id == ChunkIds.Material).ToArray();
        if (materialCount != materials.Length)
        {
            report.Warn("VF-DFF-502", $"MaterialList says {materialCount} materials, found {materials.Length} (geometry {geometryIndex}).", path);
        }

        var indices = new List<int>(materials.Length);
        foreach (var materialChunk in materials)
        {
            var materialIndex = ReadMaterial(vehicle, materialChunk, textureNames, geometryIndex, path, report);
            indices.Add(materialIndex);
        }

        return indices;
    }

    private int ReadMaterial(Vehicle vehicle, ChunkParser.ParsedChunk material, List<string> textureNames, int geometryIndex, string path, Report report)
    {
        var structChunk = material.Children.FirstOrDefault(c => c.Id == ChunkIds.Struct);
        if (structChunk is null)
        {
            report.Error("VF-DFF-601", $"Material of geometry {geometryIndex} has no struct.", path);
            return -1;
        }

        var s = structChunk.Content;
        // Material struct (verified, 28 bytes): flags(4), unused(4), colour RGBA(4) at
        // offset 8, unused(4), ambient f32, specular f32, diffuse f32.
        // SA stores colours as ABGR-ish bytes; alpha 0 means "fully opaque" there,
        // but would make the surface invisible in glTF, so treat 0 as opaque.
        var sourceColor = s.Length >= 12
            ? new Vector4(s[8] / 255f, s[9] / 255f, s[10] / 255f, s[11] == 0 ? 1f : s[11] / 255f)
            : Vector4.One;

        var materialName = "material";
        var textureName = (string?)null;

        foreach (var child in material.Children)
        {
            if (child.Id == ChunkIds.String)
            {
                materialName = ReadNullTerminatedString(child.Content);
            }
            else if (child.Id == ChunkIds.Texture)
            {
                textureName = ReadTexture(child, textureNames, path, report);
            }
            else if (child.Id == ChunkIds.Extension)
            {
                foreach (var node in child.Children)
                {
                    switch (node.Id)
                    {
                        case ChunkIds.MatEffects:
                            report.Info("VF-DFF-610", $"Material '{materialName}': Material Effects plugin present.", path);
                            break;
                        case ChunkIds.SpecularMaterial:
                            report.Info("VF-DFF-611", $"Material '{materialName}': Specular Material plugin present.", path);
                            break;
                        case ChunkIds.ReflectionMaterial:
                            report.Info("VF-DFF-612", $"Material '{materialName}': Reflection Material plugin present.", path);
                            break;
                        default:
                            SkipUnknown(node, $"Material '{materialName}'", path, report);
                            break;
                    }
                }
            }
        }

        // SA materials are all named "material"; give each a unique name so exporters
        // (and viewers) keep them apart instead of merging them.
        var uniqueName = textureName is { Length: > 0 }
            ? $"{materialName}:{textureName}"
            : $"{materialName}:{geometryIndex}";

        var irMaterial = new Material
        {
            Name = uniqueName,
            BaseColor = sourceColor,
            Source = new SourceInfo(path, uniqueName),
        };
        if (textureName is not null)
        {
            irMaterial.Textures.Diffuse = textureName;
        }

        return vehicle.AddMaterial(irMaterial);
    }

    private string? ReadTexture(ChunkParser.ParsedChunk texture, List<string> textureNames, string path, Report report)
    {
        var nameChunk = texture.Children.FirstOrDefault(c => c.Id == ChunkIds.String);
        var maskName = string.Empty;
        if (texture.Children.Count > 1 && texture.Children[1].Id == ChunkIds.String)
        {
            maskName = ReadNullTerminatedString(texture.Children[1].Content);
        }

        if (nameChunk is null)
        {
            report.Warn("VF-DFF-701", "Texture chunk has no name string.", path);
            return null;
        }

        var name = ReadNullTerminatedString(nameChunk.Content);
        textureNames.Add(name);
        return name;
    }

    // ---- Atomic sections ----

    private void ReadAtomic(Vehicle vehicle, ChunkParser.ParsedChunk atomic, string path, Report report)
    {
        var structChunk = atomic.Children.FirstOrDefault(c => c.Id == ChunkIds.Struct);
        if (structChunk is null || structChunk.Content.Length < 12)
        {
            report.Error("VF-DFF-801", "Atomic has no valid struct chunk.", path);
            return;
        }

        // Atomic struct: frameIndex (int), geometryIndex (int), flags, unknown... (4 ints in 3.x)
        var frameIndex = BinaryPrimitives.ReadInt32LittleEndian(structChunk.Content.AsSpan(0, 4));
        var geometryIndex = BinaryPrimitives.ReadInt32LittleEndian(structChunk.Content.AsSpan(4, 4));

        if (frameIndex < 0 || frameIndex >= vehicle.Skeleton.Count)
        {
            report.Error("VF-DFF-802", $"Atomic references frame {frameIndex} out of range ({vehicle.Skeleton.Count}).", path);
            return;
        }

        if (geometryIndex < 0 || geometryIndex >= _geometries.Count)
        {
            report.Error("VF-DFF-803", $"Atomic references geometry {geometryIndex} out of range ({_geometries.Count}).", path);
            return;
        }

        var geometry = _geometries[geometryIndex];
        var frameName = vehicle.Skeleton[frameIndex].Name;

        // Attach the geometry's mesh to the part for this frame.
        var part = vehicle.Parts.FirstOrDefault(p => p.BoneIndex == frameIndex)
            ?? vehicle.Parts.FirstOrDefault(p => p.Name == frameName);

        if (part is null)
        {
            report.Error("VF-DFF-804", $"No part for frame '{frameName}' (index {frameIndex}).", path);
            return;
        }

        // Mesh names combine the frame and geometry: wheels re-use the "wheel" geometry across frames.
        foreach (var source in geometry.Meshes)
        {
            var meshName = $"{frameName}/{source.Name}";
            var newMesh = new Mesh
            {
                Name = meshName,
                Positions = source.Positions,
                Indices = source.Indices,
                Normals = source.Normals,
                Colors = source.Colors,
                UV0 = source.UV0,
                UV1 = source.UV1,
                MaterialIndex = source.MaterialIndex,
                Source = source.Source,
            };
            part.Meshes.Add(newMesh);
        }
    }

    /// <summary>
    /// SA vehicle DFFs carry a single "wheel" template mesh (bound to one wheel frame,
    /// e.g. wheel_rf); the game clones it onto every wheel dummy at load (verified M1:
    /// only wheel_rf has an atomic; wheel_lf/lb/rb dummies exist empty). This
    /// instantiates the template onto the remaining wheel dummies, mirroring X on the
    /// left side (SA wheels are mirrored, not rotated).
    /// </summary>
    private static void InstantiateWheelTemplates(Vehicle vehicle, string path, Report report)
    {
        // The template: any part whose frame is a wheel (not a dummy) and has a mesh.
        var template = vehicle.Parts.FirstOrDefault(p =>
            p.Meshes.Count > 0 && p.SemanticTag is SemanticTag.WheelFrontLeft or SemanticTag.WheelFrontRight
                or SemanticTag.WheelRearLeft or SemanticTag.WheelRearRight);

        if (template is null)
        {
            return; // no wheel template in this clump (e.g. not a vehicle)
        }

        foreach (var part in vehicle.Parts)
        {
            if (part.Meshes.Count > 0 || part.SemanticTag is not (SemanticTag.WheelFrontLeft or SemanticTag.WheelFrontRight
                or SemanticTag.WheelRearLeft or SemanticTag.WheelRearRight))
            {
                continue;
            }

            // An empty wheel part: clone the template mesh. Parts are 1:1 with frames, so
            // the part's own bone index places it at the right dummy.
            var isLeft = part.SemanticTag is SemanticTag.WheelFrontLeft or SemanticTag.WheelRearLeft;
            foreach (var source in template.Meshes)
            {
                var mirrored = new Mesh
                {
                    Name = $"{part.Name}/{source.Name}",
                    Positions = isLeft
                        ? source.Positions.Select(p => new Vector3(-p.X, p.Y, p.Z)).ToList()
                        : source.Positions,
                    Indices = isLeft
                        ? MirrorIndices(source.Indices)
                        : source.Indices,
                    Normals = isLeft
                        ? source.Normals?.Select(n => new Vector3(-n.X, n.Y, n.Z)).ToList()
                        : source.Normals,
                    UV0 = source.UV0,
                    UV1 = source.UV1,
                    Colors = source.Colors,
                    MaterialIndex = source.MaterialIndex,
                    Source = source.Source,
                };
                part.Meshes.Add(mirrored);
            }

            report.Info("VF-DFF-810", $"Instantiated wheel template '{template.Name}' onto '{part.Name}' (mirrored: {isLeft}).", path);
        }
    }

    /// <summary>Flips triangle winding after an X mirror so faces stay outward.</summary>
    private static List<int> MirrorIndices(List<int> indices)
    {
        var result = new List<int>(indices.Count);
        for (var i = 0; i + 2 < indices.Count; i += 3)
        {
            result.Add(indices[i]);
            result.Add(indices[i + 2]);
            result.Add(indices[i + 1]);
        }

        return result;
    }

    /// <summary>
    /// Some SA exporters (observed on one real mod) write mesh vertex components in a
    /// cyclic order different from frame space, while stock SA DFFs store them in frame
    /// space directly. Detects the right cyclic permutation per file from the assembled
    /// vehicle: in frame space (X = side, Y = forward, Z = up) the length (Y) is the
    /// largest world extent and the height (Z) the smallest. All three cyclic
    /// permutations are proper rotations, so mirroring never occurs.
    /// </summary>
    private static void ResolveVertexAxes(Vehicle vehicle, Report report)
    {
        if (vehicle.Parts.Count == 0)
        {
            return;
        }

        var world = new Matrix4x4[vehicle.Skeleton.Count];
        for (var i = 0; i < vehicle.Skeleton.Count; i++)
        {
            var bone = vehicle.Skeleton[i];
            var parent = bone.ParentIndex >= 0 ? world[bone.ParentIndex] : Matrix4x4.Identity;
            world[i] = bone.LocalTransform * parent;
        }

        (string Name, Func<Vector3, Vector3> Perm)[] candidates =
        [
            ("identity", static v => v),
            ("cycle zxy", static v => new Vector3(v.Z, v.X, v.Y)),
            ("cycle yzx", static v => new Vector3(v.Y, v.Z, v.X)),
        ];

        (string Name, Vector3 Size) Best = ("identity", default);
        var bestScore = float.NegativeInfinity;
        foreach (var (name, perm) in candidates)
        {
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            for (var i = 0; i < vehicle.Parts.Count; i++)
            {
                if (vehicle.Parts[i].Meshes.Count == 0 || i >= world.Length)
                {
                    continue;
                }

                var m = world[i];
                foreach (var mesh in vehicle.Parts[i].Meshes)
                {
                    foreach (var p in mesh.Positions)
                    {
                        var w = Vector3.Transform(perm(p), m);
                        min = Vector3.Min(min, w);
                        max = Vector3.Max(max, w);
                    }
                }
            }

            var size = max - min;
            // Frame-space sanity for a vehicle: forward (Y) must dominate the other
            // extents (a car is much longer than wide or tall). Score = length /
            // max(width, height); weak identity bonus breaks ties.
            var score = size.Y / MathF.Max(MathF.Max(size.X, size.Z), 1e-3f);
            score -= name == "identity" ? 0.05f : 0f;

            if (score > bestScore)
            {
                bestScore = score;
                Best = (name, size);
            }
        }

        if (Best.Name != "identity")
        {
            var perm = candidates.First(c => c.Name == Best.Name).Perm;
            foreach (var part in vehicle.Parts)
            {
                foreach (var mesh in part.Meshes)
                {
                    for (var i = 0; i < mesh.Positions.Count; i++)
                    {
                        mesh.Positions[i] = perm(mesh.Positions[i]);
                    }

                    if (mesh.Normals is null)
                    {
                        continue;
                    }

                    for (var i = 0; i < mesh.Normals.Count; i++)
                    {
                        mesh.Normals[i] = perm(mesh.Normals[i]);
                    }
                }
            }
        }

        report.Info("VF-DFF-420", $"Vertex axes resolved to '{Best.Name}' (world size {Best.Size.X:F2} x {Best.Size.Y:F2} x {Best.Size.Z:F2}).");
    }

    // ---- unknown chunk reporting ----

    private static void SkipUnknown(ChunkParser.ParsedChunk chunk, string parent, string path, Report report)
    {
        if (chunk.Id == ChunkIds.Struct || chunk.Id == ChunkIds.String || chunk.Id == ChunkIds.Extension)
        {
            return; // handled by their parents
        }

        report.Warn("VF-DFF-900", $"Unknown chunk {chunk.TypeName} (0x{chunk.Id:X4}, {chunk.Length} bytes) inside {parent}; skipped.", path);
    }
}

