# Quick Daylight

Revit 2025+ add-in for fast, early-stage daylight analysis (sDA, 300 lux / 50% of hours) using Radiance.

> **Indledende dagslysanalyse – ikke dokumentation.** This tool is for early design checks. It does not replace the verified calculation.

- Brief: [docs/BRIEF.md](docs/BRIEF.md)
- Decisions: [docs/DECISIONS.md](docs/DECISIONS.md)
- Validation: [docs/VALIDATION.md](docs/VALIDATION.md)

## Build

Needs the .NET 8 SDK.

```powershell
dotnet build QuickDaylight.sln
dotnet test QuickDaylight.sln
```

Radiance and Accelerad are not in git. `tools/fetch-binaries.ps1` downloads them into `bin/` (from phase 1). Radiance tests are skipped when the binaries are missing.

## Layout

| Folder | Contents |
|---|---|
| `src/QuickDaylight.Core` | Geometry, simplifier, materials, EPW, hours, sDA, categories (no Revit references) |
| `src/QuickDaylight.Radiance` | Scene writer, Radiance wrappers, `IRayEngine`, CPU and Accelerad backends |
| `src/QuickDaylight.Worker` | Out-of-process runner |
| `src/QuickDaylight.Revit` | Revit add-in (phase 2) |
| `src/QuickDaylight.Preview` | WebView2 + three.js preview (phase 4) |
| `tests/` | Unit tests and validation definitions |
| `resources/` | Shared parameter file, tag family, default JSON |
