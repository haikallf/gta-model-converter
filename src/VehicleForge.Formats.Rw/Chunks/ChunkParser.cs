using System.Buffers.Binary;
using System.Text;

namespace VehicleForge.Formats.Rw.Chunks;

/// <summary>Known RenderWare chunk type IDs (RW 3.x). Others are skipped with a warning.</summary>
public static class ChunkIds
{
    public const uint Struct = 0x0001;
    public const uint String = 0x0002;
    public const uint Extension = 0x0003;
    public const uint Texture = 0x0006;
    public const uint Material = 0x0007;
    public const uint MaterialList = 0x0008;
    public const uint TextureNative = 0x0015;
    public const uint TextureDictionary = 0x0016;
    public const uint GeometryList = 0x001A;
    public const uint Geometry = 0x000F;
    public const uint Clump = 0x0010;
    public const uint FrameList = 0x000E;
    public const uint AtomicSection = 0x0014;
    public const uint HAnimPlugin = 0x011E;
    public const uint SpecularMaterial = 0x0118;
    public const uint ReflectionMaterial = 0x0119;
    public const uint BinMeshPLG = 0x050F;
    /// <summary>Node Name plugin chunk ids: standard 0x011F and SA's 0x0253F2FE encoding (verify: both observed).</summary>
    public const uint NodeName = 0x011F;
    public const uint NodeNameSA = 0x0253F2FE;
    public const uint MatEffects = 0x0120;

    // SA-specific plugin chunks (observed in the stock DFFs; content not needed for the preview).
    /// <summary>SA material extension: material effects variant (24 bytes inside a Material).</summary>
    public const uint MatEffectsSA = 0x0253F2FC;
    /// <summary>SA material extension: specular material variant (28 bytes inside a Material).</summary>
    public const uint SpecularMaterialSA = 0x0253F2F6;
    /// <summary>SA geometry extension: uv/flags data (4 bytes inside a Geometry).</summary>
    public const uint GeometryFlagsSA = 0x0253F2FD;
    /// <summary>RW skin/"more" plugin that precedes BinMeshPLG (0x050F) in a Geometry.</summary>
    public const uint MoreData = 0x050E;

    /// <summary>Chunk headers carry a library id; version = (id >> 0x10) & 0x3F, RW 3.3(0x33) etc.</summary>
    public static string VersionName(uint libraryId)
    {
        var version = (libraryId >> 16) & 0x3F;
        return version switch
        {
            0x33 => "RW 3.3 (SA)",
            0x34 => "RW 3.4 (SA)",
            0x30 => "RW 3.0",
            0x31 => "RW 3.1",
            0x35 => "RW 3.5",
            _ => $"RW version field 0x{version:X2}",
        };
    }
}

/// <summary>A parsed chunk: id, length, file offset, and raw content bytes.</summary>
public sealed record RwChunk(uint Id, uint Length, long Offset, uint LibraryId, byte[] Content)
{
    public bool IsStruct => Id == ChunkIds.Struct;

    public bool IsString => Id == ChunkIds.String;

    public bool IsExtension => Id == ChunkIds.Extension;

    public string Version => ChunkIds.VersionName(LibraryId);
}

/// <summary>
/// Parses the RW chunk tree. Every chunk is returned with its content bytes;
/// nested parsing is done by the reader (reader-driven, tolerant of unknown chunks).
/// </summary>
public static class ChunkParser
{
    public sealed record ParsedChunk(uint Id, uint LibraryId, long Offset, uint Length, byte[] Content, List<ParsedChunk> Children)
    {
        public string TypeName => ChunkNames.NameOf(Id);
    }

    /// <summary>Parses a chunk and, if it is a container (non-leaf), its children.</summary>
    public static ParsedChunk Parse(byte[] data, long baseOffset = 0)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < 12)
        {
            throw new InvalidDataException($"Chunk header needs 12 bytes, got {data.Length}.");
        }

        var id = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4));
        var length = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4, 4));
        var libraryId = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8, 4));

        if (length > data.Length - 12)
        {
            throw new InvalidDataException($"Chunk {ChunkNames.NameOf(id)} at offset {baseOffset} declares {length} bytes but only {data.Length - 12} remain.");
        }

        var content = data[12..(12 + (int)length)];
        var children = new List<ParsedChunk>();

        // Struct and String carry raw data (the reader interprets them);
        // every other chunk is a container and is recursed into.
        if (id is not (ChunkIds.Struct or ChunkIds.String))
        {
            children = ParseChildren(content);
        }

        return new ParsedChunk(id, libraryId, baseOffset, length, content, children);
    }

    /// <summary>Parses sequential child chunks inside a content buffer.</summary>
    public static List<ParsedChunk> ParseChildren(byte[] content)
    {
        var children = new List<ParsedChunk>();
        var pos = 0;
        while (pos + 12 <= content.Length)
        {
            var id = BinaryPrimitives.ReadUInt32LittleEndian(content.AsSpan(pos, 4));
            var length = BinaryPrimitives.ReadUInt32LittleEndian(content.AsSpan(pos + 4, 4));
            if (pos + 12 + length > content.Length)
            {
                // Truncated chunk: stop, but report what we got.
                break;
            }

            var libraryId = BinaryPrimitives.ReadUInt32LittleEndian(content.AsSpan(pos + 8, 4));
            var childContent = content[(pos + 12)..(pos + 12 + (int)length)];

            var child = new ParsedChunk(id, libraryId, pos, length, childContent, ParseChildrenFor(id, childContent));
            children.Add(child);
            pos += 12 + (int)length;
        }

        return children;
    }

    private static List<ParsedChunk> ParseChildrenFor(uint id, byte[] content) =>
        id is ChunkIds.Struct or ChunkIds.String
            ? new List<ParsedChunk>()
            : ParseChildren(content);
}

/// <summary>Human-readable names for common chunk ids.</summary>
public static class ChunkNames
{
    private static readonly Dictionary<uint, string> Names = new()
    {
        [ChunkIds.Struct] = "Struct",
        [ChunkIds.String] = "String",
        [ChunkIds.Extension] = "Extension",
        [ChunkIds.Texture] = "Texture",
        [ChunkIds.Material] = "Material",
        [ChunkIds.MaterialList] = "MaterialList",
        [ChunkIds.AtomicSection] = "Atomic",
        [ChunkIds.TextureNative] = "TextureNative",
        [ChunkIds.TextureDictionary] = "TextureDictionary",
        [ChunkIds.GeometryList] = "GeometryList",
        [ChunkIds.Geometry] = "Geometry",
        [ChunkIds.Clump] = "Clump",
        [ChunkIds.FrameList] = "FrameList",
        [ChunkIds.NodeName] = "NodeName",
        [ChunkIds.HAnimPlugin] = "HAnimPlugin",
        [ChunkIds.MatEffects] = "MatEffects",
        [ChunkIds.SpecularMaterial] = "SpecularMaterial",
        [ChunkIds.ReflectionMaterial] = "ReflectionMaterial",
        [ChunkIds.BinMeshPLG] = "BinMeshPLG",
        [ChunkIds.MatEffectsSA] = "MatEffects(SA)",
        [ChunkIds.SpecularMaterialSA] = "SpecularMaterial(SA)",
        [ChunkIds.GeometryFlagsSA] = "GeometryFlags(SA)",
        [ChunkIds.MoreData] = "MoreData",
    };

    public static string NameOf(uint id) =>
        Names.GetValueOrDefault(id, $"Unknown(0x{id:X4})");
}

