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
            var wheel = model.LogicalNodes.Single(n => n.Name == "wheel_lf_dummy");
            Assert.NotNull(wheel.VisualParent);
            Assert.Equal("chassis", wheel.VisualParent.Name);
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

