using System.IO;
using VehicleForge.Core;
using VehicleForge.Core.Prerequisites;
using Xunit;

namespace VehicleForge.Tests.Prerequisites;

/// <summary>Minimal fake filesystem for Doctor tests.</summary>
public sealed class FakeFileSystem : PrerequisiteChecks.IFileSystem
{
    private readonly HashSet<string> _directories = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _writable = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _freeSpace = new(StringComparer.OrdinalIgnoreCase);

    public FakeFileSystem WithDirectory(string path)
    {
        _directories.Add(path);
        return this;
    }

    public FakeFileSystem WithFile(string path)
    {
        _files.Add(path);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) _directories.Add(dir);
        return this;
    }

    public FakeFileSystem Writable(string path)
    {
        _writable.Add(path);
        return this;
    }

    public FakeFileSystem WithFreeSpace(string path, long bytes)
    {
        _freeSpace[path] = bytes;
        return this;
    }

    public bool DirectoryExists(string path) => _directories.Contains(path);

    public bool FileExists(string path) => _files.Contains(path);

    public bool CanWrite(string directory) => _writable.Contains(directory);

    public long? FreeSpaceBytes(string path) => _freeSpace.TryGetValue(path, out var bytes) ? bytes : null;
}

public class DoctorTests
{
    private static Doctor CreateDoctor(FakeFileSystem fs, Settings settings)
    {
        var checks = new PrerequisiteChecks(fs);
        return new Doctor(checks.All());
    }

    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "vf-doctor-test", Guid.NewGuid().ToString("N"));

    [Fact]
    public void P6_OutputMissing_CanBeCreated()
    {
        var dir = TempDir();
        var fs = new FakeFileSystem().Writable(dir);
        var settings = new Settings { OutputPath = dir, InputPath = "C:\\in" };
        var results = CreateDoctor(fs, settings).RunFor(settings, new JobContext(JobContext.Preview));
        var p6 = results.Single(r => r.Code.StartsWith("PRE-P6"));
        Assert.Equal(Level.Ok, p6.Level);
    }

    [Fact]
    public void P6_OutputReadOnly_IsBlocked()
    {
        var dir = TempDir();
        var fs = new FakeFileSystem().WithDirectory(dir); // exists but not writable
        var settings = new Settings { OutputPath = dir };
        var results = CreateDoctor(fs, settings).RunFor(settings, new JobContext(JobContext.Preview));
        var p6 = results.Single(r => r.Code.StartsWith("PRE-P6"));
        Assert.Equal(Level.Blocked, p6.Level);
        Assert.Equal("PRE-P6-READONLY", p6.Code);
    }

    [Fact]
    public void P6_OutputSameAsInput_IsBlocked()
    {
        var dir = TempDir();
        var fs = new FakeFileSystem().WithDirectory(dir).Writable(dir);
        var settings = new Settings { OutputPath = dir, InputPath = dir };
        var results = CreateDoctor(fs, settings).RunFor(settings, new JobContext(JobContext.Preview));
        var p6 = results.Single(r => r.Code.StartsWith("PRE-P6"));
        Assert.Equal(Level.Blocked, p6.Level);
        Assert.Equal("PRE-P6-SAME-AS-INPUT", p6.Code);
    }

    [Fact]
    public void P5_InputMissing_IsWarning()
    {
        var fs = new FakeFileSystem();
        var settings = new Settings { InputPath = "C:\\definitely-not-there" };
        var results = CreateDoctor(fs, settings).RunFor(settings, new JobContext("batch"));
        var p5 = results.Single(r => r.Code.StartsWith("PRE-P5"));
        Assert.Equal(Level.Warning, p5.Level);
    }

    [Fact]
    public void P5_InputPresent_IsOk()
    {
        var dir = TempDir();
        var fs = new FakeFileSystem().WithDirectory(dir).Writable(dir);
        var settings = new Settings { InputPath = dir };
        var results = CreateDoctor(fs, settings).RunFor(settings, new JobContext("batch"));
        var p5 = results.Single(r => r.Code.StartsWith("PRE-P5"));
        Assert.Equal(Level.Ok, p5.Level);
    }

    [Fact]
    public void P7_DotNet8_IsOk()
    {
        // The test host runs on .NET 8, so this check passes.
        var fs = new FakeFileSystem();
        var results = CreateDoctor(fs, new Settings()).RunFor(new JobContext(JobContext.All));
        var p7 = results.Single(r => r.Code.StartsWith("PRE-P7"));
        Assert.Equal(Level.Ok, p7.Level);
    }

    [Fact]
    public void P10_LowDiskSpace_Warns()
    {
        var dir = TempDir();
        var fs = new FakeFileSystem().WithDirectory(dir).Writable(dir).WithFreeSpace(dir, 100 * 1024 * 1024);
        var settings = new Settings { OutputPath = dir };
        var results = CreateDoctor(fs, settings).RunFor(settings, new JobContext(JobContext.Convert));
        var p10 = results.Single(r => r.Code.StartsWith("PRE-P10"));
        Assert.Equal(Level.Warning, p10.Level);
        Assert.Equal("PRE-P10-LOW", p10.Code);
    }

    [Fact]
    public void P2_LegacyDetected_NotModReady()
    {
        var dir = TempDir();
        var fs = new FakeFileSystem()
            .WithDirectory(dir)
            .WithFile(Path.Combine(dir, "GTA5.exe"))
            .WithFile(Path.Combine(dir, "common.rpf"))
            .WithFile(Path.Combine(dir, "x64a.rpf"));
        var settings = new Settings { LegacyPath = dir };
        var results = CreateDoctor(fs, settings).RunFor(settings, new JobContext(JobContext.Convert));
        var p2 = results.Single(r => r.Code.StartsWith("PRE-P2"));
        Assert.Equal(Level.Warning, p2.Level);
        Assert.Equal("PRE-P2-NOT-MODREADY", p2.Code);
    }

    [Fact]
    public void P3_EnhancedDetected_IsOk()
    {
        var dir = TempDir();
        var fs = new FakeFileSystem()
            .WithDirectory(dir)
            .WithFile(Path.Combine(dir, "GTA5_Enhanced.exe"))
            .WithFile(Path.Combine(dir, "common.rpf"))
            .WithFile(Path.Combine(dir, "x64a.rpf"));
        var settings = new Settings { EnhancedPath = dir };
        var results = CreateDoctor(fs, settings).RunFor(settings, new JobContext(JobContext.Convert));
        var p3 = results.Single(r => r.Code.StartsWith("PRE-P3"));
        Assert.Equal(Level.Ok, p3.Level);
    }

    [Fact]
    public void P12_OnigiriLayout_IsOk()
    {
        var dir = TempDir();
        var fs = new FakeFileSystem()
            .WithDirectory(dir)
            .WithDirectory(Path.Combine(dir, "onigiri", "dlcpacks"))
            .WithFile(Path.Combine(dir, "NVE.asi"))
            .WithFile(Path.Combine(dir, "onigiri.asi"));
        var settings = new Settings { EnhancedPath = dir };
        var results = CreateDoctor(fs, settings).RunFor(settings, new JobContext("install"));
        var p12 = results.Single(r => r.Code.StartsWith("PRE-P12"));
        Assert.Equal(Level.Ok, p12.Level);
    }

    [Fact]
    public void Doctor_RunsOnlyJobRelevantChecks()
    {
        var fs = new FakeFileSystem();
        var results = CreateDoctor(fs, new Settings()).RunFor(new JobContext(JobContext.Preview));
        // Preview does not need P5 (input folder, jobs: batch/convert).
        Assert.DoesNotContain(results, r => r.Code.StartsWith("PRE-P5"));
    }
}
