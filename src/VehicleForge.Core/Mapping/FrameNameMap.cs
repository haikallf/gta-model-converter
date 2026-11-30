using VehicleForge.Core.Ir;

namespace VehicleForge.Core.Mapping;

/// <summary>
/// Maps SA frame names to IR semantic tags. Initial draft from 03-format-reference;
/// to be extended by a JSON table in data/mappings (M5).
/// </summary>
public static class FrameNameMap
{
    private static readonly Dictionary<string, SemanticTag> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chassis"] = SemanticTag.Chassis,
        ["chassis_vlo"] = SemanticTag.Chassis,
        ["chassis_dummy"] = SemanticTag.Chassis,
        ["chassis_lod"] = SemanticTag.Chassis,
        ["wheel_lf_dummy"] = SemanticTag.WheelFrontLeft,
        ["wheel_rf_dummy"] = SemanticTag.WheelFrontRight,
        ["wheel_lb_dummy"] = SemanticTag.WheelRearLeft,
        ["wheel_rb_dummy"] = SemanticTag.WheelRearRight,
        ["wheel_lm_dummy"] = SemanticTag.WheelRearLeft,
        ["wheel_rm_dummy"] = SemanticTag.WheelRearRight,
        ["wheel_lf"] = SemanticTag.WheelFrontLeft,
        ["wheel_rf"] = SemanticTag.WheelFrontRight,
        ["wheel_lb"] = SemanticTag.WheelRearLeft,
        ["wheel_rb"] = SemanticTag.WheelRearRight,
        ["wheel"] = SemanticTag.Wheel,
        ["door_lf_dummy"] = SemanticTag.DoorFrontLeft,
        ["door_rf_dummy"] = SemanticTag.DoorFrontRight,
        ["door_lr_dummy"] = SemanticTag.DoorRearLeft,
        ["door_rr_dummy"] = SemanticTag.DoorRearRight,
        ["door_lf"] = SemanticTag.DoorFrontLeft,
        ["door_rf"] = SemanticTag.DoorFrontRight,
        ["door_lr"] = SemanticTag.DoorRearLeft,
        ["door_rr"] = SemanticTag.DoorRearRight,
        ["bonnet_dummy"] = SemanticTag.Bonnet,
        ["bonnet"] = SemanticTag.Bonnet,
        ["boot_dummy"] = SemanticTag.Boot,
        ["boot"] = SemanticTag.Boot,
        ["bump_front_dummy"] = SemanticTag.BumperFront,
        ["bump_rear_dummy"] = SemanticTag.BumperRear,
        ["bump_front"] = SemanticTag.BumperFront,
        ["bump_rear"] = SemanticTag.BumperRear,
        ["wing_lf_dummy"] = SemanticTag.WingLeft,
        ["wing_rf_dummy"] = SemanticTag.WingRight,
        ["wing_lf"] = SemanticTag.WingLeft,
        ["wing_rf"] = SemanticTag.WingRight,
        ["windscreen_dummy"] = SemanticTag.Windscreen,
        ["windscreen"] = SemanticTag.Windscreen,
        ["windshield_dummy"] = SemanticTag.Windscreen,
        ["exhaust_ok"] = SemanticTag.Exhaust,
        ["exhaust"] = SemanticTag.Exhaust,
        ["exhaust_dam"] = SemanticTag.Exhaust,
        ["ps_ok"] = SemanticTag.SeatPassenger,
        ["ps_dam"] = SemanticTag.SeatPassenger,
        ["headlights"] = SemanticTag.HeadlightLeft, // split L/R by X sign later
        ["headlights2"] = SemanticTag.HeadlightRight,
        ["taillights"] = SemanticTag.TaillightLeft,
        ["taillights2"] = SemanticTag.TaillightRight,
        ["steering_wheel"] = SemanticTag.SteeringWheel,
        ["steeringwheel"] = SemanticTag.SteeringWheel,
        ["misc_a"] = SemanticTag.Misc,
        ["misc_b"] = SemanticTag.Misc,
        ["misc_c"] = SemanticTag.Misc,
    };

    /// <summary>Returns the tag for a frame name, or None when unknown.</summary>
    public static SemanticTag Lookup(string frameName) =>
        Map.GetValueOrDefault(frameName.Trim(), SemanticTag.None);

    /// <summary>Returns the part state (intact/damaged) from the _ok/_dam suffix.</summary>
    public static PartState StateOf(string frameName)
    {
        var name = frameName.Trim();
        return name.EndsWith("_dam", StringComparison.OrdinalIgnoreCase)
            ? PartState.Damaged
            : PartState.Intact;
    }

    /// <summary>True when the frame is a low-detail variant (suffix _vlo).</summary>
    public static bool IsLowDetail(string frameName) =>
        frameName.Trim().EndsWith("_vlo", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The part name shared by the variants of one part. SA names the intact part
    /// "&lt;base&gt;_dummy" or "&lt;base&gt;_ok" and the damaged one "&lt;base&gt;_dam";
    /// stripping the suffix lets the preview pair them.
    /// </summary>
    public static string VariantBaseName(string frameName)
    {
        var name = frameName.Trim();
        foreach (var suffix in new[] { "_dummy", "_ok", "_dam", "_vlo" })
        {
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return name[..^suffix.Length];
            }
        }

        return name;
    }
}
