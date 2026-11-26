# Early Stage Daylight (code name QuickDaylight)

Revit 2025/2026 add-in (C#, .NET 8) for early-stage sDA analysis with Radiance, for INGENIØR'NE.
Read these first: `docs/BRIEF.md` (the brief), `docs/DECISIONS.md` (every decision, newest first), `docs/PLAN-UI.md` (agreed next design), `README.md` (build/run).

## Working rules (from the user)

- English for code and docs; fixed Danish terms stay Danish (Bolig, Arbejdsrum, Dagslys, the disclaimer "Indledende dagslysanalyse – ikke dokumentation").
- Record every decision not in the brief in `docs/DECISIONS.md` (date, decision, reason).
- At the start of a new phase give a short plan; the user prefers **few, large test rounds**: batch changes, deploy once, give one checklist.
- Claude cannot run Revit. Keep logic in Core/Radiance (unit tested); keep the Revit layer thin. Check Revit API names against `%USERPROFILE%\.nuget\packages\nice3point.revit.api.revitapi\2025.0.2\ref\net8.0\RevitAPI.xml` before using them.
- **After a test round the user just says "done".** Read yourself: run reports `%LOCALAPPDATA%\QuickDaylight\runs\<latest>\report.txt` and `results.json`, the Revit journal (`%LOCALAPPDATA%\Autodesk\Revit\Autodesk Revit 2026\Journals\journal.NNNN.txt`, newest; add-in errors show as "External event handler … failed" / "Managed exception"), and Diagnostics exports `%LOCALAPPDATA%\QuickDaylight\diagnostics\<latest>\` (`job.json` runs offline with the Worker).
- Commit and push to `main` after each batch (repo `Christian-Degn/early-stage-daylight-analysis`, private); CI must pass.
- Data rules: the bundled EPW is internal to the company. Never copy client models (.rvt) into the repo. Radiance/Accelerad binaries are fetched by `tools/fetch-binaries.ps1`, not committed.

## Build, test, deploy

- `dotnet build QuickDaylight.sln -c Release` and `dotnet test QuickDaylight.sln -c Release --no-build` (Core + Radiance tests; Radiance tests need `bin/radiance`).
- Revit add-in: `dotnet build src/QuickDaylight.Revit -c "Release R26"` must also compile.
- **Deploy** = Debug builds, which copy to `%APPDATA%\Autodesk\Revit\Addins\2025|2026\`: `dotnet build src/QuickDaylight.Revit -c Debug` and `-c "Debug R26"`. **Revit must be closed** (DLLs are locked); check with `Get-Process Revit`, then compare file hashes of the built and deployed `QuickDaylight.Revit.dll`.
- Worker offline: `dotnet src/QuickDaylight.Worker/bin/Release/net8.0/QuickDaylight.Worker.dll --job <job.json> --runs <folder> [--keep-scene]`.
- Shell gotcha: Python edit scripts in bash heredocs break on some quotes and `\n`; write the script with the file tool and run it, or use the Edit tool.

## Projects

- `src/QuickDaylight.Core` – geometry, sensor grid (rotated per Space), metrics, materials and override layers, simplifier (WindowBuilder, rules), zones (ZoneLocator), Space sync planner, heatmap regions, stored results, HTML report, xlsx writer, parameter schema.
- `src/QuickDaylight.Radiance` – scene writer, sky matrix (gendaymtx), rcontrib CPU engine, AnalysisRunner, RunStore (clean-up).
- `src/QuickDaylight.Worker` – out-of-process CLI, JSON-lines progress.
- `src/QuickDaylight.Revit` – ribbon "Dagslys": one **Dagslys** button opens `Ui/DaylightWindow` (tabs Model / Analysis / Results / Documentation; `PlanView` 2D plan, embedded `PreviewWindow`, `Theme` after the company design manual), plus About and a "Classic tools" pull-down with the earlier commands. `WorkerProcess` runs the Worker; `ModelWriter` writes results to the model; `LocalStore` maps a document to its result store.
- Test models: `S:\2026\2026213 Vejlsøvej 25 - Silkeborg Kommune\10_Tegninger\` – ARK `00_ARK\Revit\VEJ_K01_F2_ARK.rvt`, VENT `04_VENT\VEJ_K08_F2_VENT.rvt` (test on copies; not validation projects). True north is not set on this project.

## Status (2026-11-26)

- Phases 0–4 built and tested in Revit 2026 on the Vejlsøvej VENT copy (Spaces are the zones; the linked ARK model gives the geometry; results written to Space parameters; AVF heatmap; report export; preview with click-to-edit).
- Tested 2026-11-26: face fix verified (0 invalid outlines), sDA change within Live noise, run clean-up works. Space boxes coloured whole with a magenta selection (tested OK).
- Tested OK 2026-11-26: PLAN-UI step 1 (local result store `%LOCALAPPDATA%\QuickDaylight\projects\<CreationGUID>\`, level scope and run name in the Run dialog, change column in the report).
- Tested OK 2026-11-26: PLAN-UI step 2, the Dagslys window, with the building context in the plan.
- **Built, not yet tested in Revit:** outdated results hidden via model fingerprints (DECISIONS 2026-11-26). The UI look can be checked offline by rendering `PlanView` + `Theme` to PNG with a small WPF harness (job.json + latest.json).
- **Next:** PLAN-UI step 3 (ARK design mode: Rooms, this model as geometry, nothing written), then calibrate the Documentation template on the reference projects (Viby Bakke, Real Bright II, 2025.396).
- Open items: ground reflectance 0.20 vs 0.10 (user to decide); heatmap band colours provisional; code signing certificate postponed; Accelerad/OptiX licence check before phase 5.
