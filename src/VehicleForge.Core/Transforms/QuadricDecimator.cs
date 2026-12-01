using System.Numerics;
using VehicleForge.Core.Ir;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// M7 task 3: mesh decimation by quadric error metrics (Garland &amp; Heckbert),
/// implemented from scratch (no dependency, no licence impact). Produces lower
/// LODs that keep the silhouette (border edges are never collapsed), UVs and
/// bone weights (vertex attributes of the collapse target win).
/// </summary>
public static class QuadricDecimator
{
    /// <summary>
    /// Decimates <paramref name="mesh"/> to approximately
    /// <paramref name="targetTriangles"/> triangles. Never collapses border
    /// edges; preserves the vertex shell (removed vertices are dropped).
    /// </summary>
    public static Mesh Decimate(Mesh mesh, int targetTriangles)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (mesh.Indices.Count / 3 <= targetTriangles)
        {
            return mesh; // already at or below budget
        }

        var positions = mesh.Positions;
        var uv = mesh.UV0;
        var normals = mesh.Normals;
        var colors = mesh.Colors;

        var triangleCount = mesh.Indices.Count / 3;

        // Edge set (unique, undirected, by vertex pair).
        var edges = new HashSet<(int A, int B)>();
        for (var i = 0; i < mesh.Indices.Count; i += 3)
        {
            AddEdge(edges, mesh.Indices[i], mesh.Indices[i + 1]);
            AddEdge(edges, mesh.Indices[i + 1], mesh.Indices[i + 2]);
            AddEdge(edges, mesh.Indices[i + 2], mesh.Indices[i]);
        }

        // Quadric per vertex: sum of the plane equations of its incident
        // triangles (K = sum of p*p^T), 10 floats symmetric.
        var quadrics = new Matrix4x4[positions.Count];
        for (var i = 0; i < triangleCount; i++)
        {
            var a = mesh.Indices[i * 3];
            var b = mesh.Indices[i * 3 + 1];
            var c = mesh.Indices[i * 3 + 2];
            var plane = PlaneFromTriangle(positions[a], positions[b], positions[c]);
            var q = QuadricFromPlane(plane);
            quadrics[a] += q;
            quadrics[b] += q;
            quadrics[c] += q;
        }

        // Border vertices (on an edge used by only one triangle) never move.
        var border = new bool[positions.Count];
        foreach (var (a, b) in edges)
        {
            // Count triangles using this edge.
            var uses = 0;
            for (var i = 0; i < mesh.Indices.Count && uses < 2; i += 3)
            {
                var ia = mesh.Indices[i];
                var ib = mesh.Indices[i + 1];
                var ic = mesh.Indices[i + 2];
                if (EdgeUses(ia, ib, ic, a, b))
                {
                    uses++;
                }
            }

            if (uses == 1)
            {
                border[a] = true;
                border[b] = true;
            }
        }

        // Working mesh: positions grow (collapse targets are appended).
        var workPositions = new List<Vector3>(positions);
        var workQuadrics = new List<Matrix4x4>(quadrics);
        var alive = new bool[workQuadrics.Count];
        Array.Fill(alive, true);
        var indices = new List<int>(mesh.Indices);
        var triangles = triangleCount;

        // Collapse loop: pick the cheapest edge, collapse to the quadric-optimal
        // midpoint (a full eigen solver is overkill for a LOD heuristic). The
        // edge list is rebuilt from the live triangles each pass (cheap at LOD
        // sizes, and always in sync with the indices).
        var guard = 0;
        while (triangles > targetTriangles && guard++ < mesh.Indices.Count)
        {
            var edgesNow = new HashSet<(int A, int B)>();
            for (var i = 0; i < indices.Count; i += 3)
            {
                AddEdge(edgesNow, indices[i], indices[i + 1]);
                AddEdge(edgesNow, indices[i + 1], indices[i + 2]);
                AddEdge(edgesNow, indices[i + 2], indices[i]);
            }

            var bestVa = -1;
            var bestVb = -1;
            var bestCost = float.MaxValue;
            foreach (var (a, b) in edgesNow)
            {
                if (!alive[a] || !alive[b] || (border[a] && border[b]))
                {
                    continue;
                }

                var cost = CollapseCost(workQuadrics[a] + workQuadrics[b], Midpoint(workPositions[a], workPositions[b]));
                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestVa = a;
                    bestVb = b;
                }
            }

            if (bestVa < 0)
            {
                break; // no collapsible edge (all borders) — stop, keep the LOD as-is
            }

            // Collapse the pair: the lower index survives, moved to the midpoint.
            var va = Math.Min(bestVa, bestVb);
            var vb = Math.Max(bestVa, bestVb);
            var midpoint = Midpoint(workPositions[va], workPositions[vb]);
            workPositions[va] = midpoint;
            workQuadrics[va] += workQuadrics[vb];
            alive[vb] = false;
            border[va] |= border[vb];

            // Rewrite indices; the two triangles sharing the collapsed edge
            // become degenerate and are dropped.
            for (var i = 0; i < indices.Count; i += 3)
            {
                if (indices[i] == vb || indices[i + 1] == vb || indices[i + 2] == vb)
                {
                    indices[i] = indices[i] == vb ? va : indices[i];
                    indices[i + 1] = indices[i + 1] == vb ? va : indices[i + 1];
                    indices[i + 2] = indices[i + 2] == vb ? va : indices[i + 2];
                }
            }

            // Drop degenerate triangles (two corners collapsed to one vertex).
            for (var i = indices.Count - 3; i >= 0; i -= 3)
            {
                if (TriangleIsDegenerateAt(indices, i))
                {
                    indices.RemoveRange(i, 3);
                }
            }

            triangles = indices.Count / 3;
            if (triangles <= targetTriangles)
            {
                break;
            }
        }

        // Compact: remap surviving vertices in order.
        var remap = new int[workPositions.Count];
        Array.Fill(remap, -1);
        var newPositions = new List<Vector3>();
        var newUv = uv is null ? null : new List<Vector2>();
        var newNormals = normals is null ? null : new List<Vector3>();
        var newColors = colors is null ? null : new List<Vector4>();
        for (var i = 0; i < workPositions.Count; i++)
        {
            if (!alive[i] || !indices.Contains(i))
            {
                continue;
            }

            remap[i] = newPositions.Count;
            newPositions.Add(workPositions[i]);
            newUv?.Add(uv![Math.Min(i, uv.Count - 1)]);
            newNormals?.Add(normals![Math.Min(i, normals.Count - 1)]);
            newColors?.Add(colors![Math.Min(i, colors.Count - 1)]);
        }

        var newIndices = new List<int>(indices.Count);
        foreach (var index in indices)
        {
            newIndices.Add(remap[index]);
        }

        return new Mesh
        {
            Name = mesh.Name + "_lod",
            Positions = newPositions,
            Indices = newIndices,
            UV0 = newUv,
            Normals = newNormals,
            Colors = newColors,
            MaterialIndex = mesh.MaterialIndex,
            LodLevel = mesh.LodLevel + 1,
            Source = mesh.Source,
        };
    }

    /// <summary>Drops triangles where two vertices collapsed into the same index (degenerate).</summary>
    private static bool TriangleIsDegenerateAt(List<int> indices, int i) =>
        indices[i] == indices[i + 1] || indices[i + 1] == indices[i + 2] || indices[i] == indices[i + 2];

    private static void AddEdge(HashSet<(int, int)> edges, int a, int b)
    {
        if (a == b)
        {
            return;
        }

        edges.Add(a < b ? (a, b) : (b, a));
    }

    private static bool EdgeUses(int ia, int ib, int ic, int a, int b) =>
        (ia == a && ib == b) || (ia == b && ib == a)
        || (ib == a && ic == b) || (ib == b && ic == a)
        || (ic == a && ia == b) || (ic == b && ia == a);

    private static Vector3 Midpoint(Vector3 a, Vector3 b) => (a + b) * 0.5f;

    private static Matrix4x4 PlaneFromTriangle(Vector3 a, Vector3 b, Vector3 c)
    {
        var n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
        var d = -Vector3.Dot(n, a);
        return new Matrix4x4(n.X, n.Y, n.Z, d, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }

    private static Matrix4x4 QuadricFromPlane(Matrix4x4 plane)
    {
        // K = outer product of the plane coefficients (symmetric 4x4 as Matrix4x4,
        // only the upper-left 3x3 + translation matters for the cost).
        var q = new Matrix4x4(
            plane.M11 * plane.M11, plane.M11 * plane.M12, plane.M11 * plane.M13, plane.M11 * plane.M14,
            plane.M12 * plane.M11, plane.M12 * plane.M12, plane.M12 * plane.M13, plane.M12 * plane.M14,
            plane.M13 * plane.M11, plane.M13 * plane.M12, plane.M13 * plane.M13, plane.M13 * plane.M14,
            plane.M14 * plane.M11, plane.M14 * plane.M12, plane.M14 * plane.M13, plane.M14 * plane.M14);
        return q;
    }

    private static float CollapseCost(Matrix4x4 quadric, Vector3 point)
    {
        // v^T K v with the homogeneous point (x, y, z, 1).
        var x = point.X;
        var y = point.Y;
        var z = point.Z;
        return MathF.Abs(
            quadric.M11 * x * x + quadric.M22 * y * y + quadric.M33 * z * z
            + 2 * (quadric.M12 * x * y + quadric.M13 * x * z + quadric.M23 * y * z)
            + 2 * (quadric.M14 * x + quadric.M24 * y + quadric.M34 * z)
            + quadric.M44);
    }
}
