#if RAGE_SUPPORT
using VehicleForge.Core;
using VehicleForge.Core.Prerequisites;

namespace VehicleForge.Formats.Rage;

/// <summary>
/// Bridges the Rage wrapper into the Doctor's P1 check without Core referencing
/// CodeWalker: registers the real load+self-test. Entry points call
/// <see cref="Register"/> once at startup.
/// </summary>
public static class DoctorBridge
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        PrerequisiteChecks.CodeWalkerSelfTest = path =>
        {
            // Resolve exactly the way the readers will, so the check is truthful.
            var settings = new Settings { CodeWalkerPath = path };
            return CodeWalkerRuntime.TryLoad(settings);
        };
    }
}
#endif
