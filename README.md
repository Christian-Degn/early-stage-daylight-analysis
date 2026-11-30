# Early Stage Daylight

Revit 2025+ add-in (code name QuickDaylight) for fast, early-stage daylight analysis (sDA, 300 lux / 50% of hours) using Radiance.

> **Indledende dagslysanalyse – ikke dokumentation.** This tool is for early design checks. It does not replace the verified calculation.

- Brief: [docs/BRIEF.md](docs/BRIEF.md)
- Decisions: [docs/DECISIONS.md](docs/DECISIONS.md)
- Validation: [docs/VALIDATION.md](docs/VALIDATION.md)
- Plan for the one-window UI and ARK design mode: [docs/PLAN-UI.md](docs/PLAN-UI.md)
- Instructions for coding agents (Codex, Claude Code): [AGENTS.md](AGENTS.md)

## Build

Needs the .NET 8 SDK.

```powershell
dotnet build QuickDaylight.sln
dotnet test QuickDaylight.sln
```

Radiance and Accelerad are not in git. Download Radiance (pinned 6.0.3) into `bin/radiance` first:

```powershell
./tools/fetch-binaries.ps1
```

Radiance tests are skipped when the binaries are missing.

## Test in Revit

Close Revit, then build the add-in in Debug. It deploys itself (with the Worker and Radiance) to `%APPDATA%\Autodesk\Revit\Addins\<year>\`:

```powershell
dotnet build src/QuickDaylight.Revit -c Debug
```

```powershell
dotnet build src/QuickDaylight.Revit -c "Debug R26"
```

The first is Revit 2025, the second Revit 2026. Start Revit and open the **Dagslys** tab. **About** checks that everything is in place.

To remove it, delete `QuickDaylight.addin` and the `QuickDaylight` folder from that Addins folder.

## Run the shoebox

```powershell
dotnet run --project src/QuickDaylight.Worker -c Release -- --job tests/validation/shoebox.json
dotnet run --project src/QuickDaylight.Worker -c Release -- --job tests/validation/shoebox.json --preset Verify
```

Progress and the result are printed as JSON lines. Each run writes a folder under `%LOCALAPPDATA%\QuickDaylight\runs\` with the scene, `job.json` and `results.json` (sDA, category and DA per sensor point).

## Layout

| Folder | Contents |
|---|---|
| `src/QuickDaylight.Core` | Geometry, simplifier, materials, EPW, hours, sDA, categories (no Revit references) |
| `src/QuickDaylight.Radiance` | Scene writer, Radiance wrappers, `IRayEngine`, CPU and Accelerad backends |
| `src/QuickDaylight.Worker` | Out-of-process runner |
| `src/QuickDaylight.Revit` | Revit 2025/2026 add-in: the Dagslys window (3D preview, plan, runs, results, documentation), extraction, Spaces, writing results |
| `tests/` | Unit tests and validation definitions |
| `tools/` | `fetch-binaries.ps1` (Radiance), `UiPreview` (render the window look to PNG without Revit) |
| `resources/` | Shared parameter file, tag family, default JSON |
