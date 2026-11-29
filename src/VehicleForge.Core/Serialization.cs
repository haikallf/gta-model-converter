using System.Text;
using System.Text.Json;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core;

public static class ReportFormat
{
    public static string ToJson(Report report)
    {
        var entries = report.Entries.Select(e => new
        {
            code = e.Code,
            severity = e.Severity.ToString().ToLowerInvariant(),
            message = e.Message,
            context = e.Context,
            timestamp = e.Timestamp,
        });
        return JsonSerializer.Serialize(new
        {
            errorCount = report.ErrorCount,
            warningCount = report.WarningCount,
            entries,
        }, Json.Options);
    }

    public static string ToMarkdown(Report report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Conversion report");
        sb.AppendLine();
        sb.AppendLine($"- Errors: {report.ErrorCount}");
        sb.AppendLine($"- Warnings: {report.WarningCount}");
        sb.AppendLine();
        if (report.Entries.Count == 0)
        {
            sb.AppendLine("_No entries._");
            return sb.ToString();
        }

        sb.AppendLine("| Severity | Code | Context | Message |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var e in report.Entries)
        {
            var sev = e.Severity switch
            {
                Severity.Error => "ERROR",
                Severity.Warning => "WARNING",
                _ => "info",
            };
            var context = e.Context is null ? string.Empty : EscapeCell(e.Context);
            sb.AppendLine($"| {sev} | `{e.Code}` | {context} | {EscapeCell(e.Message)} |");
        }

        return sb.ToString();
    }

    private static string EscapeCell(string text) =>
        text.Replace("|", "\\|").ReplaceLineEndings(" ");
}

public static class IrJson
{
    public static string Dump(Vehicle vehicle, bool includePixels = false)
    {
        var payload = new
        {
            vehicle.Name,
            kind = vehicle.Kind.ToString(),
            source = vehicle.Source,
            skeleton = vehicle.Skeleton.Select(b => new
            {
                b.Name,
                b.ParentIndex,
                tag = b.SemanticTag.ToString(),
                local = MatrixToArray(b.LocalTransform),
            }),
            parts = vehicle.Parts.Select(p => new
            {
                p.Name,
                tag = p.SemanticTag.ToString(),
                boneIndex = p.BoneIndex,
                state = p.State.ToString(),
                meshes = p.Meshes.Select(m => new
                {
                    m.Name,
                    vertexCount = m.Positions.Count,
                    indexCount = m.Indices.Count,
                    materialIndex = m.MaterialIndex,
                    lodLevel = m.LodLevel,
                }),
            }),
            materials = vehicle.Materials.Select((m, i) => new
            {
                index = i,
                m.Name,
                role = m.Role.ToString(),
                baseColor = new[] { m.BaseColor.X, m.BaseColor.Y, m.BaseColor.Z, m.BaseColor.W },
                flags = m.Flags.ToString(),
                paintChannel = m.PaintChannel.ToString(),
                textures = m.Textures,
                source = m.Source,
            }),
            textures = vehicle.Textures.Select(t => new
            {
                t.Name,
                t.Width,
                t.Height,
                format = t.Format.ToString(),
                pixels = includePixels ? Convert.ToHexString(t.Pixels) : null,
            }),
            collision = vehicle.Collision is null ? null : new
            {
                boxes = vehicle.Collision.Boxes.Count,
                spheres = vehicle.Collision.Spheres.Count,
                meshes = vehicle.Collision.Meshes.Count,
            },
            lights = vehicle.Lights.Select(l => new
            {
                l.Name,
                tag = l.Role.ToString(),
                position = new[] { l.Position.X, l.Position.Y, l.Position.Z },
            }),
            extras = vehicle.Extras,
        };
        return JsonSerializer.Serialize(payload, Json.Options);
    }

    private static float[] MatrixToArray(System.Numerics.Matrix4x4 m) =>
    [
        m.M11, m.M12, m.M13, m.M14,
        m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34,
        m.M41, m.M42, m.M43, m.M44,
    ];
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
}
