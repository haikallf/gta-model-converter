using System.IO;
using System.Text.Json;
using VehicleForge.App;
using Xunit;

namespace VehicleForge.Tests.App;

public class EngineBridgeTests : IDisposable
{
    private static readonly JsonSerializerOptions CamelCaseJson = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly EngineBridge _bridge = new();
    private readonly string _settingsFile;
    private readonly string? _previousOverride;

    public EngineBridgeTests()
    {
        // Use the test override path so the user's real settings.json is never touched
        // and a running app instance cannot interfere.
        _previousOverride = VehicleForge.Core.Settings.OverrideFilePath;
        _settingsFile = Path.Combine(Path.GetTempPath(), $"vf-test-settings-{Guid.NewGuid():N}.json");
        VehicleForge.Core.Settings.OverrideFilePath = _settingsFile;
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        VehicleForge.Core.Settings.OverrideFilePath = _previousOverride;
        if (File.Exists(_settingsFile))
        {
            File.Delete(_settingsFile);
        }

        _bridge.ClearStagedModels();
    }

    [Fact]
    public void OpenFile_MissingFile_ReportsNotFound()
    {
        var result = _bridge.OpenFile(Path.Combine(Path.GetTempPath(), "vf-nope.dff"));
        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
        Assert.Contains("not found", result.Error);
    }

    [Fact]
    public void OpenFile_WrongExtension_GivesReadableError()
    {
        var path = Path.GetTempFileName();
        try
        {
            var result = _bridge.OpenFile(path);
            Assert.False(result.Ok);
            Assert.Contains("Unsupported file type", result.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void OpenFile_Txd_GuidesToDff()
    {
        var path = Path.ChangeExtension(Path.GetTempFileName(), ".txd");
        File.WriteAllText(path, "junk");
        try
        {
            var result = _bridge.OpenFile(path);
            Assert.False(result.Ok);
            Assert.Contains("texture dictionary", result.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void OpenFile_CorruptDff_ReportsErrorWithoutThrowing()
    {
        var path = Path.ChangeExtension(Path.GetTempFileName(), ".dff");
        File.WriteAllText(path, "definitely not a renderware file");
        try
        {
            var result = _bridge.OpenFile(path);
            Assert.False(result.Ok);
            Assert.NotNull(result.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void RunDoctor_ReturnsResultsWithCodes()
    {
        var results = _bridge.RunDoctor();
        Assert.NotEmpty(results);
        Assert.All(results, r => Assert.Matches(@"^PRE-P\d+-", r.Code));
    }

    [Fact]
    public void SaveSettings_PersistsAndClearsEmptyValues()
    {
        var s = _bridge.SaveSettings(new EngineBridge.SettingsPatch(SaPath: @"C:\some\path"));
        Assert.Equal(@"C:\some\path", s.SaPath);

        s = _bridge.SaveSettings(new EngineBridge.SettingsPatch(SaPath: "   "));
        Assert.Null(s.SaPath);
    }

    [Fact]
    public void DetectDefaults_NeverOverwritesExistingValues()
    {
        _bridge.SaveSettings(new EngineBridge.SettingsPatch(SaPath: @"C:\keep\me"));
        var s = _bridge.DetectDefaults();
        Assert.Equal(@"C:\keep\me", s.SaPath);
    }

    [Fact]
    public void SaveSettings_DeserializesCamelCasePatch()
    {
        // The web layer sends camelCase; the host must read it (regression: the
        // patch silently deserialized to null and nothing was saved).
        var json = """{"saPath":"E:\\Games\\GTA SA","outputPath":"D:\\out"}""";

        using var doc = JsonDocument.Parse(json);
        var patch = doc.RootElement.Deserialize<EngineBridge.SettingsPatch>(CamelCaseJson);

        Assert.NotNull(patch);
        var s = _bridge.SaveSettings(patch);
        Assert.Equal(@"E:\Games\GTA SA", s.SaPath);
        Assert.Equal(@"D:\out", s.OutputPath);
    }
}
