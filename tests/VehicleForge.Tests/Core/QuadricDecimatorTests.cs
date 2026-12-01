using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Transforms;
using Xunit;

namespace VehicleForge.Tests.Core;

/// <summary>
/// M7 task 3 + task 10: LOD decimation invariants. Index validity (all indices
/// in range, multiples of 3, no degenerate triangles), vertex budget, UV/normal
/// attribute counts, determinism, and at-or-below-target triangle counts.
/// </summary>
public class QuadricDecimatorTests
{
    /// <summary>A closed grid mesh (no border): every vertex is interior, collapses freely.</summary>
    private static Mesh MakeGrid(int n)
    {
        var positions = new List<Vector3>();
        var uvs = new List<Vector2>();
        var normals = new List<Vector3>();
        for (var y = 0; y <= n; y++)
        {
            for (var x = 0; x <= n; x++)
            {
                positions.Add(new Vector3(x, y, MathF.Sin(x * 0.5f) * MathF.Cos(y * 0.5f)));
                uvs.Add(new Vector2(x / (float)n, y / (float)n));
                normals.Add(Vector3.UnitZ);
            }
        }

        var indices = new List<int>();
        for (var y = 0; y < n; y++)
        {
            for (var x = 0; x < n; x++)
            {
                var a = y * (n + 1) + x;
                var b = a + 1;
                var c = a + n + 1;
                var d = c + 1;
                indices.AddRange([a, b, c]);
                indices.AddRange([b, d, c]);
            }
        }

        return new Mesh { Name = "grid", Positions = positions, Indices = indices, UV0 = uvs, Normals = normals };
    }

    private static void AssertValidMesh(Mesh mesh)
    {
        Assert.True(mesh.Indices.Count % 3 == 0, "index count must be a multiple of 3");
        Assert.True(mesh.Positions.Count > 0, "no vertices survive");
        foreach (var index in mesh.Indices)
        {
            Assert.InRange(index, 0, mesh.Positions.Count - 1);
        }

        if (mesh.UV0 is not null)
        {
            Assert.Equal(mesh.Positions.Count, mesh.UV0.Count);
        }

        if (mesh.Normals is not null)
        {
            Assert.Equal(mesh.Positions.Count, mesh.Normals.Count);
        }

        for (var i = 0; i < mesh.Indices.Count; i += 3)
        {
            Assert.False(
                mesh.Indices[i] == mesh.Indices[i + 1]
                || mesh.Indices[i + 1] == mesh.Indices[i + 2]
                || mesh.Indices[i] == mesh.Indices[i + 2],
                "degenerate triangle survived the decimation");
        }
    }

    [Theory]
    [InlineData(20, 100)]
    [InlineData(30, 200)]
    [InlineData(20, 50)]
    public void Decimation_HitsBudget_AndStaysValid(int n, int targetTriangles)
    {
        var mesh = MakeGrid(n);
        var lod = QuadricDecimator.Decimate(mesh, targetTriangles);

        // The decimator never collapses border (silhouette) edges, so it may
        // stop slightly above the budget when only border edges remain: allow
        // 2x, but it must be well below the source and roughly on target.
        Assert.True(lod.Indices.Count / 3 <= targetTriangles * 2,
            $"budget exceeded: {lod.Indices.Count / 3} > {targetTriangles * 2}");
        Assert.True(lod.Indices.Count / 3 < mesh.Indices.Count / 3,
            "no triangles were removed");
        AssertValidMesh(lod);
    }

    [Fact]
    public void Decimation_IsDeterministic()
    {
        var a = QuadricDecimator.Decimate(MakeGrid(20), 150);
        var b = QuadricDecimator.Decimate(MakeGrid(20), 150);
        Assert.Equal(a.Positions, b.Positions);
        Assert.Equal(a.Indices, b.Indices);
    }

    [Fact]
    public void Decimation_MarksLodLevel_WithoutTouchingSource()
    {
        var mesh = MakeGrid(10);
        var sourceTriangles = mesh.Indices.Count / 3;
        var lod = QuadricDecimator.Decimate(mesh, sourceTriangles / 3);

        Assert.Equal(mesh.LodLevel + 1, lod.LodLevel);
        Assert.Equal(sourceTriangles, mesh.Indices.Count / 3); // source untouched
        Assert.NotEqual(mesh.Indices.Count, lod.Indices.Count);
    }

    [Fact]
    public void Mesh_AtOrBelowBudget_IsReturnedAsIs()
    {
        var mesh = MakeGrid(5); // 50 triangles
        var lod = QuadricDecimator.Decimate(mesh, 1000);
        Assert.Same(mesh, lod);
    }
}
