using System.Numerics;

namespace VehicleForge.Core.Ir;

/// <summary>Vehicle kind. Matches GTA vehicle classes loosely; extensible.</summary>
public enum VehicleKind
{
    Car,
    Bike,
    Boat,
    Plane,
    Helicopter,
    Trailer,
    Unknown,
}

/// <summary>Model state variant (SA uses separate frames for damaged parts).</summary>
public enum PartState
{
    Intact,
    Damaged,
}

/// <summary>Tuning (mod-shop) slot a part becomes when mod kits are enabled.</summary>
public enum ModSlot
{
    None,
    Spoiler,
    BumperFront,
    BumperRear,
    Skirt,
    Exhaust,
    Bonnet,
    Roof,
    Grille,
    Intercooler,
}

/// <summary>Semantic role of a material, format-independent.</summary>
public enum MaterialRole
{
    Generic,
    PaintPrimary,
    PaintSecondary,
    Glass,
    Tyre,
    Light,
    Chrome,
    Interior,
    Misc,
}

/// <summary>Paint channel a material responds to.</summary>
public enum PaintChannel
{
    None,
    Primary,
    Secondary,
    Pearl,
    Wheel,
}

[Flags]
public enum MaterialFlags
{
    None = 0,
    DoubleSided = 1 << 0,
    AlphaTest = 1 << 1,
    AlphaBlend = 1 << 2,
    Emissive = 1 << 3,
}

/// <summary>Semantic tags for bones/parts, shared vocabulary across formats.</summary>
public enum SemanticTag
{
    None,
    Chassis,
    Bonnet,
    Boot,
    DoorFrontLeft,
    DoorFrontRight,
    DoorRearLeft,
    DoorRearRight,
    WheelFrontLeft,
    WheelFrontRight,
    WheelRearLeft,
    WheelRearRight,
    WheelSpare,
    BumperFront,
    BumperRear,
    Windscreen,
    WindowRear,
    MirrorLeft,
    MirrorRight,
    Exhaust,
    SteeringWheel,
    SeatDriver,
    SeatPassenger,
    SeatRear,
    HeadlightLeft,
    HeadlightRight,
    TaillightLeft,
    TaillightRight,
    IndicatorLeft,
    IndicatorRight,
    BrakeLight,
    ReverseLight,
    NumberPlate,
    Interior,
    EngineBay,
    Misc,
    Wheel, // the shared "wheel" template mesh
    WingLeft,
    WingRight,
}

/// <summary>Provenance of an IR object for traceability in report messages.</summary>
public sealed record SourceInfo(string File, string? OriginalName = null, string? Chunk = null)
{
    public override string ToString() => OriginalName is null
        ? File
        : $"{File}:{OriginalName}";
}

/// <summary>Neutral vehicle model, the hub between all readers and writers.</summary>
public sealed class Vehicle
{
    public required string Name { get; init; }

    public VehicleKind Kind { get; set; } = VehicleKind.Unknown;

    public SourceInfo? Source { get; init; }

    public List<Bone> Skeleton { get; } = [];

    public List<Part> Parts { get; } = [];

    public List<Material> Materials { get; } = [];

    public List<Texture> Textures { get; } = [];

    public CollisionSet? Collision { get; set; }

    public List<LightPoint> Lights { get; } = [];

    public Dictionary<string, object> Extras { get; } = [];

    public int AddBone(Bone bone)
    {
        Skeleton.Add(bone);
        return Skeleton.Count - 1;
    }

    public int AddPart(Part part)
    {
        Parts.Add(part);
        return Parts.Count - 1;
    }

    public int AddMaterial(Material material)
    {
        Materials.Add(material);
        return Materials.Count - 1;
    }

    public int AddTexture(Texture texture)
    {
        Textures.Add(texture);
        return Textures.Count - 1;
    }
}

/// <summary>A transform node in the hierarchy (maps to RW frames and V bones).</summary>
public sealed class Bone
{
    public required string Name { get; init; }

    public int ParentIndex { get; set; } = -1;

    public required Matrix4x4 LocalTransform { get; set; }

    public SemanticTag SemanticTag { get; set; } = SemanticTag.None;

    public SourceInfo? Source { get; init; }
}

/// <summary>A logical part of the vehicle, bound to a bone, with one or more meshes.</summary>
public sealed class Part
{
    public required string Name { get; init; }

    public SemanticTag SemanticTag { get; set; } = SemanticTag.None;

    public int BoneIndex { get; set; } = -1;

    public PartState State { get; set; } = PartState.Intact;

    /// <summary>Tuning slot this part fills (set by ModPartsStep; 0 = not a mod part).</summary>
    public ModSlot ModSlot { get; set; } = ModSlot.None;

    public List<Mesh> Meshes { get; } = [];

    public SourceInfo? Source { get; init; }
}

/// <summary>A renderable mesh with a single material.</summary>
public sealed class Mesh
{
    public required string Name { get; init; }

    public required List<Vector3> Positions { get; init; }

    public required List<int> Indices { get; init; }

    public List<Vector3>? Normals { get; set; }

    public List<Vector4>? Colors { get; set; }

    /// <summary>UV channel 0, always present if textured.</summary>
    public List<Vector2>? UV0 { get; set; }

    /// <summary>UV channel 1, optional.</summary>
    public List<Vector2>? UV1 { get; set; }

    public int MaterialIndex { get; set; } = -1;

    public int LodLevel { get; set; }

    public SourceInfo? Source { get; init; }
}

/// <summary>A surface description, semantic and format-independent.</summary>
public sealed class Material
{
    public required string Name { get; init; }

    public MaterialRole Role { get; set; } = MaterialRole.Generic;

    public Vector4 BaseColor { get; set; } = Vector4.One;

    public MaterialFlags Flags { get; set; } = MaterialFlags.None;

    public PaintChannel PaintChannel { get; set; } = PaintChannel.None;

    public MaterialTextureSet Textures { get; } = new();

    public SourceInfo? Source { get; init; }
}

public sealed class MaterialTextureSet
{
    public string? Diffuse { get; set; }

    public string? Normal { get; set; }

    public string? Specular { get; set; }

    public string? Emissive { get; set; }

    public string? Mask { get; set; }

    public IEnumerable<string> Names
    {
        get
        {
            if (Diffuse is not null) yield return Diffuse;
            if (Normal is not null) yield return Normal;
            if (Specular is not null) yield return Specular;
            if (Emissive is not null) yield return Emissive;
            if (Mask is not null) yield return Mask;
        }
    }
}

/// <summary>Pixel format of a decoded or compressed texture.</summary>
public enum TextureFormat
{
    Rgba8,
    Bgra8,
    Rgb8,
    Bc1, // DXT1
    Bc2, // DXT3
    Bc3, // DXT5
}

/// <summary>A texture, always decoded to RGBA8 by readers.</summary>
public sealed class Texture
{
    public required string Name { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public TextureFormat Format { get; init; } = TextureFormat.Rgba8;

    /// <summary>RGBA8 pixel data, row-major, top-down, length = Width * Height * 4.</summary>
    public required byte[] Pixels { get; init; }

    public bool IsGenerated { get; set; }

    public SourceInfo? Source { get; init; }
}

/// <summary>Collision data (SA COL or V bounds).</summary>
public sealed class CollisionSet
{
    public List<CollisionBox> Boxes { get; } = [];

    public List<CollisionSphere> Spheres { get; } = [];

    public List<CollisionMesh> Meshes { get; } = [];

    public SourceInfo? Source { get; init; }
}

public sealed record CollisionBox(Vector3 Center, Vector3 HalfExtents, Vector3 Rotation, string? Material, int SurfaceId);

public sealed record CollisionSphere(Vector3 Center, float Radius, string? Material, int SurfaceId);

public sealed class CollisionMesh
{
    public required List<Vector3> Vertices { get; init; }

    public required List<int> Indices { get; init; }
}

/// <summary>A light emitter.</summary>
public sealed class LightPoint
{
    public required string Name { get; init; }

    public required Vector3 Position { get; init; }

    public Vector3 Direction { get; init; }

    public Vector4 Colour { get; init; } = Vector4.One;

    public SemanticTag Role { get; set; } = SemanticTag.None;

    public SourceInfo? Source { get; init; }
}
