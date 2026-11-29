namespace VehicleForge.Core.Reporting;

public enum Severity
{
    Info,
    Warning,
    Error,
}

/// <summary>A single report entry. Codes are stable, format: VF-<AREA>-<NNN>.</summary>
/// <param name="Code">Stable report code, e.g. VF-DFF-001.</param>
/// <param name="Severity">Info, Warning or Error.</param>
/// <param name="Message">Human-readable message.</param>
/// <param name="Context">Optional subject (part, material, chunk) the message refers to.</param>
public sealed record ReportEntry(string Code, Severity Severity, string Message, string? Context = null)
{
    public DateTimeOffset Timestamp { get; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Collects info/warning/error entries across a run; serialized to JSON and Markdown.
/// Not thread-safe; pipeline steps run sequentially.
/// </summary>
public sealed class Report
{
    private readonly List<ReportEntry> _entries = [];

    public IReadOnlyList<ReportEntry> Entries => _entries;

    public bool HasErrors => _entries.Any(e => e.Severity == Severity.Error);

    public int ErrorCount => _entries.Count(e => e.Severity == Severity.Error);

    public int WarningCount => _entries.Count(e => e.Severity == Severity.Warning);

    public void Info(string code, string message, string? context = null) =>
        _entries.Add(new ReportEntry(code, Severity.Info, message, context));

    public void Warn(string code, string message, string? context = null) =>
        _entries.Add(new ReportEntry(code, Severity.Warning, message, context));

    public void Error(string code, string message, string? context = null) =>
        _entries.Add(new ReportEntry(code, Severity.Error, message, context));

    /// <summary>Appends another report's entries (used to merge sub-report results).</summary>
    public void Merge(Report other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _entries.AddRange(other.Entries);
    }
}
