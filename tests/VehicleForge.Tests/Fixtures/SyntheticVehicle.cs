using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Text;

namespace VehicleForge.Tests.Fixtures;

/// <summary>
/// Builds small synthetic .dff and .txd files in memory: an asymmetric "car"
/// (body box + 4 wheel dummies + door dummies). Written by hand so tests never
/// need game assets. Also usable to verify mirroring (R12): the body is wider
/// on +X and longer on +Z so any axis flip is visible.
/// </summary>
public static class SyntheticVehicle
{
    public static byte[] BuildCarDff()
    {
        // Frames in the real SA convention: X = side, Y = forward, Z = up.
        var frames = new (string Name, Matrix4x4 Local, int Parent)[]
        {
            ("chassis", Matrix4x4.CreateTranslation(0, 0, 0), -1),
            ("wheel_lf_dummy", Matrix4x4.CreateTranslation(-0.8f, 1.3f, 0), 0),
            ("wheel_rf_dummy", Matrix4x4.CreateTranslation(0.8f, 1.3f, 0), 0),
            ("wheel_lb_dummy", Matrix4x4.CreateTranslation(-0.8f, -1.3f, 0), 0),
            ("wheel_rb_dummy", Matrix4x4.CreateTranslation(0.8f, -1.3f, 0), 0),
            ("door_lf_dummy", Matrix4x4.CreateTranslation(-0.7f, 0.4f, 0.5f), 0),
        };

        // One geometry: an asymmetric box (wider +X, longer +Y) with UVs and normals.
        var (positions, normals, uvs, indices) = AsymmetricBox();

        using var ms = new MemoryStream();
        var clumpChildren = new List<byte[]>();

        // FrameList
        clumpChildren.Add(BuildFrameList(frames));

        // GeometryList with a single geometry (used by every atomic).
        clumpChildren.Add(BuildGeometryList(positions, normals, uvs, indices));

        // Atomics: chassis + wheels reference geometry 0; door gets its own (same geo here).
        clumpChildren.Add(BuildAtomic(0, 0));
        clumpChildren.Add(BuildAtomic(1, 0));
        clumpChildren.Add(BuildAtomic(2, 0));
        clumpChildren.Add(BuildAtomic(3, 0));
        clumpChildren.Add(BuildAtomic(4, 0));
        clumpChildren.Add(BuildAtomic(5, 0));

        WriteClump(ms, clumpChildren);
        return ms.ToArray();
    }

    public static byte[] BuildCarTxd()
    {
        // One 4x4 RGBA8888 texture named "bodywork", checker pattern.
        const int size = 4;
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var v = (byte)(((x / 2) + (y / 2)) % 2 == 0 ? 255 : 32);
                var i = (y * size + x) * 4;
                pixels[i] = v;
                pixels[i + 1] = (byte)(v / 2);
                pixels[i + 2] = (byte)(v / 4);
                pixels[i + 3] = 255;
            }
        }

        return BuildTxd([("bodywork", size, size, pixels)]);
    }

    public static byte[] BuildTxd(IReadOnlyList<(string Name, int Width, int Height, byte[] Rgba)> textures)
    {
        var natives = new List<byte[]>();
        foreach (var (name, width, height, rgba) in textures)
        {
            natives.Add(BuildTextureNative(name, width, height, rgba));
        }

        using var ms = new MemoryStream();
        WriteChunk(ms, ChunkIds.TextureDictionary, children =>
        {
            // struct: texture count
            var count = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(count, textures.Count);
            children.Write(BuildChunkHeader(ChunkIds.Struct, count.Length, libraryId: 0x0800FFFF));
            children.Write(count);
            foreach (var native in natives)
            {
                children.Write(native);
            }
        });
        return ms.ToArray();
    }

    // ---- chunk helpers ----

    private const uint RwLibraryId = 0x0800FFFF;

    private static void WriteClump(MemoryStream ms, List<byte[]> children)
    {
        // Clump struct: numAtomics(4) + numLights(4) + numCameras(4)
        var clumpStruct = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(clumpStruct.AsSpan(0, 4), children.Count(c => IsAtomic(c)));
        WriteChunk(ms, ChunkIds.Clump, childrenStream =>
        {
            childrenStream.Write(BuildChunkHeader(ChunkIds.Struct, clumpStruct.Length, RwLibraryId));
            childrenStream.Write(clumpStruct);
            foreach (var child in children)
            {
                childrenStream.Write(child);
            }
        });
    }

    private static bool IsAtomic(byte[] chunk)
    {
        var id = BinaryPrimitives.ReadUInt32LittleEndian(chunk.AsSpan(0, 4));
        return id == ChunkIds.AtomicSection;
    }

    private static byte[] BuildChunkHeader(uint id, int length, uint libraryId)
    {
        var header = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0, 4), id);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4, 4), (uint)length);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8, 4), libraryId);
        return header;
    }

    private static void WriteChunk(MemoryStream ms, uint id, Action<MemoryStream> writeChildren)
    {
        using var children = new MemoryStream();
        writeChildren(children);
        ms.Write(BuildChunkHeader(id, (int)children.Length, RwLibraryId));
        children.WriteTo(ms);
    }

    private static byte[] WrapChunk(uint id, uint libraryId, byte[] content)
    {
        using var ms = new MemoryStream();
        ms.Write(BuildChunkHeader(id, content.Length, libraryId));
        ms.Write(content);
        return ms.ToArray();
    }

    // ---- FrameList ----

    private static byte[] BuildFrameList((string Name, Matrix4x4 Local, int Parent)[] frames)
    {
        const int entrySize = 56;
        var structContent = new byte[4 + frames.Length * entrySize];
        BinaryPrimitives.WriteInt32LittleEndian(structContent.AsSpan(0, 4), frames.Length);
        for (var i = 0; i < frames.Length; i++)
        {
            var (_, local, parent) = frames[i];
            var entry = structContent.AsSpan(4 + i * entrySize, entrySize);
            // RW frame entry: rotation 3x3 row-major, translation, parent at 48, flags at 52.
            WriteFloat(entry[0..4], local.M11);
            WriteFloat(entry[4..8], local.M12);
            WriteFloat(entry[8..12], local.M13);
            WriteFloat(entry[12..16], local.M21);
            WriteFloat(entry[16..20], local.M22);
            WriteFloat(entry[20..24], local.M23);
            WriteFloat(entry[24..28], local.M31);
            WriteFloat(entry[28..32], local.M32);
            WriteFloat(entry[32..36], local.M33);
            WriteFloat(entry[36..40], local.M41);
            WriteFloat(entry[40..44], local.M42);
            WriteFloat(entry[44..48], local.M43);
            BinaryPrimitives.WriteInt32LittleEndian(entry[48..52], parent);
            BinaryPrimitives.WriteInt32LittleEndian(entry[52..56], 0); // flags

            // RW frame layout: 40 bytes matrix + parent at 40? The reader expects parent at 52;
            // we write a consistent layout: rot(36) + pos(12) + pad(4) + parent(4) + flags(4) = 60?
            // Reader reads parent at [52..56] which is what we wrote. Padding bytes 48..52 stay zero.
        }

        // Node names: one Extension per frame after the struct, each holding one NodeName
        // chunk (matches the real SA layout: 78 extensions for 78 frames).
        using var extensions = new MemoryStream();
        foreach (var (name, _, _) in frames)
        {
            extensions.Write(WrapChunk(ChunkIds.Extension, RwLibraryId, WrapChunk(
                ChunkIds.NodeName, RwLibraryId, NullTerminated(name))));
        }

        using var ms = new MemoryStream();
        ms.Write(BuildChunkHeader(ChunkIds.FrameList, 0, RwLibraryId));
        ms.Write(BuildChunkHeader(ChunkIds.Struct, structContent.Length, RwLibraryId));
        ms.Write(structContent);
        extensions.WriteTo(ms);
        return FixLength(ms);
    }

    // ---- GeometryList ----

    private static byte[] BuildGeometryList(Vector3[] positions, Vector3[] normals, Vector2[] uvs, int[] indices)
    {
        var geometry = BuildGeometry(positions, normals, uvs, indices);
        var structContent = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(structContent, 1);

        using var ms = new MemoryStream();
        ms.Write(BuildChunkHeader(ChunkIds.GeometryList, 0, RwLibraryId));
        ms.Write(BuildChunkHeader(ChunkIds.Struct, 4, RwLibraryId));
        ms.Write(structContent);
        ms.Write(geometry);
        return FixLength(ms);
    }

    private static byte[] BuildGeometry(Vector3[] positions, Vector3[] normals, Vector2[] uvs, int[] indices)
    {
        // Geometry flags (RW 3.x, verified): 0x20 normals. (Every observed geometry
        // carries at least one UV set regardless of flags; 0x80 marks a second set.)
        const uint flags = 0x20;
        var vertexCount = positions.Length;
        var triangleCount = indices.Length / 3;

        using var content = new MemoryStream();
        WriteUint(content, flags);
        WriteInt(content, triangleCount);
        WriteInt(content, vertexCount);
        WriteInt(content, 1); // morph targets

        // Layout (verified): UVs, triangles (8 bytes: v2, v1, matId, v3),
        // then morph target: bounding sphere (16) + 8 bytes slack + positions + normals.
        foreach (var uv in uvs)
        {
            WriteFloat2(content, uv);
        }

        for (var t = 0; t < triangleCount; t++)
        {
            var a = indices[t * 3];
            var b = indices[t * 3 + 1];
            var c = indices[t * 3 + 2];
            // Triangle record: v2, v1, matId, v3 (all u16).
            WriteUint16(content, (ushort)b);
            WriteUint16(content, (ushort)a);
            WriteUint16(content, 0);
            WriteUint16(content, (ushort)c);
        }

        // Bounding sphere: center (0,0,0) + radius 2, + 8 bytes slack.
        WriteFloat3(content, new Vector3(0, 0, 0));
        WriteFloatBytes(content, 2f);
        WriteUint(content, 0);
        WriteUint(content, 0);

        // Vertices are written directly in the IR/frame convention (X side, Y forward,
        // Z up); the reader's axis resolver detects this and keeps identity.
        foreach (var p in positions)
        {
            WriteFloat3(content, p);
        }

        foreach (var n in normals)
        {
            WriteFloat3(content, n);
        }

        // MaterialList child: one material with a texture reference.
        var materialList = BuildMaterialList();
        var structContent = content.ToArray();

        using var ms = new MemoryStream();
        ms.Write(BuildChunkHeader(ChunkIds.Geometry, 0, RwLibraryId));
        ms.Write(BuildChunkHeader(ChunkIds.Struct, structContent.Length, RwLibraryId));
        ms.Write(structContent);
        ms.Write(materialList);
        return FixLength(ms);
    }

    private static byte[] BuildMaterialList()
    {
        var structContent = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(structContent, 1);

        var material = BuildMaterial();
        using var ms = new MemoryStream();
        ms.Write(BuildChunkHeader(ChunkIds.MaterialList, 0, RwLibraryId));
        ms.Write(BuildChunkHeader(ChunkIds.Struct, 4, RwLibraryId));
        ms.Write(structContent);
        ms.Write(material);
        return FixLength(ms);
    }

    private static byte[] BuildMaterial()
    {
        // Material struct (32 bytes): flags, unused, colour BGRA, unused, specular, diffuse, u,v
        var structContent = new byte[32];
        structContent[12] = 200; // B? reader reads RGBA from [12..16] as R,G,B,A
        structContent[13] = 120;
        structContent[14] = 40;
        structContent[15] = 255;

        using var ms = new MemoryStream();
        ms.Write(BuildChunkHeader(ChunkIds.Material, 0, RwLibraryId));
        ms.Write(BuildChunkHeader(ChunkIds.Struct, structContent.Length, RwLibraryId));
        ms.Write(structContent);
        ms.Write(WrapChunk(ChunkIds.String, RwLibraryId, NullTerminated("body")));
        ms.Write(BuildTexture("bodywork"));
        return FixLength(ms);
    }

    private static byte[] BuildTexture(string name)
    {
        using var ms = new MemoryStream();
        ms.Write(BuildChunkHeader(ChunkIds.Texture, 0, RwLibraryId));
        // Texture struct: filterMode u8 + addressing u8 + flags... = 8 bytes
        ms.Write(BuildChunkHeader(ChunkIds.Struct, 8, RwLibraryId));
        ms.Write(new byte[8]);
        ms.Write(WrapChunk(ChunkIds.String, RwLibraryId, NullTerminated(name)));
        ms.Write(WrapChunk(ChunkIds.String, RwLibraryId, NullTerminated("")));
        return FixLength(ms);
    }

    // ---- Atomic ----

    private static byte[] BuildAtomic(int frameIndex, int geometryIndex)
    {
        var structContent = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(structContent.AsSpan(0, 4), frameIndex);
        BinaryPrimitives.WriteInt32LittleEndian(structContent.AsSpan(4, 4), geometryIndex);
        BinaryPrimitives.WriteInt32LittleEndian(structContent.AsSpan(8, 4), 0x0004); // flags
        return WrapChunk(ChunkIds.AtomicSection, RwLibraryId, WrapChunk(ChunkIds.Struct, RwLibraryId, structContent));
    }

    // ---- TextureNative ----

    private static byte[] BuildTextureNative(string name, int width, int height, byte[] rgba)
    {
        // SA PC TextureNative struct (verified layout):
        // filter u32, addressing u32, name[32], mask[32], rasterFormat u32, fourCC[4],
        // width u16, height u16, depth u8, mips u8, type u8, compression u8, pixels.
        using var ms = new MemoryStream();
        WriteUint(ms, 9);           // filter
        WriteUint(ms, 0x00001106); // addressing (observed value)
        var nameBytes = new byte[32];
        Encoding.ASCII.GetBytes(name, nameBytes);
        ms.Write(nameBytes); // name[32]
        ms.Write(new byte[32]); // mask[32]
        WriteUint(ms, 0x8200);      // rasterFormat (observed)
        ms.Write(new byte[] { (byte)'D', (byte)'X', (byte)'T', (byte)'1' }); // fourCC placeholder; replaced for RGBA below
        WriteUint16(ms, (ushort)width);
        WriteUint16(ms, (ushort)height);
        ms.WriteByte(0); // depth
        ms.WriteByte(1); // mips
        ms.WriteByte(4); // raster type
        ms.WriteByte(0); // compression
        WriteUint(ms, (uint)rgba.Length); // data size of the top-level mip
        ms.Write(rgba);
        var bytes = ms.ToArray();

        // This builder writes uncompressed RGBA8888: fix the header fields.
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x48, 4), 0x0600);
        bytes[0x4C] = 0; bytes[0x4D] = 0; bytes[0x4E] = 0; bytes[0x4F] = 0; // no fourCC
        bytes[0x54] = 32; // depth

        var structContent = bytes;

        using var outer = new MemoryStream();
        outer.Write(BuildChunkHeader(ChunkIds.TextureNative, 0, RwLibraryId));
        outer.Write(BuildChunkHeader(ChunkIds.Struct, structContent.Length, RwLibraryId));
        outer.Write(structContent);
        return FixLength(outer);
    }

    // ---- geometry: asymmetric box ----

    private static (Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] Indices) AsymmetricBox()
    {
        // IR convention (X = side, Y = forward, Z = up). Wider on +X (0.9 vs 0.7),
        // longer on +Y (2.2 vs 1.6), taller on +Z (1.2): any mirroring or wrong axis
        // permutation shows up in bounds tests.
        Vector3[] positions =
        [
            new(-0.7f, -1.6f, 0.0f), new(0.9f, -1.6f, 0.0f), new(0.9f, 2.2f, 0.0f), new(-0.7f, 2.2f, 0.0f),
            new(-0.7f, -1.6f, 1.2f), new(0.9f, -1.6f, 1.2f), new(0.9f, 2.2f, 1.2f), new(-0.7f, 2.2f, 1.2f),
        ];
        Vector3[] normals =
        [
            new(0, 0, -1), new(0, 0, -1), new(0, 0, -1), new(0, 0, -1),
            new(0, 0, 1), new(0, 0, 1), new(0, 0, 1), new(0, 0, 1),
        ];
        Vector2[] uvs =
        [
            new(0, 0), new(1, 0), new(1, 1), new(0, 1),
            new(0, 0), new(1, 0), new(1, 1), new(0, 1),
        ];
        int[] indices =
        [
            0, 1, 2, 0, 2, 3,       // bottom
            4, 6, 5, 4, 7, 6,       // top
            0, 4, 5, 0, 5, 1,       // back
            2, 6, 7, 2, 7, 3,       // front
            1, 5, 6, 1, 6, 2,       // right
            0, 3, 7, 0, 7, 4,       // left
        ];
        return (positions, normals, uvs, indices);
    }

    // ---- small write helpers ----

    private static byte[] FixLength(MemoryStream ms)
    {
        var content = ms.ToArray();
        // Fix the outer chunk length (we wrote 0).
        BinaryPrimitives.WriteUInt32LittleEndian(content.AsSpan(4, 4), (uint)(content.Length - 12));
        return content;
    }

    private static byte[] NullTerminated(string value)
    {
        var bytes = new byte[Encoding.ASCII.GetByteCount(value) + 1];
        Encoding.ASCII.GetBytes(value, bytes);
        return bytes;
    }

    private static void WriteFloat(Span<byte> span, float value) =>
        BinaryPrimitives.WriteSingleLittleEndian(span, value);

    private static void WriteFloatBytes(MemoryStream ms, float value)
    {
        var b = new byte[4];
        WriteFloat(b.AsSpan(0, 4), value);
        ms.Write(b);
    }

    private static void WriteFloat2(MemoryStream ms, Vector2 v)
    {
        var b = new byte[8];
        WriteFloat(b.AsSpan(0, 4), v.X);
        WriteFloat(b.AsSpan(4, 4), v.Y);
        ms.Write(b);
    }

    private static void WriteFloat3(MemoryStream ms, Vector3 v)
    {
        var b = new byte[12];
        WriteFloat(b.AsSpan(0, 4), v.X);
        WriteFloat(b.AsSpan(4, 4), v.Y);
        WriteFloat(b.AsSpan(8, 4), v.Z);
        ms.Write(b);
    }

    private static void WriteUint(MemoryStream ms, uint value)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, value);
        ms.Write(b);
    }

    private static void WriteInt(MemoryStream ms, int value)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(b, value);
        ms.Write(b);
    }

    private static void WriteUint16(MemoryStream ms, ushort value)
    {
        var b = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(b, value);
        ms.Write(b);
    }
}

file static class ChunkIds
{
    public const uint Struct = 0x0001;
    public const uint String = 0x0002;
    public const uint Extension = 0x0003;
    public const uint Texture = 0x0006;
    public const uint Material = 0x0007;
    public const uint MaterialList = 0x0008;
    public const uint AtomicSection = 0x0014;
    public const uint TextureNative = 0x0015;
    public const uint TextureDictionary = 0x0016;
    public const uint GeometryList = 0x001A;
    public const uint Geometry = 0x000F;
    public const uint Clump = 0x0010;
    public const uint FrameList = 0x000E;
    public const uint NodeName = 0x011F;
}

