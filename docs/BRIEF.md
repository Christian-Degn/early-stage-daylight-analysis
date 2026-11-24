# Claude Code brief: Quick Daylight (sDA) add-in for Revit

> Paste this whole document into a new Claude Code session. Save it in the repository as `docs/BRIEF.md` and keep it up to date as decisions change.

---

## 0. How to work on this project

- You are building a **Revit 2025+ add-in (C#, .NET 8)** for **fast, early-stage daylight analysis (sDA)** using **Radiance**.
- **You cannot run Revit.** Put all logic in Revit-independent libraries that you can build and unit test. Keep the Revit layer thin. When something needs testing inside Revit, say exactly what to test and what result to expect.
- Work **one phase at a time** (section 10). At the start of each phase, give a short plan and wait for my OK. At the end, summarise what was built, what was tested, and what I must check in Revit.
- When a Revit API detail is uncertain (parameter names, room-bounding links, Space creation), check the Revit 2025 API docs, or tell me what to verify. Don't guess.
- When a decision isn't covered here, choose the simplest option, record it in `docs/DECISIONS.md`, and continue.
- Code, comments and docs in English. User-facing UI text in English, except the fixed Danish terms listed below.

## 1. Goal and scope

An engineer at INGENIØR'NE opens an analysis project, links the architect's (ARK) Revit model, creates Spaces, runs a **quick sDA analysis on many rooms at once**, reviews the results on plan sheets, and sends feedback to the architect. When a new ARK model arrives, they reload the link and repeat. Speed and ease of use matter more than full accuracy.

**This tool is for early-stage design checks. It does not replace the verified calculation** (currently done with Ladybug/Honeybee). All output must say so (section 8).

**In scope:** sDA (300 lux / 50% of hours) per Space, a coloured grid heatmap and a label on plans, a category per Space, an interactive 3D preview with editable materials, and CPU Radiance with a GPU (Accelerad/OptiX) fallback chain.

**Out of scope for now:** AI or surrogate prediction (later phase; design the engine interface so it can be added), blinds and dynamic shading, glare, DF, view out and sunlight exposure.

## 2. Workflow

1. Open a new project (office template optional; the add-in must also work without it).
2. Link the ARK model (shared coordinates).
3. **Setup:** the add-in checks or creates shared parameters, filled region types, and the tag family if missing.
4. **Create / Sync Spaces** from the rooms in the linked model.
5. **Model check:** list problems; exclude rooms without windows; suggest merging open-plan rooms.
6. **Preview** (optional): 3D analysis model, north direction, materials, Space usage.
7. **Run quick analysis** (all Spaces or a selection).
8. **Results:** Space parameters, tag, category, heatmap filled regions on plan views, overview list, Excel export.
9. New ARK model → reload link → **Sync Spaces** → run again. Settings stored on Spaces must survive.

## 3. Calculation method

### 3.1 Metric (BR18 §379–381 / DS/EN 17037 wording as used by INGENIØR'NE)

- **Hours:** the **brightest 50% of the year's hours = 4380 hours**, taken from the weather file. Default ranking key: global horizontal illuminance (EPW field), falling back to global horizontal irradiance. Make the ranking key configurable, and write a unit test that always gives exactly 4380 hours.
- **Per sensor point:** DA = share of the 4380 hours with illuminance ≥ **300 lux**.
- **Per Space:** sDA = share of sensor points with DA ≥ **50%**, shown as an integer percentage.
- **Edge zone:** 0.5 m from the room boundary (configurable).
- **Grid height:** **0.50 m for Bolig (default)**, **0.85 m for Arbejdsrum**. Set per Space.
- **Weather file:** Danish reference year, bundled as `resources/weather/DRY_2001-2010.epw` and used by default (internal use only; see `docs/DECISIONS.md`). The user can select another EPW in settings; that path is stored per user.
- **North:** read from the linked ARK model's True North / shared coordinates by default. Can be overridden (section 6.4).

### 3.2 Method: daylight coefficients (2-phase), designed to support 3-phase later

- Sky matrix: `gendaymtx` from the EPW, Reinhart MF:1 (145 sky patches + ground) by default, reduced to the 4380 selected hours. Compute once per weather file and north angle, and cache it.
- Daylight coefficients: `rcontrib` from the sensor points to the sky patches.
- Annual illuminance = DC × sky matrix, then the threshold count. Do this in C# (`System.Numerics` / SIMD, parallel). No Radiance call is needed for this step.
- **LT scaling shortcut:** cache DC results per Space computed at the reference glass. When only the LT of a glass type changes, scale the results instead of re-tracing. Document the approximation in `docs/DECISIONS.md`, and re-trace on any geometry or reflectance change.

### 3.3 Radiance settings

| Preset | Grid | Parameters (starting point; tune in phase 1) |
|---|---|---|
| **Live (default)** | 0.5 m | `-ab 4 -ad 1024 -lw 2e-4` (tuned in phase 1 from `-ab 2 -ad 1024 -lw 1e-3`; see DECISIONS.md) |
| **Verify** | 0.25 m | `-ab 5 -ad 5000 -lw 2e-4` (matches the current Honeybee setup: ab 5, ad 5000, 250 mm grid) |

Settings are editable in an "Advanced" panel.

### 3.4 Materials: BR18 defaults

| Surface | Reflectance |
|---|---|
| Ceilings | 0.70 |
| Interior walls | 0.50 |
| Floors | 0.20 |
| Window frame/casing | 0.70 |
| Exterior walls (own building) | 0.50 |
| Natural surroundings, terrain, trees | 0.10 |
| Surrounding buildings | 0.20 |
| Glass surfaces (reflection) | 0.15 (see note) |

All opaque surfaces use Radiance `plastic`, grey, specularity 0, roughness 0.

**Glass types** (LT = visible light transmittance). **Default: Klar.**

| Name | g | LT |
|---|---|---|
| Klar | 0.53 | 0.73 |
| SKN176 | 0.35 | 0.61 |
| CL-EX61/29 | 0.27 | 0.54 |
| SKN176 (LYD) | 0.34 | 0.57 |
| CL-EX61/29 (LYD) | 0.26 | 0.49 |

- The user enters **LT**. The code converts it to Radiance `glass` transmissivity: `tn = (sqrt(0.8402528435 + 0.0072522239*T*T) - 0.9166530661) / 0.0036261119 / T`. Unit test the conversion.
- **Note on glass reflectance 0.15:** Radiance `glass` computes reflection itself (Fresnel, about 0.08). Choose between keeping `glass` (simple, standard) and a `BRTDfunc` with fixed 0.15 reflectance. Record the choice in `docs/DECISIONS.md` and expose it as a setting. Start with `glass`.
- Material values are assigned in layers: **global default → category → Revit material name → family type → element**. Store them as JSON (an office default file plus per-project overrides kept in the Revit document's Extensible Storage).

## 4. Rooms → analysis zones

- Create one **MEP Space** in the host project for each placed, bounded room in the linked ARK model (the link must be room-bounding; check this and enable it, or tell the user how). Copy name and number.
- Store the linked room's **`UniqueId`** on the Space. Sync matches on it first. Fallback: position + area + number; ask the user when it's ambiguous.
- **Auto-exclude** rooms with no exterior glazing (windows, glazed doors, skylights, curtain wall glass). List them as "Excluded – no windows".
- **Merge suggestion:** rooms that share a boundary segment made of a *room separation line* (not a wall) are suggested as one analysis zone (e.g. open kitchen/living). The user confirms; store a merge group ID on the Spaces; sDA is computed for the merged zone and written to all its Spaces.
- **Usage per Space:** `Bolig` (default) or `Arbejdsrum`. Arbejdsrum sets grid height to 0.85 m and enables the green "approvable area" line (phase 6).
- Other model errors (unbounded rooms, wrong heights, windows modelled as generic models) are **reported, not fixed**. The architect fixes them in Revit.
- Room height comes from the ceiling or slab above where it can be found; fallback is the room's upper limit. Report a warning when they differ a lot.

## 5. Geometry simplifier (its own module)

Build the analysis model from what affects daylight. **Don't convert Revit geometry 1:1.**

| Category | Rule |
|---|---|
| Furniture, casework/kitchens, plumbing, lighting, equipment, door/window hardware | Exclude |
| Walls, floors, ceilings, roofs | Planar faces; coplanar faces with the same material merged |
| Windows | Parametric replacement (below) |
| Glazed doors | Same as windows |
| Opaque doors | Closed panel in the wall plane |
| Curtain walls | Panels → glass rectangles; mullions → thin strips or omitted (setting) |
| Balconies / overhangs | Box (outline extrusion with thickness) |
| Railings | Glass → glass panel with LT; bars → one plane, transmittance = open fraction (default 0.7); top rail → thin box |
| Columns / structure | Box; omit below the size threshold |
| Context (neighbours, terrain) | Extruded footprints / boxes, reflectance 0.20 / 0.10 |

**Windows:** an opening rectangle from the host opening, plus **reveal depth inside and outside** (from the glass plane's position in the wall), plus a glass pane. Glass area comes from faces with glass material in the family; fallback is a frame factor of 0.8. An optional frame border has reflectance 0.70. Non-rectangular windows use the simplified projected outline of the glass faces.

**Performance:**

- Cache simplified geometry **per family type** and instantiate it with transforms.
- Size threshold: drop objects whose largest dimension is under 0.3 m (configurable).
- Distance-based level of detail: full detail near the analysed windows, boxes further away.
- Mesh decimation or bounding-box fallback for anything still heavy.

**Rules** are a table (JSON) per category, which can be overridden per family type from the preview (Exclude / Box / Plane / Keep). Report triangle counts before and after, and list the heaviest families.

## 6. User interface

### 6.1 Ribbon (tab "Dagslys")

Setup · Create/Sync Spaces · Model check · Preview · Run (Live) · Verify selected/uncertain · Results overview · Export · Settings.

### 6.2 Preview window

- **WebView2 + three.js**, with all JS bundled locally (no CDN). Rotate, pan, zoom.
- **Modes:** *Full model* (colour by reflectance / LT) and *Spaces only* (floor slabs coloured by category or usage).
- **Click to edit:** on a surface → reflectance; on glass → glass type/LT; on a Space → usage (Bolig/Arbejdsrum), exclude, glass override, merge. Selecting in the preview also selects in Revit, and the other way round.
- Shows a triangle-count panel and warning badges (no windows, open boundary, odd height).

### 6.3 Results overview

A list of Spaces with sDA, category, usage, level and status. Filter and sort. Totals per category. Clicking a row zooms to the Space. Shows the change since the last run (e.g. Uncertain → Passed).

### 6.4 North direction

Defaults to the link's True North. Overrides: a compass in the preview with a draggable arrow, a numeric angle, or "pick two points in plan". The north arrow is drawn in the preview and noted in the result metadata.

## 7. Engine and process architecture

- **Out-of-process worker** (`QuickDaylight.Worker.exe`, .NET 8). The Revit add-in sends a job (JSON + scene files) and gets progress and results back (named pipe or files in `%LOCALAPPDATA%\QuickDaylight\runs\<id>\`). Revit must stay responsive. Write results back through `ExternalEvent`.
- **`IRayEngine` interface** with these backends:
  1. **Accelerad (OptiX/CUDA, NVIDIA)**: preferred when available.
  2. **Radiance CPU**: always available; fallback and reference.
  3. *(Later)* a predictor backend for AI estimates.
- **Engine selection:** Auto (default) / Force GPU / Force CPU. Auto = NVIDIA GPU found → run a small self-test scene with Accelerad and compare against a stored CPU reference within tolerance → GPU, otherwise CPU with a stated reason. If a GPU batch fails at runtime, re-run that batch on CPU automatically.
- **CPU parallelism on Windows:** `rcontrib -n` doesn't work on Windows. Parallelise by running several `rcontrib` processes over batches of sensor points (about one per core).
- **Scene granularity:** support both *one scene per Space* and *one scene per level, holding all Spaces on it*. Benchmark both in phase 2 and pick the default based on measurements (process start-up and `oconv` overhead vs. tracing time).
- **Change detection:** **not in the MVP**. Always recalculate the selected Spaces. Possibly add later as geometry fingerprints per Space, including shading geometry in front of its windows, with a "Recalculate all" button.
- **Binaries:** Radiance (official LBNL releases) and Accelerad are **not committed to git**. A script `tools/fetch-binaries.ps1` downloads pinned versions into `bin/radiance` and `bin/accelerad`; the installer bundles them. **Check Accelerad's and NVIDIA OptiX's licence terms** before bundling, and record the result in `docs/DECISIONS.md`.

## 8. Output in Revit

### 8.1 Space shared parameters

Created automatically if missing, with fixed GUIDs:

`DA_sDA` (integer %), `DA_Category` (text), `DA_Usage` (Bolig/Arbejdsrum), `DA_Exclude` (yes/no), `DA_GlassOverride` (text), `DA_MergeGroup` (text), `DA_LinkedRoomUid` (text), `DA_LastRun` (text, ISO time), `DA_Preset` (Live/Verify), `DA_Engine` (GPU/CPU), `DA_Status` (OK / Excluded / Warning).

> **The GUIDs must match the existing `Dagslysberegning_shared_parameters.txt`** (in `resources/`). The Space tag reads the company parameter `ING_DA_sDA` (text, e.g. `55%`; written by the add-in) and `ING_DA_10pct`, both from `ING_SharedParameters.txt` with their company GUIDs. `DA tag` and `DA number` are legacy (old room tag) and not written. Add new parameters for the rest. See `docs/DECISIONS.md`.

### 8.2 Categories (configurable thresholds)

| Category | sDA | Colour |
|---|---|---|
| Underperforming | 0–40% | Red |
| Uncertain | 40–60% | Yellow |
| Passed | 60–100% | Green |

"Verify uncertain" re-runs only the Uncertain Spaces with the Verify preset.

### 8.3 Plan output

- **Heatmap:** one **filled region per colour band per Space** (grid cells with the same colour band are merged into one region; don't create one region per cell). 11 bands from 0–100% point-DA, blue → yellow → red like the current legend. Filled region types `DA_00-10` … `DA_90-100` are created if missing. Old regions are deleted and replaced on each run; tag them so only the add-in's own regions are removed.
- **Tag:** the Space tag shows name, number and sDA % (family `ING_Tag_Space_2,0_Dagslys.rfa` in `resources/`; load it if missing). Tags go in the plan views the user selects.
- **Category view:** a view template / colour scheme on `DA_Category`, for a quick status sheet.
- **Disclaimer text** on the sheet / in the legend: *"Indledende dagslysanalyse – ikke dokumentation"* (preliminary daylight analysis, not documentation), plus preset, weather file, date and engine.
- **Excel export:** one row per Space with level, number, name, usage, area, glass area, sDA, category, status and preset.

### 8.4 Arbejdsrum: approvable area line (phase 6)

If an Arbejdsrum Space is under 50% sDA, find the largest connected set of grid cells (grown from the window side, adding cells with the highest point-DA first) in which at least 50% of points pass. Draw its outline as a **green detail line** in the plan view.

## 9. Repository layout

```
QuickDaylight/
  src/
    QuickDaylight.Core/        # no Revit refs: geometry, simplifier, materials, EPW, hours, sDA, categories, JSON models
    QuickDaylight.Radiance/    # scene writer, gendaymtx/rcontrib/oconv wrappers, IRayEngine, CPU + Accelerad backends
    QuickDaylight.Worker/      # out-of-process runner (exe)
    QuickDaylight.Revit/       # add-in: ribbon, extraction, Spaces, params, filled regions, ExternalEvents
    QuickDaylight.Preview/     # WebView2 host + bundled three.js app (web/)
  tests/
    QuickDaylight.Core.Tests/
    QuickDaylight.Radiance.Tests/   # shoebox scenes; skipped if Radiance binaries are missing
    validation/                     # validation project definitions and expected results (no client models)
  resources/                   # shared parameter file, tag family, default material/simplifier JSON
  tools/fetch-binaries.ps1
  installer/
  docs/BRIEF.md, docs/DECISIONS.md, docs/VALIDATION.md
  .github/workflows/build.yml
```

- Revit API references come from NuGet packages, or local references set via an MSBuild property. CI builds Core, Radiance and Worker and runs their tests on `windows-latest`. Building the Revit project in CI is optional.
- Multi-target Revit versions through build configurations (`R25`, `R26`, …) from one codebase.
- `.gitignore` must exclude: `bin/radiance`, `bin/accelerad`, `*.epw` except under `resources/weather/`, `*.rvt`, `*.rfa` except files under `resources/`, run folders, and user settings.

## 10. Phases and acceptance criteria

**Phase 0: repository and skeleton**

- Create a **private** GitHub repository (I'll confirm the name/owner; suggested `QuickDaylight`) using `gh`. Add the solution skeleton, CI, this brief as `docs/BRIEF.md`, and an empty `DECISIONS.md`.
- Push to `main` with a working build.

**Phase 1: core calculation (no Revit)**

- EPW parser, 4380-hour selection, `gendaymtx` wrapper, scene writer, `rcontrib` CPU backend, DC × sky multiplication, DA/sDA, edge zone, categories, LT → transmissivity.
- Acceptance: a shoebox room (e.g. 4 × 6 × 2.6 m, one window, Klar) runs end-to-end from a CLI (`QuickDaylight.Worker --job shoebox.json`) and gives a plausible sDA. A test asserts exactly 4380 hours. Report runtime for Live and Verify.

**Phase 2: Revit MVP (CPU)**

- Setup (shared parameters, filled region types, tag family), Create/Sync Spaces from the linked model (UniqueId), model check, no-window exclusion, merge suggestions, simplifier v1, extraction, worker run, writing `DA_sDA` / `DA_Category` / tags.
- Benchmark per-Space vs. per-level scenes.
- Acceptance: on a real project, all valid Spaces get an sDA and a tag; Revit stays responsive during the run; settings survive a link reload.

**Phase 3: plan output and overview**

- Heatmap filled regions, category view template, legend and disclaimer, results overview, change since last run, Excel export, "Verify uncertain".

**Phase 4: preview**

- WebView2/three.js viewer, both modes, click-to-edit materials, glass and usage, per-family simplifier overrides, north compass, triangle-count stats.

**Phase 5: GPU**

- Accelerad backend, self-test, Auto/Force settings, per-batch CPU fallback, comparison report of GPU vs. CPU on the validation set.

**Phase 6: refinements**

- Arbejdsrum green line, LT-scaling shortcut, installer with update check, optional change detection.

**Later:** AI predictor backend trained on accumulated Radiance results, feeding the same categories.

## 11. Validation (run by me, supported by the code)

- I will compare the tool against **3–5 verified Honeybee projects** (first: Viby Bakke, Real Bright II, project 2025.396).
- The code must output a comparison report (`docs/VALIDATION.md`, plus CSV) per Space: quick sDA, verified sDA, difference in percentage points, category match, and runtime.
- Key metric: **Spaces Passed in the quick run but failing in the verified calculation** (false passes). Use it to tune the presets and the 40/60 thresholds.
- The validation definitions are regression tests. Client models stay outside the repository.

## 12. Files I will provide

- `Dagslysberegning_shared_parameters.txt` → `resources/` (added)
- `Room_tag_DA.rfa` → `resources/` (added)
- `DRY_2001-2010.epw` → `resources/weather/` (added, internal use only)
- Verified sDA results for the validation projects (CSV: level, room number, name, sDA)

Start with **phase 0**: propose the repository name, solution structure and CI setup, and wait for my OK before creating the GitHub repository.
