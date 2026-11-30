using System.IO;
using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Preview;
using Xunit;

namespace VehicleForge.Tests.Gltf;

public class GltfExporterTests
{
    private static Vehicle BuildVehicle()
    {
        var vehicle = new Vehicle { Name = "testcar" };
        vehicle.AddBone(new Bone { Name = "chassis", LocalTransform = Matrix4x4.Identity });
        vehicle.AddBone(new Bone
        {
            Name = "wheel_lf_dummy",
            ParentIndex = 0,
            LocalTransform = Matrix4x4.CreateTranslation(-0.8f, 0, 1.3f),
        });
        vehicle.AddMaterial(new Material
        {
            Name = "paint",
            BaseColor = new Vector4(1, 0, 0, 1),
            Textures = { Diffuse = "bodywork" },
        });
        vehicle.AddTexture(new Texture
        {
            Name = "bodywork",
            Width = 2,
            Height = 2,
            Pixels =
            [
                255, 0, 0, 255, 0, 255, 0, 255,
                0, 0, 255, 255, 255, 255, 0, 255,
            ],
        });

        var body = new Part { Name = "chassis", BoneIndex = 0 };
        body.Meshes.Add(new Mesh
        {
            Name = "body",
            Positions = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)],
            Normals = [new(0, 0, 1), new(0, 0, 1), new(0, 0, 1)],
            UV0 = [new(0, 0), new(1, 0), new(0, 1)],
            Indices = [0, 1, 2],
            MaterialIndex = 0,
        });
        vehicle.AddPart(body);

        var wheel = new Part { Name = "wheel_lf_dummy", BoneIndex = 1 };
        wheel.Meshes.Add(new Mesh
        {
            Name = "wheel",
            Positions = [new(0, 0, 0), new(0.3f, 0, 0), new(0, 0.3f, 0)],
            Indices = [0, 1, 2],
            MaterialIndex = 0,
        });
        vehicle.AddPart(wheel);
        return vehicle;
    }

    [Fact]
    public void Export_WritesValidGlb()
    {
        var report = new Report();
        var exporter = new GltfExporter();
        var path = Path.Combine(Path.GetTempPath(), $"vf-test-{Guid.NewGuid():N}.glb");
        try
        {
            exporter.Export(BuildVehicle(), path, report);

            Assert.True(File.Exists(path));
            var glb = File.ReadAllBytes(path);
            // glb magic: 'glTF'
            Assert.Equal(0x46546C67, System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(glb.AsSpan(0, 4)));

            var model = SharpGLTF.Schema2.ModelRoot.ParseGLB(glb);
            Assert.NotEmpty(model.LogicalMeshes);
            Assert.Contains(model.LogicalNodes, n => n.Name == "chassis");
            Assert.Contains(model.LogicalNodes, n => n.Name == "wheel_lf_dummy");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Export_HierarchyIsPreserved()
    {
        var report = new Report();
        var exporter = new GltfExporter();
        var path = Path.Combine(Path.GetTempPath(), $"vf-test-{Guid.NewGuid():N}.glb");
        try
        {
            exporter.Export(BuildVehicle(), path, report);
            var model = SharpGLTF.Schema2.ModelRoot.ParseGLB(File.ReadAllBytes(path));

            // The frame node ("wheel_lf_dummy") holds the mesh under a variant child.
            var frame = model.LogicalNodes.First(n => n.Name == "wheel_lf_dummy");
            Assert.NotNull(frame.VisualParent);
            Assert.Equal("chassis", frame.VisualParent.Name);

            // The mesh lives in a child node that carries the part metadata.
            var variant = model.LogicalNodes.FirstOrDefault(c =>
                c.VisualParent?.Name == "wheel_lf_dummy"
                && (c.Extras?.ToString() ?? string.Empty).Contains("Intact", StringComparison.Ordinal));
            Assert.NotNull(variant);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Export_MaterialsCarryTexture()
    {
        var report = new Report();
        var exporter = new GltfExporter();
        var path = Path.Combine(Path.GetTempPath(), $"vf-test-{Guid.NewGuid():N}.glb");
        try
        {
            exporter.Export(BuildVehicle(), path, report);
            var model = SharpGLTF.Schema2.ModelRoot.ParseGLB(File.ReadAllBytes(path));
            Assert.NotEmpty(model.LogicalImages);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Export_DamagedVariantIsUnderTheBoneSoItInheritsTheTransform()
    {
        // Regression: the damaged node used to be a root node, so it rendered at the
        // origin (in the middle of the car) instead of at its frame.
        var vehicle = BuildVehicle();
        var damaged = new Part { Name = "chassis_dam", BoneIndex = 0, State = PartState.Damaged };
        damaged.Meshes.Add(new Mesh
        {
            Name = "body-dam",
            Positions = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)],
            Indices = [0, 1, 2],
            MaterialIndex = 0,
        });
        vehicle.AddPart(damaged);

        var report = new Report();
        var path = Path.Combine(Path.GetTempPath(), $"vf-test-{Guid.NewGuid():N}.glb");
        try
        {
            new GltfExporter().Export(vehicle, path, report);
            var model = SharpGLTF.Schema2.ModelRoot.ParseGLB(File.ReadAllBytes(path));

            var damagedNode = model.LogicalNodes.FirstOrDefault(n => n.Name.StartsWith("chassis_dam", StringComparison.Ordinal));
            Assert.NotNull(damagedNode);

            // It must have a visual parent (the frame node), not be a root node.
            Assert.NotNull(damagedNode!.VisualParent);
            Assert.Contains("Damaged", damagedNode.Extras?.ToString() ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class PngEncoderTests
{
    [Fact]
    public void EncodeRgba_ProducesPngHeaderAndIend()
    {
        var pixels = new byte[2 * 2 * 4];
        var png = PngEncoder.EncodeRgba(2, 2, pixels);
        Assert.Equal(0x89, png[0]);
        Assert.Equal(0x50, png[1]); // P
        Assert.Equal(0x4E, png[2]); // N
        Assert.Equal(0x47, png[3]); // G
        // IEND chunk: length(4) + "IEND"(4) + CRC(4) = 12 trailing bytes
        var tail = png[^12..];
        Assert.Equal(0x49, tail[4]); // I
        Assert.Equal(0x45, tail[5]); // E
        Assert.Equal(0x4E, tail[6]); // N
        Assert.Equal(0x44, tail[7]); // D
    }

    [Fact]
    public void EncodeRgba_RejectsWrongBufferSize()
    {
        Assert.Throws<ArgumentException>(() => PngEncoder.EncodeRgba(2, 2, new byte[10]));
    }
}

