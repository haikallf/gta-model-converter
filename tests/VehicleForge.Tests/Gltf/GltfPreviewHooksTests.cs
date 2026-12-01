using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;
using VehicleForge.Preview;
using Xunit;

namespace VehicleForge.Tests.Gltf;

/// <summary>
/// M7 task 9: preview hooks. The exported glb carries the collision set as
/// its own vf_collision node (toggleable overlay), per-part LOD levels in
/// node extras, and skips invalid collision triangles instead of crashing.
/// </summary>
public class GltfPreviewHooksTests
{
    private static Vehicle BuildVehicle(bool withCollision)
    {
        var vehicle = new Vehicle { Name = "hooktest" };
        vehicle.AddBone(new Bone { Name = "chassis", LocalTransform = Matrix4x4.Identity });
        vehicle.AddMaterial(new Material { Name = "paint", Textures = { Diffuse = "bodywork" } });
        vehicle.AddTexture(new Texture { Name = "bodywork", Width = 2, Height = 2, Pixels = new byte[16] });

        var body = new Part { Name = "chassis", BoneIndex = 0 };
        body.Meshes.Add(new Mesh
        {
            Name = "body",
            Positions = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)],
            Normals = [new(0, 0, 1), new(0, 0, 1), new(0, 0, 1)],
            UV0 = [new(0, 0), new(1, 0), new(0, 1)],
            Indices = [0, 1, 2],
            MaterialIndex = 0,
            LodLevel = 0,
        });
        body.Meshes.Add(new Mesh
        {
            Name = "body_lod1",
            Positions = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)],
            Normals = [new(0, 0, 1), new(0, 0, 1), new(0, 0, 1)],
            Indices = [0, 1, 2],
            MaterialIndex = 0,
            LodLevel = 1,
        });
        vehicle.AddPart(body);

        if (withCollision)
        {
            // One valid triangle and one referencing an out-of-range vertex.
            vehicle.Collision = new CollisionSet();
            vehicle.Collision.Meshes.Add(new CollisionMesh
            {
                Vertices = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(1, 1, 0)],
                Indices = [0, 1, 2, 0, 1, 99],
            });
        }

        return vehicle;
    }

    [Fact]
    public void Export_IncludesCollisionNode_AndLodExtras()
    {
        var vehicle = BuildVehicle(withCollision: true);
        var path = Path.Combine(Path.GetTempPath(), "vf-m7-glb-" + Guid.NewGuid().ToString("N") + ".glb");
        try
        {
            var report = new Report();
            new GltfExporter().Export(vehicle, path, report);
            Assert.False(report.HasErrors);

            // Parse the glb back: the collision node and the LOD extras are there.
            var model = SharpGLTF.Schema2.ModelRoot.Load(path);
            var allNodes = new List<SharpGLTF.Schema2.Node>();
            foreach (var scene in model.LogicalScenes)
            {
                CollectNodes(scene.VisualChildren, allNodes);
            }

            Assert.Contains(allNodes, n => n.Name == "vf_collision");

            // The part node (not the bone node) carries the extras; identify it by
            // the vfPartName extra.
            var partNode = allNodes.FirstOrDefault(n => n.Extras?["vfPartName"]?.GetValue<string>() == "chassis");
            Assert.NotNull(partNode);
            var extras = partNode!.Extras ?? throw new InvalidOperationException("chassis part node has no extras");
            var lod = extras["vfLodLevel"]?.GetValue<int>() ?? -1;
            Assert.Equal(1, lod);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static void CollectNodes(IEnumerable<SharpGLTF.Schema2.Node> nodes, List<SharpGLTF.Schema2.Node> into)
    {
        foreach (var node in nodes)
        {
            into.Add(node);
            CollectNodes(node.VisualChildren, into);
        }
    }

    private static SharpGLTF.Schema2.Node? FindNodeRecursive(IEnumerable<SharpGLTF.Schema2.Node> nodes, string name)
    {
        foreach (var node in nodes)
        {
            if (node.Name == name)
            {
                return node;
            }

            var child = FindNodeRecursive(node.VisualChildren, name);
            if (child is not null)
            {
                return child;
            }
        }

        return null;
    }
}
