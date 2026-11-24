# Decisions

Decisions not covered by `docs/BRIEF.md`, newest first. Each entry: date, decision, reason.

## 2026-11-24: Phase 0 setup

- **Repository name:** `Christian-Degn/early-stage-daylight-analysis` (private), not `QuickDaylight` as suggested in the brief. The repository already existed. Projects and namespaces still use `QuickDaylight`.
- **SDK:** `global.json` pins .NET SDK 8.0.400 with `rollForward: latestFeature`, matching the .NET 8 target that Revit 2025 needs.
- **Solution format:** classic `QuickDaylight.sln`, because the .NET 8 SDK cannot read `.slnx`.
- **Revit and Preview projects:** not in the solution yet. They are added in phase 2 (Revit) and phase 4 (Preview), once the Revit API references and WebView2 setup are in place, so CI stays green until then.
- **Test framework:** xUnit. Radiance tests use `[RadianceFact]`, which skips the test when the Radiance binaries are missing (as on CI).
- **Shared build settings:** `Directory.Build.props` sets net8.0, nullable and warnings as errors for all projects.
