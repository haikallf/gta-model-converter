using VehicleForge.Core;
using VehicleForge.Core.Reporting;
using VehicleForge.Formats.Rage;
using Xunit;

namespace VehicleForge.Tests.Rage;

/// <summary>
/// M5 regression tests for the SA → V Legacy writer.
///
/// The bug these guard: the vehicle vertex layout is skinned (PBBNCTT), so a
/// rebuilt geometry MUST carry blend weights, blend indices, an opaque vertex
/// colour AND the geometry's bone palette. Without them the skinned mesh
/// collapses to the origin and renders nothing (M5 game test 2026-12-01).
/// </summary>
public class SaToLegacyWriterTests
{
    private static readonly string SultanYft = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sultan.yft"));

    private static readonly string BansheeDff = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "spikes", "out", "sa-stock", "banshee.dff"));

    private static bool SamplesAvailable => File.Exists(SultanYft) && File.Exists(BansheeDff);

    [Fact]
    public void WrittenVehicle_HasBlendWeights_Indices_AndBonePalette()
    {
        if (!SamplesAvailable)
        {
            return; // local samples absent; skipping.
        }

        var outDir = Path.Combine(Path.GetTempPath(), "vf-m5-writer-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new Report();
            var service = new SaToLegacyConversionService();
            var result = service.Convert(BansheeDff, outDir, SultanYft, "car-2door", null, report);
            Assert.False(report.HasErrors,
                string.Join("; ", report.Entries.Where(e => e.Severity == Severity.Error).Select(e => e.Message)));

            var geometries = YftGeometryChecks.ReadGeometries(result.YftPath, report);
            Assert.NotEmpty(geometries);

            foreach (var geometry in geometries)
            {
                Assert.True(geometry.VertexCount > 0);
                Assert.True(geometry.IndexCount > 0);

                // The skin index targets the geometry's own bone palette.
                Assert.True(geometry.BonePaletteCount > 0, "the geometry has no bone palette; skin indices cannot resolve");

                // The layout is skinned, so blend data must be present.
                Assert.Contains('B', geometry.Layout);
                Assert.Equal(4, geometry.BlendWeights.Length);
                Assert.Equal(4, geometry.BlendIndices.Length);

                // At least one influence with full weight (255) — otherwise the
                // vertex collapses to the origin and does not render.
                Assert.True(geometry.BlendWeights.Contains((byte)255),
                    "no full-weight bone influence: the skinned mesh would not render");

                // The vertex colour must be opaque (alpha 255) — alpha 0 hides the mesh.
                Assert.Equal(4, geometry.VertexColour.Length);
                Assert.Equal(255, geometry.VertexColour[3]);
            }
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, true);
            }
        }
    }

    [Fact]
    public void WrittenVehicle_ReplacesEveryLod_WithValidShaderIds_OnTheGround()
    {
        if (!SamplesAvailable)
        {
            return;
        }

        var outDir = Path.Combine(Path.GetTempPath(), "vf-m5-lod-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new Report();
            var result = new SaToLegacyConversionService().Convert(BansheeDff, outDir, SultanYft, "car-2door", null, report);
            var summary = YftGeometryChecks.ReadDrawableSummary(result.YftPath, report);

            // Every LOD holds SA geometry whose shader ids resolve in the replaced shader set
            // (stock LOD models kept ids from the 16-shader template set).
            Assert.Equal(4, summary.Lods.Count);
            foreach (var lod in summary.Lods)
            {
                Assert.True(lod.GeometryCount > 0, $"LOD '{lod.Lod}' has no geometry");
                Assert.True(lod.MaxShaderId < summary.ShaderCount,
                    $"LOD '{lod.Lod}' references shader {lod.MaxShaderId} but only {summary.ShaderCount} exist");
            }

            // More than the chassis alone: doors, bumpers, wheels... are merged in.
            Assert.True(summary.Lods[0].Triangles > 1500, $"only {summary.Lods[0].Triangles} triangles in the High LOD");

            // The model is fitted to the template's frame (origin near axle height, body
            // bottom a little below it), not lifted onto z=0, and scaled to V proportions.
            Assert.InRange(summary.BoundsMinZ, -0.6f, -0.1f);
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, true);
            }
        }
    }

    [Fact]
    public void WrittenVehicle_ChildGeometryShaderIdsResolve()
    {
        if (!SamplesAvailable)
        {
            return;
        }

        var outDir = Path.Combine(Path.GetTempPath(), "vf-m5-children-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new Report();
            var result = new SaToLegacyConversionService().Convert(BansheeDff, outDir, SultanYft, "car-2door", null, report);
            var summary = YftGeometryChecks.ReadChildGeometrySummary(result.YftPath, report);

            // The template's physics children (sultan wheels/hubs) are emptied: they
            // would render stock wheels under the SA wheels. Any geometry that does
            // remain must resolve its shader id (a stale id nulls the shader and
            // crashes CodeWalker/the game — verified M5).
            Assert.True(summary.ChildGeometryCount == 0
                || summary.ChildMaxShaderId < summary.ShaderCount,
                $"child geometry {summary.ChildGeometryCount} with max shader id {summary.ChildMaxShaderId} >= shader count {summary.ShaderCount}");

            // The one wheel drawable (wheel_lf) carries the SA wheel, so all four wheels render.
            Assert.True(summary.ChildGeometryCount > 0, "the wheel drawable has no geometry");
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, true);
            }
        }
    }

    [Fact]
    public void WrittenVehicle_SurvivesTheEnhancedConversion()
    {
        if (!SamplesAvailable)
        {
            return;
        }

        var outDir = Path.Combine(Path.GetTempPath(), "vf-m5-enhanced-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new Report();
            var service = new SaToLegacyConversionService();
            var result = service.Convert(BansheeDff, outDir, SultanYft, "car-2door", null, report);

            var enhancedDir = Path.Combine(outDir, "enh");
            var conversion = new EnhancedConversionService();
            var enhanced = conversion.Convert(result.YftPath, enhancedDir, report);

            Assert.Equal(0, enhanced.Comparison.FailCount);
            Assert.True(enhanced.Comparison.PassCount > 20);

            // The Enhanced output keeps the skinned data as well.
            var geometries = YftGeometryChecks.ReadGeometries(enhanced.YftPath, report);
            Assert.NotEmpty(geometries);
            Assert.All(geometries, g => Assert.True(g.BonePaletteCount > 0));
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, true);
            }
        }
    }

    /// <summary>
    /// The wheel child must draw with the vehicle_tire shader, for every wheel part
    /// (tyre, rim, hub).
    /// </summary>
    /// <remarks>
    /// The bug: the wheel parts kept their material role (vehicle_mesh /
    /// vehicle_interior2), and the game does not draw wheel geometry on any shader
    /// but vehicle_tire — so the rims and hubs were invisible in-game even though
    /// the geometry, the bounds and the textures were all correct (M5 game test
    /// 2026-12-01). Verified against the stock sultan and ten reference mod cars:
    /// all of them use vehicle_tire for every wheel geometry.
    /// </remarks>
    [Fact]
    public void WrittenVehicle_DrawsTheWholeWheel_WithTheTyreShader()
    {
        if (!SamplesAvailable)
        {
            return;
        }

        var outDir = Path.Combine(Path.GetTempPath(), "vf-m5-wheelshader-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new Report();
            var result = new SaToLegacyConversionService().Convert(BansheeDff, outDir, SultanYft, "car-2door", null, report);

            var wheelShaders = YftGeometryChecks.ReadWheelShaderNames(result.YftPath, report);
            Assert.NotEmpty(wheelShaders);
            Assert.All(wheelShaders, name =>
                Assert.Equal("vehicle_tire", name));

            // The same must hold after the Enhanced conversion: the Gen9 converter
            // keeps the shader names, so the wheel keeps drawing through vehicle_tire.
            var enhancedDir = Path.Combine(outDir, "enh");
            var enhanced = new EnhancedConversionService().Convert(result.YftPath, enhancedDir, report);
            var enhancedWheelShaders = YftGeometryChecks.ReadWheelShaderNames(enhanced.YftPath, report);
            Assert.NotEmpty(enhancedWheelShaders);
            Assert.All(enhancedWheelShaders, name =>
                Assert.Equal("vehicle_tire", name));
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, true);
            }
        }
    }
}
