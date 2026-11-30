using System.Numerics;
using SharpGLTF.Schema2;

var model = ModelRoot.Load(args[0], new ReadSettings() { Validation = SharpGLTF.Validation.ValidationMode.TryFix });

var vmin = new Vector3(float.MaxValue);
var vmax = new Vector3(float.MinValue);
var vertexCount = 0;

foreach (var scene in model.LogicalScenes)
{
    foreach (var node in scene.VisualChildren)
    {
        Collect(node, Matrix4x4.Identity);
    }
}

Console.WriteLine($"nodes={model.LogicalNodes.Count} meshes={model.LogicalMeshes.Count} materials={model.LogicalMaterials.Count} images={model.LogicalImages.Count} verts={vertexCount}");
Console.WriteLine($"size: X={vmax.X - vmin.X:F2} (width), Y={vmax.Y - vmin.Y:F2} (height), Z={vmax.Z - vmin.Z:F2} (length) min=({vmin.X:F2},{vmin.Y:F2},{vmin.Z:F2})");

foreach (var m in model.LogicalMaterials.Take(8))
{
    var found = false;
    foreach (var channel in m.Channels)
    {
        if (!channel.Key.Contains("BaseColor", StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        found = true;
        var f = channel.Color;
        var texture = channel.Texture?.PrimaryImage?.Name ?? "none";
        Console.WriteLine($"  material '{m.Name}' baseColor=[{f.X:F2},{f.Y:F2},{f.Z:F2},{f.W:F2}] texture={texture}");
    }

    if (!found)
    {
        Console.WriteLine($"  material '{m.Name}' (no base color channel)");
    }
}

void Collect(Node node, Matrix4x4 parent)
{
    var world = node.LocalMatrix * parent;
    if (node.Mesh is { } mesh)
    {
        foreach (var prim in mesh.Primitives)
        {
            var pos = prim.GetVertexAccessor("POSITION")?.AsVector3Array();
            if (pos is null) continue;
            foreach (var v in pos)
            {
                vertexCount++;
                var w = Vector3.Transform(v, world);
                vmin = Vector3.Min(vmin, w);
                vmax = Vector3.Max(vmax, w);
            }
        }
    }

    foreach (var child in node.VisualChildren)
    {
        Collect(child, world);
    }
}
