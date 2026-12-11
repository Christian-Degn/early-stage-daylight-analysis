# Early Stage Daylight (code name QuickDaylight) – instructions for coding agents

Revit 2025/2026 add-in (C#, .NET 8) for early-stage daylight analysis (sDA, 300 lux / 50 % of hours) with Radiance,
for the engineering firm INGENIØR'NE. This file is read by OpenAI Codex (`AGENTS.md`) and by Claude Code (through
`CLAUDE.md`). It is the single source for working rules, build steps and status: keep it up to date.

Read these first:

- `docs/BRIEF.md` – the original brief. It was written for Claude Code; read "you" as the coding agent.
- `docs/DECISIONS.md` – every decision not in the brief, **newest first**. The newest entries describe the current design.
- `docs/PLAN-UI.md` – the agreed UI plan (steps 1–2 are tested, step 3 has a partial Revit check).
- `docs/VALIDATION.md`, `README.md` – validation approach, build and run.

## Working rules (from the user)

- English for code, comments and docs. Fixed Danish terms stay Danish: *Bolig*, *Arbejdsrum* and *Dagslys*.
  Label results produced with the standard Documentation settings **"Dagslysanalyse – dokumentation"**.
  Keep **"Indledende dagslysanalyse – ikke dokumentation"** for Early stage and modified settings. Identify
  the use per result when an export includes both.
- Record every decision that is not in the brief in `docs/DECISIONS.md` (date, decision, reason), newest first.
- At the start of a new phase or larger task, give the user a short plan first.
- The user prefers **few, large test rounds**: batch changes, deploy once, give **one checklist** of what to test in
  Revit and what to expect.
- **Keep the add-in fast and responsive.** For each feature, consider its effect on opening the add-in and loading
  the model, normal interaction, and analysis runtime. Measure the affected paths against the previous build on a
  representative model when practical. Use offline builds and run timings where available, and distinguish them
  from measurements inside Revit. Flag meaningful slowdowns and discuss faster designs before shipping them.
- **The agent cannot run Revit.** Put logic in `QuickDaylight.Core` / `QuickDaylight.Radiance` and unit test it; keep
  the Revit layer thin. Check Revit API names against the reference XML before using them:
  `%USERPROFILE%\.nuget\packages\nice3point.revit.api.revitapi\2025.0.2\ref\net8.0\RevitAPI.xml`
  (the add-in compiles against the **oldest** release of each year, 2025.0.2 and 2026.0.4, so newer API is not available).
- **After a test round the user just says "done".** Then read the results yourself (only possible on the user's PC,
  see "Environments"):
  - run reports: `%LOCALAPPDATA%\QuickDaylight\runs\<newest>\report.txt` and `results.json`;
  - the local result store: `%LOCALAPPDATA%\QuickDaylight\projects\<model key>` (`latest.json`, `runs\*.json`, `analysis.json`, `window.json`);
  - the newest Revit journal: `%LOCALAPPDATA%\Autodesk\Revit\Autodesk Revit 2026\Journals\journal.NNNN.txt`
    (add-in errors show as "External event handler … failed" or "Managed exception"; "Assembly version conflict" and
    "Invalid long description format" lines come from other add-ins / version skew and are harmless);
  - Diagnostics exports: `%LOCALAPPDATA%\QuickDaylight\diagnostics\<newest>` (`job.json` runs offline with the Worker).
- Commit and push to `main` after each batch (GitHub repo `Christian-Degn/early-stage-daylight-analysis`, private).
  CI (`.github/workflows/build.yml`, Windows) must pass.
- **Data rules:** the bundled weather file `resources/weather/DRY_2001-2010.epw` and the logo
  `resources/INGENIOERNE-logo-negativ.svg` are internal to the company – never copy them anywhere outside the repo.
  Never copy client models (`.rvt`) or their exported data (`job.json`, results) into the repo. Radiance and the optional separate Accelerad runtime are prepared by `tools/fetch-binaries.ps1`, never committed.

## Environments

| | User's Windows PC (Codex CLI / IDE, Claude Code) | Cloud sandbox (Linux, e.g. Codex cloud) |
|---|---|---|
| Build Core, Radiance, Worker, tests | yes | yes (.NET 8 SDK) |
| Compile the Revit add-in (WPF, `net8.0-windows`) | yes | should work with `-p:EnableWindowsTargeting=true` (not yet tried) |
| Radiance integration tests | yes, after `./tools/fetch-binaries.ps1` | skipped (Windows binaries) |
| Deploy to Revit, read run reports / journal / store | yes | **no** – no Revit, no `%LOCALAPPDATA%`, no `S:` drive |
| UI preview render (`tools/UiPreview`) | yes | no (WPF needs Windows) |

In a cloud sandbox: build, unit test and push; leave deploy and the test checklist for the user's PC.

## Build, test, deploy

```powershell
./tools/fetch-binaries.ps1                       # once: Radiance 6.0.3 into bin/radiance (pinned, SHA256-checked)
dotnet build QuickDaylight.sln -c Release
dotnet test QuickDaylight.sln -c Release --no-build
dotnet build src/QuickDaylight.Revit -c "Release R26"   # the 2026 add-in must also compile
```

- Warnings are errors (`Directory.Build.props`), nullable is on.
- **Deploy** = the Debug builds, which copy themselves (with the Worker and Radiance) to
  `%APPDATA%\Autodesk\Revit\Addins\2025|2026\QuickDaylight`:
  `dotnet build src/QuickDaylight.Revit -c Debug` and `-c "Debug R26"`.
  **Revit must be closed** (it locks the DLLs): check `Get-Process Revit` (a closing Revit can linger for a few
  seconds), then compare the SHA-256 of the built and the deployed `QuickDaylight.Revit.dll`.
- Worker offline (e.g. on a Diagnostics `job.json`):
  `dotnet src/QuickDaylight.Worker/bin/Release/net8.0/QuickDaylight.Worker.dll --job <job.json> --runs <folder> [--keep-scene]`.
  Two runs of the same job differ by a few points per small room (Monte Carlo noise of the Live settings); compare
  means and ranges, not single rooms.
- UI look without Revit: `tools/UiPreview` renders the plan view and window styling to PNG from a `job.json` and a
  store `latest.json` (see `tools/UiPreview/README.md`). Look at the PNG before asking the user to test UI changes.
- Shell gotcha: Python edit scripts inside bash heredocs break on some quotes and `\n`; write scripts to a file first,
  or use a proper edit tool.

## Architecture

- `src/QuickDaylight.Core` (no Revit) – geometry (`Polygon2`, `PolygonCheck`, `PlanSection`), sensor grid (rotated
  per Space, `GridFrame`), metrics and categories, materials and override layers, simplifier (`WindowBuilder`,
  rules), zones (`ZoneLocator`), Space sync planner, heatmap bands and regions, `StoredResult`, HTML report, xlsx
  writer, parameter schema, jobs (`JobDefinition`, `Preset`, `AnalysisTemplate`/`AnalysisSettings`,
  `ModelFingerprint`), local result store (`Store/ResultStore`: `StoredRun`, `StoredRoom`, `LatestResults`, `RoomChange`).
- `src/QuickDaylight.Radiance` – scene writer, sky matrix (gendaymtx), rcontrib CPU engine, `AnalysisRunner`,
  `RunStore` (run-folder clean-up), `RunOptions.DefaultRoot` (= `%LOCALAPPDATA%\QuickDaylight`).
- `src/QuickDaylight.Worker` – out-of-process CLI; JSON-lines progress on stdout; writes `results.json`.
- `src/QuickDaylight.Revit` – the add-in:
  - `App.cs` – ribbon tab "Dagslys": **Dagslys** (opens the window), **About**, and a **Classic tools** pull-down with
    the earlier separate commands (Setup, Create/Sync Spaces, Model check, Preview, Run (Live), Verify uncertain,
    Results overview, Heatmap on/off, Export report, Diagnostics). Remove the classic tools once the window has been
    used on real projects.
  - `Commands/DaylightCommand.cs` – runs Setup if needed (`SetupRunner`), picks the linked model, offers to create
    Spaces, extracts, opens `Ui/DaylightWindow`.
  - `Ui/DaylightWindow*.cs` – the one modal window (partial class): tabs Model / Analysis / Results / Documentation,
    always a large view left and a 400 px panel right. Runs the Worker in-process-async (`Model/WorkerProcess`),
    keeps results in the local store, writes to the model only from the Documentation tab (`ModelWriter`).
  - `Ui/PlanView.cs` – 2D plan of one level drawn with WPF `DrawingContext`: section of the analysis model at 1 m,
    Space outlines, point-DA cells, counted windows, labels, selection, pan/zoom.
  - `Ui/PreviewWindow.cs` – WPF 3D preview with click-to-edit; embedded as the Model tab (or its own window for the
    classic Preview command).
  - `Ui/Theme.cs` – look after the INGENIØR'NE design manual (see DECISIONS "the Dagslys window").
  - `Model/Extractor.cs` – Revit → analysis model (`Extraction`: job, model-check report, Spaces, surface sources,
    Space of each glass surface). Spaces are the zones; the linked ARK model gives the geometry.
  - `Model/LocalStore.cs` – store folder of a document, keyed by `Document.CreationGUID`.
  - `Commands/RunLiveCommand.cs` – classic Run, `ResultWriter` (external event), `ModelWriter`, `TagPlacer`.

### Conventions and gotchas

- WPF is written in code (no XAML). Watch name clashes with Revit/Core types: alias `ComboBox`, `TextBox`, `Button`,
  `Grid`, `Panel`, `Rect`, `Visibility` (`using X = System.Windows.Controls.X;`).
- A WPF element can have only one parent: shared views (the `PlanView`, the preview's panel) must be removed from the
  old parent before they are added to a new one.
- The Dagslys window is **modal**, so its event handlers run inside the command's Revit API context (transactions are
  allowed). Code after an `await` must check `_closed` before touching Revit: when the window has closed, the API
  context is gone. `async void` handlers must catch everything.
- Static initialisers that refer to each other (`AnalysisTemplate`) must use constants, or they see `null`.
- Results are never shown or written when they are outdated: `StoredRoom.IsCurrent(building, room)` compares the
  fingerprints recorded at run time with the current model.

## Test models

- `S:\2026\2026213 Vejlsøvej 25 - Silkeborg Kommune\10_Tegninger` – ARK `00_ARK\Revit\VEJ_K01_F2_ARK.rvt`,
  VENT `04_VENT\VEJ_K08_F2_VENT.rvt`. The user tests on **copies**; these are not validation projects. True north is
  not set. Only the ground floor (`INS_03_FG_Stue`) has Spaces: 82 Spaces, 50 analysable.

## Status (2026-11-30)

Done and tested in Revit 2026 on the Vejlsøvej VENT copy:

- Phases 0–4 of the brief (Spaces as zones, linked ARK geometry, Space parameters, AVF heatmap, report export,
  preview with click-to-edit, grid aligned per Space).
- Fix for faces read with edges in the wrong order (0 invalid outlines of 17,505); run-file clean-up.
- PLAN-UI step 1: local result store, level-based runs, run names, change since the previous run (±3 points = "≈ unchanged").
- PLAN-UI step 2: the Dagslys window, Early stage / Documentation templates, building context in the plan.

The stale-result fix (commit `57882da`) was tested in Revit 2026 on 2026-11-30. Two ground-floor runs each
saved fingerprints for all 50 Spaces; the building fingerprint changed between runs, with all room fingerprints
unchanged. The user completed the heatmap and Documentation checks. No add-in exception was found in the journal.

**PLAN-UI step 3:** Revit 2026 ran the ARK ground floor with both templates and saved fingerprints for the
analysed Rooms. The material override was saved locally and the user confirmed that it added no Revit Undo
entry. The saved files do not capture heatmap visibility or the report export.

**Phase 5 deployed to Revit 2025 and 2026 and tested in Revit 2026:** Both installed Workers passed a GPU
shoebox smoke test. The Dagslys Documentation comparison verified Force CPU and Auto (Accelerad/OptiX) on
the same building and room fingerprints. Auto fallback also passed an offline injected-failure check.
The separate Accelerad runtime is installed locally. See docs/VALIDATION.md for the synthetic comparison.

Shading links are selectable in the Model tab and affect the preview, current-result checks, and worker scene.
Diagnostics export visibly confirms the saved folder. Revit verification on the calibration model is pending.

The Model tab glass-type table supports project names and LT edits and records the values used in new runs.
The 3D preview frames the building independently of distant shading context and uses distinct material swatches.
Generic Model balconies can contribute shading in the primary building. Use Model → Generic model shading
to confirm participating family types on the calibration model. Interactive Revit verification is pending.

## Next tasks (in order)

1. **Calibrate the Documentation template** against Grasshopper/Honeybee and LightStanza results on the
   reference projects (Viby Bakke, Real Bright II, 2025.396). The user provides the room-level reference
   results and calculation inputs. Record comparisons in docs/VALIDATION.md and decisions in docs/DECISIONS.md.
2. Remaining decisions: ground reflectance 0.20 vs 0.10, final heatmap band colours, and code-signing certificate.
