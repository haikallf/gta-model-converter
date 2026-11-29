# VehicleForge (working name: gta-asset-converter)

GTA vehicle asset converter: San Andreas → GTA V (Legacy and Enhanced), with a
glTF preview pipeline. Personal-use tooling; see `markdowns/LICENSING.md`.

## Quick start

Requirements: .NET 8 SDK (Windows).

```powershell
dotnet build VehicleForge.sln
dotnet test VehicleForge.sln
```

## CLI

```powershell
# Inspect an SA vehicle model (frame hierarchy, parts, materials)
dotnet run --project src\VehicleForge.Cli\VehicleForge.Cli.csproj -- inspect <model.dff>

# Export a glTF preview (.glb); textures come from the sibling .txd
dotnet run --project src\VehicleForge.Cli\VehicleForge.Cli.csproj -- preview <model.dff> --out <out.glb>

# Prerequisite checks (game folders, output folder, .NET, disk space)
dotnet run --project src\VehicleForge.Cli\VehicleForge.Cli.csproj -- doctor [--json]

# Settings (stored in %APPDATA%\VehicleForge\settings.json)
dotnet run --project src\VehicleForge.Cli\VehicleForge.Cli.csproj -- config show
dotnet run --project src\VehicleForge.Cli\VehicleForge.Cli.csproj -- config set output <path>
```

Exit codes: 0 success, 1 fatal error, 2 completed with report errors.

## Layout

```
src\VehicleForge.Core\       IR, report, validation, settings, Doctor
src\VehicleForge.Formats.Rw\ SA DFF/TXD/COL readers (RenderWare)
src\VehicleForge.Preview\    glTF (.glb) exporter
src\VehicleForge.Cli\        command line (vehicleforge)
tests\VehicleForge.Tests\    unit + reader + golden tests, synthetic fixtures
markdowns\                   planning docs (not part of the build)
```

Planning docs and roadmap: `markdowns/`.
