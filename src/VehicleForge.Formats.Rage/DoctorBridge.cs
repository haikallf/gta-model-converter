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
            // Load through the normal resolution (the app-local copy first, then the
            // configured folder): that is the build the app will actually use.
            // P1 already verified that the configured folder holds the DLL.
            return CodeWalkerRuntime.TryLoad();
        };
        PrerequisiteChecks.Gen9SupportCheck = () =>
        {
            var error = CodeWalkerRuntime.TryLoad();
            return error is null ? CodeWalkerRuntime.IsGen9Available : null;
        };
        PrerequisiteChecks.LoadedBuildInfo = () => CodeWalkerRuntime.Location;
    }
}
#endif
