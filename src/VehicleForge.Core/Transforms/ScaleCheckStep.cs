using System.Numerics;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Transforms;

/// <summary>
/// Task 7: scale/orientation checks against the target class. A V car is roughly
/// 2 m wide, 4-6 m long, 1.3-2 m tall; anything far outside that range is reported
/// (the source may be scaled oddly or be a non-car model).
/// </summary>
public sealed class ScaleCheckStep : ITransformStep
{
    public string Name => "ScaleCheck";

    private readonly VehicleProfile _profile;

    public ScaleCheckStep(VehicleProfile profile)
    {
        _profile = profile;
    }

    public Vehicle Apply(Vehicle vehicle, TransformContext context, Report report)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var part in vehicle.Parts)
        {
            foreach (var mesh in part.Meshes)
            {
                foreach (var p in mesh.Positions)
                {
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
        }

        if (min.X > max.X)
        {
            report.Warn("VF-SCL-300", "No geometry at all; scale check skipped.");
            return vehicle;
        }

        var size = max - min;
        void Check(float value, float low, float high, string axis) =>
            report.Warn("VF-SCL-301",
                $"Suspicious {axis} dimension {value:F2} m (expected {low}-{high} m for a {_profile.Kind}).",
                vehicle.Name);

        if (size.X is < 1.2f or > 3.0f) Check(size.X, 1.2f, 3.0f, "width");
        if (size.Y is < 3.0f or > 7.0f) Check(size.Y, 3.0f, 7.0f, "length");
        if (size.Z is < 1.0f or > 2.5f) Check(size.Z, 1.0f, 2.5f, "height");

        // Ground check: the wheels' lowest point should sit near z≈0 (V cars sit on the ground).
        if (min.Z < -0.4f || min.Z > 0.4f)
        {
            report.Warn("VF-SCL-302",
                $"Model sits {min.Z:F2} m off the ground plane (wheels should touch z≈0); consider translating the model.",
                vehicle.Name);
        }

        report.Info("VF-SCL-310",
            $"Dimensions {size.X:F2} × {size.Y:F2} × {size.Z:F2} m, bounds z {min.Z:F2}..{max.Z:F2}.");
        return vehicle;
    }
}
