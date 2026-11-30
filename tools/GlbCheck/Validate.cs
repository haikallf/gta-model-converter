using SharpGLTF.Schema2;
using SharpGLTF.Validation;

foreach (var file in args)
{
    Console.WriteLine($"== {Path.GetFileName(file)} ==");
    try
    {
        var model = ModelRoot.Load(file, new ReadSettings { Validation = ValidationMode.Strict });
        Console.WriteLine("  strict load: OK");
        Console.WriteLine($"  meshes={model.LogicalMeshes.Count} nodes={model.LogicalNodes.Count} images={model.LogicalImages.Count}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"  strict load FAILED: {ex.GetType().Name}: {ex.Message}");
        if (ex.InnerException is { } inner)
        {
            Console.WriteLine($"    inner: {inner.Message}");
        }
    }
}
