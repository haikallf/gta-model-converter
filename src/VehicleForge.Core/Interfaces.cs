using VehicleForge.Core.Ir;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core;

public sealed record ReadOptions
{
    public bool Verbose { get; init; }
}

/// <summary>Reads a vehicle model file into the neutral IR.</summary>
public interface IVehicleReader
{
    bool CanRead(string path);

    Vehicle Read(string path, ReadOptions options, Report report);
}

public sealed record WriteOptions
{
    public string OutputDirectory { get; init; } = ".";

    public bool Verbose { get; init; }
}

public sealed record WriteResult(string OutputPath);

/// <summary>Writes IR to a game format. Implemented from M3 onwards.</summary>
public interface IVehicleWriter
{
    bool CanWrite(Vehicle vehicle);

    WriteResult Write(Vehicle vehicle, string outputDirectory, WriteOptions options, Report report);
}

public sealed record TransformContext
{
    public required Settings Settings { get; init; }

    /// <summary>The output model name (M8 liveries): livery textures are named
    /// after it so the game resolves them; null = use the vehicle's own name.</summary>
    public string? OutputName { get; init; }
}

/// <summary>An ordered, individually testable conversion step: IR in, IR out.</summary>
public interface ITransformStep
{
    string Name { get; }

    Vehicle Apply(Vehicle vehicle, TransformContext context, Report report);
}
