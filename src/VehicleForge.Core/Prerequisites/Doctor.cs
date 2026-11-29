namespace VehicleForge.Core.Prerequisites;

/// <summary>Result level of a prerequisite check.</summary>
public enum Level
{
    Ok,
    Warning,
    Blocked,
}

/// <summary>A single check result: level, stable code, plain message, fix hint.</summary>
public sealed record CheckResult(Level Level, string Code, string Message, string? FixHint = null,
    IReadOnlyDictionary<string, string>? Details = null);

/// <summary>The job being requested, so only relevant checks run.</summary>
public sealed record JobContext(string JobType)
{
    public const string Inspect = "inspect";
    public const string Preview = "preview";
    public const string Convert = "convert";
    public const string All = "all";
}

/// <summary>A single prerequisite check, e.g. "P6 output folder".</summary>
public interface IPrerequisiteCheck
{
    string Id { get; }

    /// <summary>Which job types need this check; empty = all.</summary>
    IReadOnlyCollection<string> JobTypes { get; }

    CheckResult Run(Settings settings, JobContext job);
}

/// <summary>Runs the relevant checks for a job and reports OK/Warning/Blocked.</summary>
public sealed class Doctor
{
    private readonly IReadOnlyList<IPrerequisiteCheck> _checks;

    public Doctor(IEnumerable<IPrerequisiteCheck> checks) => _checks = checks.ToArray();

    /// <summary>All registered checks, for `doctor` without a job.</summary>
    public IReadOnlyList<IPrerequisiteCheck> Checks => _checks;

    public IReadOnlyList<CheckResult> RunFor(JobContext job) =>
        _checks
            .Where(c => c.JobTypes.Count == 0 || c.JobTypes.Contains(job.JobType, StringComparer.OrdinalIgnoreCase))
            .Select(c => SafeRun(c, settings: Settings.Load(), job))
            .ToList();

    public IReadOnlyList<CheckResult> RunFor(Settings settings, JobContext job) =>
        _checks
            .Where(c => c.JobTypes.Count == 0 || c.JobTypes.Contains(job.JobType, StringComparer.OrdinalIgnoreCase))
            .Select(c => SafeRun(c, settings, job))
            .ToList();

    private static CheckResult SafeRun(IPrerequisiteCheck check, Settings settings, JobContext job)
    {
        try
        {
            return check.Run(settings, job);
        }
        catch (Exception ex)
        {
            return new CheckResult(Level.Warning, $"PRE-{check.Id}-ERROR",
                $"Check {check.Id} failed unexpectedly: {ex.Message}",
                "Verify the path manually; this may be a permissions or drive issue.");
        }
    }
}
