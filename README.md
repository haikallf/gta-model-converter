# VehicleForge (working name: gta-asset-converter)

GTA vehicle asset converter: San Andreas → GTA V (Legacy and Enhanced), with a
glTF preview pipeline. Personal-use tooling; see `markdowns/LICENSING.md`.

## Quick start

Requirements: .NET 8 SDK (Windows), Node.js 20+ (only to build the web layer).

```powershell
dotnet build VehicleForge.sln
dotnet test VehicleForge.sln
```

## Preview app (VehicleForge.App)

The desktop app is a thin WPF host around a WebView2 viewer (all UI is web).

```powershell
# 1. Build the web layer (TypeScript + Vite + three.js)
cd web
npm install
npm run build          # writes web\app\dist

# 2. Build and run the app (the web assets are copied into the output folder)
cd ..
dotnet build VehicleForge.sln
dotnet run --project src\VehicleForge.App\VehicleForge.App.csproj -- [--open <model.dff>]
```

- Requires the **WebView2 runtime** (preinstalled on Windows 11).
- Settings live in `%APPDATA%\VehicleForge\settings.json`; the first run shows a
  wizard for the game folders and the CodeWalker copy.
- `VehicleForge.App --open <file.dff>` opens a model straight away; dropping a
  `.dff` onto the window does the same.

Web layer layout:

```
web\app\       the UI shell, design system and pages (Vite app)
web\viewer\    the three.js viewer (library, unit-tested with vitest)
```

Tests:

```powershell
cd web\viewer && npm test      # scene-graph unit tests
cd web\app    && npm test      # colour contrast tests (WCAG AA)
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
src\VehicleForge.App\        WPF + WebView2 host for the preview UI
tests\VehicleForge.Tests\    unit + reader + golden tests, synthetic fixtures
web\app\                     web UI (design system, viewer page, settings)
web\viewer\                  three.js viewer library
markdowns\                   planning docs (not part of the build)
```

Planning docs and roadmap: `markdowns/`.
