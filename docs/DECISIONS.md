# Decisions

Decisions not covered by `docs/BRIEF.md`, newest first. Each entry: date, decision, reason.

## 2026-12-14: Make borrowed daylight opt-in

- Both templates treat glazing between enclosed rooms as opaque interior walls, so daylight entering
  through the exterior windows of another room does not count through that glazing.
- “Beregn med lånt dagslys” restores transmission for design studies. Run reports record the choice,
  and enabling it is a modification of the Documentation template. The material editor keeps the
  physical glazing classification so light transmittance remains editable.

## 2026-12-11: Use 0.20 reflectance on the building exterior

- Classify the opaque faces of the extracted shell by outdoor exposure. Keep the interior defaults
  for sheltered faces and treat glazing as a barrier when probing the shell. This handles walls
  and roofs face by face even when their Revit type is shared with the interior.
- The exterior default is 0.20. Existing explicit reflectance overrides retain their precedence.
  Exterior frame strips and opaque panels represented by a single plane share their material on
  both sides. Context links are assigned their own building and terrain defaults.

## 2026-12-11: Keep the bounded Space bottom when the extracted floor differs

- Read the bottom of the Revit Room or Space closed shell, trying the spatial geometry calculator
  when the shell is unavailable. Use the lowest downward-facing floor surface at each probe and
  require a single elevation over the sensor footprint. Retain the coverage check for small edge faces.
- Compare the elevation to the extracted floor for diagnostics. Keep the bounded elevation when
  those heights disagree and flag the discrepancy in Model check. An extracted floor can be the
  top of structural slab without the finished floor buildup, as in BF20–27 room 739.

## 2026-12-10: Sort the analysis Space table by room number

- Open Select from table in ascending room-number order across levels. The Number header toggles the
  direction. Compare numeric parts numerically so 39 precedes 1127 and A2 precedes A10. Preserve
  filtering and analysis selections when the sort changes.

## 2026-12-10: Place the daylight sensor grid above the bounded Space floor

- Compare the bounded Room or Space bottom to the actual upward floor faces already read for the
  analysis, using a spatial sample over the sensor footprint. Ignore small edge fragments. A
  horizontal floor must cover at least 90% of the sampled points. The bounded and physical elevations
  must agree within 20 mm for the result to be verified.
- If the checks disagree, prefer a single supported physical floor near the bounded elevation or the
  Space base. With no supported physical floor, use a single bounded floor, or fall back to the Space
  base if neither identifies a single floor. Flag every fallback in Model check and export the
  reference elevations in diagnostics. Retain the original Space base for Revit-related geometry.
- BF20–27 room 690 uses the upper floor at 22.50 m if verified, placing the 0.50 m grid at 23.00 m.
  Share one geometry calculator per extraction and reuse the extracted slab faces.

## 2026-12-10: Apply glazing corrections to multiple panels and inherit window LT

- Select several panels in the linked-window editor and save the corrections in one operation. Follow
  window glass type uses the normal LT resolution for each instance, including later changes to its
  window, family or Space glass assignment. The family scope changes which panels are glazing.
- Explicit panel glass types from existing projects remain fixed. A correction scoped to one window
  still takes precedence over a family correction for the same panel.

## 2026-12-09: Override glass classification for a linked window panel

- Select a window from the linked ARK model and open Treat as glazing. The dialog reads only that window's
  original detail and shows the rectangular panel candidates in elevation. Assign a project glass type to
  one instance or the matching solid across the linked family type. Existing automatic glazing and
  reflectance settings still apply to the rest of the window.
- Store the correction in the host project, scoped to the link and stable window/type identities. Use
  solid bounds in window-local coordinates and solid volume for matching. Flag changed or ambiguous
  geometry in Model check. An instance correction takes precedence for the same panel.
- Continue to use the window simplifier's single glass plane. Cut the panel's projected rectangle out
  of overlapping automatic glazing and out of the opaque frame. Host wall geometry is untouched.
  Report the corrections and applied window counts in diagnostics, saved runs and the project report.

## 2026-12-09: Model viewer mouse controls

- Drag with the wheel button to pan. Drag with the right button or Shift + wheel button to orbit.

## 2026-12-09: Run Spaces from a table across levels

- Analysis → Select from table lists analysable Spaces across levels. Filtering keeps checked rows selected.
  Run selected sends all checked Spaces in one Worker job and stores each result on its original level.

## 2026-12-04: Documentation output label

- The user approved the standard Documentation template for daylight documentation. Use the label
  **Dagslysanalyse – dokumentation** on results produced with those settings. Early stage and modified
  settings retain the preliminary disclaimer. Mixed reports identify the use on each room row.
- Preserve the completed Real Bright II comparison. Finish the other Viby Bakke comparisons before
  producing the validation report. Plot mean, minimum and maximum room-level sDA differences per project.

## 2026-12-04: Project heatmap palette

- Choose Magma, RdBu_r, Plasma, Inferno or RdYlBu_r under Analysis → Point daylight autonomy. The reversed
  Matplotlib palettes place blue at low DA and red at high DA. All palettes use the same ten breakpoints.
- Load a saved Viridis choice as RdBu_r and a saved Cividis choice as RdYlBu_r.
- Save the choice locally per project. The plan, Revit overlay when shown, and exported report plans and
  legends use the selected palette. Magma is the default for projects without a saved choice.

## 2026-12-03: Magma heatmap and editable glass swatches

- Use Matplotlib's Magma for the point daylight autonomy heatmap, from dark purple at low DA to pale yellow at
  high DA. Point daylight autonomy band limits stay the same.
- Use a high-contrast palette in the material preview. Click a glass LT legend swatch to choose a palette color
  or enter a custom hex color. Save colors locally per project, by stable glass type key or by displayed LT for
  existing numeric overrides. Color preferences affect
  the preview only. They are separate from assigned LT values, Radiance materials, and analysis results.

## 2026-12-03: Visible radiance for illuminance

- Generate the shared CPU and GPU sky matrix with `gendaymtx -O0` so the RGB-to-lux conversion receives
  visible radiance. A controlled comparison with the same Honeybee geometry, sensors and settings identified
  the former total-solar mode (`-O1`) as the main source of the illuminance bias.
- Bump the sky cache format version and include the illuminance model in building fingerprints. Previous run
  records remain available as history and their results are outdated until recalculated.

## 2026-12-03: Generic Model balconies in the primary building

- Generic Model types named like balconies are included as opaque exterior shading by default. Names that
  indicate glazing, windows or doors are excluded from automatic selection. Model → Generic model shading
  allows a per-project inclusion choice by family/type when naming is ambiguous.
- Extract included solid faces and mesh triangles in the primary source's coordinates. The preview, worker scene,
  building fingerprint and diagnostic surface counts use the same geometry.

## 2026-12-03: 3D preview framing and material legend

- Fit building and F frame the primary building. Fit selection and Fit all provide separate orbit targets.
  Context stays in the scene and in the calculation. Pan uses the scale at the camera target, and the far
  clipping plane follows the scene extent.
- Model and legend use matching, distinct colors for the displayed material values. LT is shown and entered
  to two decimal places. Existing numeric overrides retain their stored precision.

## 2026-12-03: Project glass-type table

- Edit glass types in the Model tab or below the glass dropdown. The table starts with the existing types,
  supports renaming, editing LT and adding rows, and uses the same storage as other project material overrides.
- Assignments use stable type keys. An LT edit updates every assignment of the type and makes affected model
  results outdated. Existing numeric overrides retain their values until assigned to a type or cleared.
- New run reports and result files record the glass names and LT values used by the Worker at run time.
  The HTML study report lists the glass schedule for the current model.

## 2026-12-01: Explicit Revit shading links and diagnostics confirmation

- The Real Bright II reference model needs a separate linked shading model in addition to its primary geometry.
  Model → Shading context lists other loaded host links and loaded attached links inside the primary model.
  The selection is opt-in and saved per model locally. Selected links contribute opaque surrounding surfaces
  in host coordinates, never Rooms, Spaces, or counted glazing. The preview, worker scene and building
  fingerprint all include those same surfaces.
- Surrounding buildings use reflectance 0.20 and terrain and vegetation use 0.10 before overrides. Link
  availability and extracted surface counts are recorded in Model check and the diagnostic export.
- Diagnostics export shows the saved location and offers to open the folder. Export failures show a message.

## 2026-11-30: Accelerad/OptiX runtime and engine selection

- Use the upstream Windows Accelerad 0.7 beta `accelerad_rcontrib` with its own PTX libraries. Use Radiance
  6.0.3 for scene compilation, the sky matrix and the CPU reference. Both engines consume the same scene, points
  and 146-bin Reinhart MF:1 coefficients.
- Keep Accelerad separate from the add-in package. The upstream material includes the
  [Accelerad/Radiance notices](https://github.com/nljones/AcceleradInstallers/blob/master/license/Accelerad_EULA.rtf)
  alongside [NVIDIA OptiX terms](https://github.com/nljones/AcceleradInstallers/blob/master/license/OptiX_EndUserLicense.pdf).
  The opt-in local install preserves the upstream Accelerad notice and does not add GPU runtimes to git or to CI
  artifacts. The linked OptiX terms limit redistribution to eligible no-charge end-user applications and require end-user assent and contractual protections. Bundling would require a separate redistribution review. No driver changes were made.
- **Auto** runs a two-sensor shoebox self-test on each Worker run when Accelerad is present. It verifies NVIDIA
  device use, 146 finite coefficients per point and each sensor's integrated coefficient within 15% of the stored
  CPU reference. Job tracing uses batches of up to 4,096 points. After a batch fails, Auto keeps any completed
  GPU batches and sends the failed batch and the rest to CPU. Force GPU reports the failure.
- The engine choice is per model and independent of the analysis template. Result files distinguish CPU, GPU or
  mixed GPU/CPU tracing and carry the reason when Auto falls back.

## 2026-11-30: ARK design mode and GPU priority

- The user prioritised Phase 5 (Accelerad/OptiX) ahead of Documentation-template calibration. The licence check,
  GPU self-test, CPU fallback and GPU-versus-CPU checks still apply.
- ARK mode uses the phase of the active view, or the final phase when the view has no phase, so Room selection,
  glazing probes and geometry use the same phase.
- ARK Room settings (usage, exclusion, glass and merge group) and model overrides are kept per model in
  `rooms.json` and `overrides.json` alongside analysis settings and results. The Report tab exports current
  local results to HTML, PNG and Excel, with outdated results omitted from sDA values and heatmaps.

## 2026-11-30: Prepared for development with OpenAI Codex

- **`AGENTS.md` is the single source** for working rules, build/deploy, architecture, status and next tasks (Codex reads `AGENTS.md`; `CLAUDE.md` now only imports it), so both agents follow the same rules.
- It says what works where: on the user's PC (Codex CLI/IDE) the full loop incl. deploy and reading run reports, journal and store; in a cloud sandbox (Linux) only build, unit tests and push.
- The offline UI render used during step 2 is now `tools/UiPreview` (outside the solution and CI; Windows only), so any agent can check the look of `PlanView`/`Theme` before a Revit test round.
- The repo holds company-internal files (the EPW weather file, the logo); `AGENTS.md` repeats that they must not leave the repo. Whether cloud agents may clone the repo is the user's decision.

## 2026-11-26: Outdated results are hidden

- **User:** showing an old heatmap after the model has changed is risky. This replaces the plan's "results from an earlier run are still shown, marked".
- Every result in the local store now keeps two **fingerprints** (`ModelFingerprint`, Core; SHA-256 of coordinates rounded to 1 mm): the *building* (all surfaces of the analysis model with their materials, and north) and the *room* (floor outline and level, usage, merge group). When the window opens, after Reload / Create-Sync and after every material edit, the current model is fingerprinted and a result counts only if both match.
- **Outdated results** are not drawn (no heatmap, light grey fill, label "model changed"), are listed as "Outdated (model changed)" with a Select button to re-run them, show their old value in brackets in the Results table, and are **not written to the model**. The status bar says how many are hidden when the window opens.
- Strict on purpose: any change to the analysis model (a window anywhere, a material, north) makes all results outdated, because it can change the light in any room. Changes in the VENT model that are not part of the analysis model (ducts, tags, parameters) do not. Results from before this version have no fingerprints and count as outdated.
- Test round 2026-11-26 (window): all four tabs worked; the second Documentation run of the ground floor was on average 10 points above the first with the same settings, after a material edit on the Model tab – the case this guards against.

## 2026-11-26: PLAN-UI step 2 – the Dagslys window

- **One button "Dagslys"** (plus About) opens one modal window. The earlier buttons stay in a **"Classic tools"** pull-down until the window has been tested on real projects (then they can go).
- **Same composition on every tab** (user): a large view on the left, information and inputs in a 400 px panel on the right.
  - *Model:* 3D analysis model (the Preview, now embedded) | model summary, model check (collapsed details), Create/Sync Spaces, Diagnostics export, then the Preview's view modes, selection editing, north.
  - *Analysis:* 2D plan of one level with the heatmap from the local store (own WPF drawing, `PlanView`: Space outlines, point-DA cells, counted windows as a plan symbol, sDA labels, north arrow; click / rectangle / Ctrl selection, wheel zoom, right-button pan, F fit, Esc clear) | level, selection, results by category with "Select" (replaces Verify uncertain), DA legend, template and settings, run name, **Run level** / **Run selected**.
  - *Results:* table of all Spaces with their latest result, change since previous run, template, date, run name (rows select in the plan) | summary per level, run history with name/rename and delete.
  - *Documentation:* plan coloured by category | write to the model (Space parameters, stored point results, tags, AVF heatmap, filled regions, category views in chosen plan views), export report.
- **Building context in the plan** (user: with only a few Spaces analysed the plan needs its surroundings): the whole analysis model is cut horizontally at **1.0 m above the level's floor** (`PlanSection`, Core – each planar surface cut by the plane gives plan segments), like a floor plan's cut plane. Walls, columns and slab edges are drawn in Dark slate gray above the heatmap, glass in light blue; Space outlines are drawn thin. It is exactly the geometry Radiance sees, so it also shows what the analysis is shading with. The view fits to the whole cut, not only the rooms.
- **Runs inside the window:** the Worker runs out of process (`WorkerProcess`, shared with the classic Run); progress and Cancel in the footer; the window stays responsive. Results go to the local store only; **only the Documentation tab writes results to the model** (each Space with the date and template of the run it came from; Spaces that cannot be analysed get their status). Material/glass edits on the Model tab are still saved in the project, as before.
- **Settings templates** (`AnalysisTemplate`, Core): *Early stage* = the Live values, *Documentation* = the Verify values until calibrated (step 4). Every value (grid, -ab, -ad, -lw, edge zone, threshold, ground reflectance) can be changed alone; changed values are framed in Light Taupe and listed ("modified: -ab"). Settings are saved per model in the **local store** (`analysis.json`), not in the project, so the model stays clean.
- **Noise tolerance:** a change of **±3 points or less** is shown as "≈ unchanged" (Live run-to-run noise on small rooms is about that size; the user reports the same tolerance in Grasshopper, more with low daylight).
- **Setup runs automatically** when the window opens in a project that is not set up (shared parameters, tag, region types), and the window offers Create Spaces when there are none. Deviation from the plan: Create/Sync is a button on the Model tab, not automatic, because it creates elements in the model.
- **Design manual (INGENIØR'NE):** header in Dark slate gray with the white logo (embedded SVG, drawn as WPF geometry), tabs on Feldgrau with a Light Taupe underline for the active tab, Light Taupe for the main button of a panel (the spot colour marks what can be clicked), outlined secondary buttons, Roboto Slab for headings, tabs and buttons (installed on the PC; falls back to Segoe UI), Ghost White behind the views, Anti-flash white footer with the disclaimer. Heatmap and category colours are unchanged (data colours, not brand colours).

## 2026-11-26: PLAN-UI step 1 – local result store and level-based runs

- **Local result store** (`Core/Store/ResultStore`, Revit `LocalStore`): `%LOCALAPPDATA%\QuickDaylight\projects\<key>` with `model.json` (title, path, last used), `latest.json` (latest result per room, with its point results – kept even when its run is pruned) and `runs\<run id>.json` (compact: per room sDA, category, level, usage, area and cells as in `StoredResult`, ≈ the size of the model storage).
- **Model key = `Document.CreationGUID`** instead of "ProjectInformation UniqueId + path" from the plan: Revit's own id for "this document since it was created", kept by copies, Save As and local copies of a central model, and nothing is written to the model. A document without one falls back to a hash of the path.
- **Retention:** the newest 20 unnamed runs per model; named runs are kept until deleted; pruned when a run is saved (not at add-in start – no work at startup). "Manage results" (list/delete) comes with the window (step 2).
- **Run dialog:** new scope "On level: [level (n)]" next to "all" and "selected"; the active plan view's level is suggested. Only that level's Spaces (plus their merge groups) are analysed; the whole building is still the geometry. Optional **run name** (design option).
- **Report:** a "Change since its previous run" column per Space ("47 % → 58 % (+11)", or "new"), from the store's latest result for that room, so it compares across levels and runs. In the VENT model results are still written to the Spaces as before; the store is written in addition. A store failure is reported and never stops the run.

## 2026-11-26: Test round result; Space boxes coloured whole

- **Face fix verified:** the new Diagnostics export (`20261126-130353`) has 0 invalid outlines of 17,505 (repeated vertices / crossing edges / zero area); the export before the fix had 3,178 (2,802 walls, 187 floors, 189 roofs).
- **sDA before vs after the fix** (Live, 50 Spaces, all on the ground floor): mean change +0.3 points, range −17…+12; 18/15/17 Passed/Uncertain/Underperforming vs 18/13/19. Two offline re-runs of the same new job differ by up to 12 points per Space (rooms with 24 grid points: one point = 4 %), so the change is **within Live run-to-run noise**. The missing faces were mostly upper storeys and roofs, which barely shade the ground-floor Spaces. Live noise on small rooms is worth keeping in mind for the template calibration (PLAN-UI).
- **Run file clean-up works:** 12 run folders, 5.7 MB in all; a run folder is now ~280 KB.
- **Space boxes (user: "selection seems weird; colour the whole box"):** the whole box is now tinted in the category/usage colour (walls and top alpha 115, floor solid), and a selected Space is drawn whole in **magenta** – the old yellow highlight was the same colour as *Uncertain* and only covered floor and top. Each box outline is inset 5 cm (`Polygon2.Inset`, Core) so neighbouring Spaces do not share a wall plane (flicker, picking the neighbour). Selection redraws only the boxes.

## 2026-11-26: Missing surfaces fixed; run files cleaned up; preview round 2

- **Bug: faces read with edges in the wrong order.** Planar faces with one loop were read by tessellating each `Edge` in its own direction, which is not always the loop direction. Outlines collapsed or got the wrong shape for 2,788 of 12,292 wall faces, 187 of 1,431 floor faces and 187 of 862 roof faces on Vejlsøvej (seen as missing surfaces in the preview, and also missing in Radiance – light leaks, optimistic results). Now read from `Face.GetEdgesAsCurveLoops()` (curves oriented head-to-tail). **Safety net:** every outline is checked (`PolygonCheck`, Core: no repeated vertices, no crossing edges, non-zero area); an invalid one is triangulated by Revit instead and counted in Model check. Results from before this fix should be re-run.
- **Run files cleaned up** (user: 290 MB after 11 runs was too much). After a run only `results.json` (now compact JSON) is kept: the scene, sky files and job copy are deleted (`RunStore`, unless the Worker gets `--keep-scene`). The job input in `jobs` is deleted when the Worker exits; stale inputs older than an hour are removed. Before each run the newest **20** run folders are kept (plus the project's last run, for "Last run report"), older ones deleted, and working files left by older versions removed; Diagnostics keeps its **10** newest exports (with the scene, for debugging). Shoebox run folder: 4 KB instead of ~17 MB.
- **Preview:**
  - *Model* (plain: neutral grey, light blue glass, everything selectable) is the default view.
  - **No Apply buttons:** choose the scope first ("For: …"), then a value applies as soon as it is picked or typed and confirmed with Enter / leaving the field. Reflectance and LT changes are re-resolved in memory (same layer rules as the extraction) and redrawn at once; simplification and Space edits re-read the model (≈2 s). "Reset to default" removes the override for the chosen scope. Each change is one Revit undo step.
  - **Model statistics** are in a collapsed section.
  - **Spaces as boxes:** floor solid, walls and top see-through in the category/usage colour, height up to the next level minus 0.3 m (2.2–8 m). Windows counted as exterior glazing for a Space are solid blue; windows not counted (interior, or no Space on either side) are faint grey – a direct check of the window assignment. The extraction now records which Space each glass surface belongs to.
- **Next:** the one-window design, local result store and ARK design mode are planned in [PLAN-UI.md](PLAN-UI.md).

## 2026-11-26: Phase 4 – preview; grid aligned to each Space

Built in one batch with the grid alignment (one Revit test round).

**Grid alignment**
- Each Space's sensor grid is rotated to the Space's main wall direction (`GridOrientation.Dominant`, Core: the direction with the most wall length within ±2°, folded into [0°, 90°), refined as the length-weighted mean; within 0.5° of the axes it stays 0). Points are generated in the grid frame (world rotated by −angle about the origin) and stored in world coordinates; `SpaceResult.GridAngleDegrees` and `StoredResult.Angle` carry the angle so heatmaps (AVF and filled regions) follow it.
- Vejlsøvej: the 10 Spaces of the rotated wing get 45°, the other 40 stay at 0°; their sDA changes by a few points (within run-to-run noise). An L-shaped Space that is half rotated gets one direction (the one with more wall length).

**Preview (brief 6.2) – WPF 3D instead of WebView2 + three.js**
- **Deviation from the brief:** the 3D view uses WPF's built-in `Viewport3D`. WebView2 (NuGet + a runtime on every PC) and three.js would have to be downloaded and bundled; WPF 3D ships with .NET, handles the ~35,000-triangle Vejlsøvej model, and supports hit testing for click-to-edit. Switching to WebView2 later stays possible because the preview only reads the extraction.
- Modal window (edits run inside the command's API context). Left drag rotates, right drag pans, wheel zooms, click selects. Modes: *Full model* (grey by reflectance, glass translucent blue by LT) and *Spaces only* (floor plates by category or usage, glass for orientation). Red north arrow from the north angle.
- **Click a surface:** shows family type, category, Revit material, surface type and the reflectance with the layer it comes from; set a value for this element / family type / Revit material / all surfaces of that type, or reset it. **Click glass:** glass type or LT for this window / family type. **Simplify** per family type: default / faces / box / exclude. **Click a Space** (Spaces only): usage, exclude, glass override (DA_GlassOverride), merge group, written to the Space. Selecting also selects the element in Revit (linked elements by link reference).
- After each edit the model is re-extracted (≈2 s) and redrawn; the panel shows Spaces, windows, warnings (no windows / not enclosed), number of overrides, triangles per category and the heaviest families. North can be overridden with a number (degrees counter-clockwise) or reset to the linked model's.

**Preview rework after the first test (user's feedback)**
- **Mouse:** left click selects, left drag draws a selection rectangle (an element is selected if one of its surfaces' centres is inside; Spaces by floor centre), Ctrl/Shift adds or toggles; the wheel button rotates, Shift + wheel button or the right button pans, the wheel zooms; Esc clears, F fits.
- **Selection filter:** All, Windows/glass, Walls, Floors/roofs/ceilings, Doors, Curtain wall panels, Structure. Clicks look through surfaces the filter excludes. Spaces are selected in the Spaces views.
- **View modes:** *Model – reflectance* (opaque surfaces on a blue→red ramp by value, glass ghosted), *Model – glass LT* (only glass coloured by LT, everything else ghosted and not selectable), *Spaces – category*, *Spaces – usage*. The legend lists every value present (with the glass type name where it matches) and the number of elements, with a Select button (Ctrl adds).
- **Multi-element editing:** glass LT for the selected windows or their family types; reflectance for the selected elements, their family types, their Revit materials or their surface types; simplification for their family types; Spaces: usage / exclude / glass with "(keep)" for mixed selections, and "Merge selected" (group named by the Space numbers) / "Clear merge".
- The preview shows exactly the analysis model sent to Radiance (no further simplification): all walls, slabs and roofs as faces, windows as panes + frames, structure as boxes – more detailed than per-room shoebox models, which Radiance handles easily (Vejlsøvej: 35k triangles, 7 s).

**Override layers (brief 3.4)** – `OverrideSet` in Core, stored in the project settings (Extensible Storage):
- Opaque reflectance: **element → family type → Revit material → surface type → BR18 default.** "Surface type" is the BR18 role (floor, ceiling, interior/exterior wall, frame) rather than the Revit category, because one floor element has both floor and ceiling faces.
- Glass LT: **element → family type → the Space's DA_GlassOverride → Klar 0.73.** The Space is the one the window is exterior glazing for.
- Simplification per family type overrides the category rule.
- Resolved values are encoded in the material id (`r350` = reflectance 0.35, `g610` = glass LT 0.61), so surfaces with the same value share one Radiance material and the job stays self-describing. Checked on Vejlsøvej: same results as with the BR18 ids.

## 2026-11-25: Heatmap with Revit's analysis display (AVF); results stored in the model; study report

User's decision after the first heatmap test: filled regions did not look good and were slow. The tool is mainly a design tool, so the heatmap is a display, and a report is exported when a study is finished.

- **Results stored in the model:** each analysed Space keeps its point results in Extensible Storage (`QuickDaylightResult`, compact JSON: run id, preset, engine, date, weather file, grid spacing and origin, sensor height, sDA, category, and (column, row, DA ‰) per cell; `StoredResult` in Core, unit tested). Spaces in a run's scope that are not analysed lose their stored result. This lets the heatmap be redrawn after reopening the model, also by colleagues.
- **Heatmap = Analysis Visualization Framework (default).** Per Space, the grid cells are outlined (`CellOutlines`, Core: one patch per connected group of cells, holes kept, 1 mm inset) and turned into thin transient solids; the AVF result is drawn on their top faces at sensor height, so only the cells are coloured and the edge zone stays white. Display style `Dagslys – point DA`: solid colour ranges in the same ten bands as before, no grid or contour lines, Revit's legend. Drawn after the results transaction (in its own transaction if needed).
- **AVF is not saved in the file.** The **Heatmap on/off** button (Results panel) redraws the heatmap in the active plan view from the stored results, or removes it.
- **Filled regions stay** as a Run option, "Heatmap as filled regions … for sheets", **off by default** (setting renamed, so old projects start with it off).
- **Export report** (replaces the Excel-only export): a folder `<project>_dagslys_<date_time>` with `report.html` (disclaimer, date, linked model, presets, true north, metric and categories, colour bands, plan images of the chosen plan views with the heatmap drawn, category views if they exist, results table coloured by category with area, glass area and glass/floor %), the PNGs (`plan_01.png` …, 2400 px, fit to page) and the Excel file. Open in a browser and print to PDF. `HtmlReport` in Core, unit tested.

## 2026-11-25: Phase 3 – plan output and overview

Built as one batch with one Revit test round (user's request: fewer, larger test rounds).

- **Heatmap** (`HeatmapRegions`, Core, unit tested): each sensor point's grid cell (spacing × spacing) gets the band of its point DA; cells of the same band in one Space are merged into **one filled region per band per Space**, traced as outline loops (outer counter-clockwise, holes clockwise; where cells touch only at a corner the tracer turns left, so loops stay simple). Only the grid cells are coloured, so the 0.5 m edge zone stays white, as in the Honeybee plots. Types `DA_00-10` … `DA_90-100` from Setup.
- **Loops are inset by 1 mm** into their region. First Revit test: Revit rejected regions where two cells of a band touch only at a corner, or a hole touches the outer loop at a corner ("curve loops intersect"), and the first failure stopped the whole heatmap. With the inset no two loops share a point (checked against the real Vejlsøvej results: touching corners found without the inset, none with it). A region that still fails is skipped and listed in the result window.
- **Own elements only:** heatmap regions and legend elements are marked with Extensible Storage (`QuickDaylightElement`: kind + Space UniqueId). A run deletes and redraws the regions of the Spaces it ran, and the legend in that view; everything else is left alone.
- **Legend** to the right of the heatmap (15 mm on paper): the disclaimer, "point DA (share of the 4380 brightest hours ≥ 300 lux)", preset, weather file, date, engine, and the ten colour bands as small filled regions with labels. Sizes follow the view scale.
- **Region plane:** filled regions are created at the view's level elevation; if Revit refuses, the view origin height and 0 are tried, and the height that works is kept for that view.
- **Category views:** optional in the Run dialog. A copy of each chosen plan view, named `<view> – Dagslys kategori` (duplicate without detailing, view template removed), with the Space colour scheme `Dagslys – kategori` on `DA_Category`: Passed green, Uncertain yellow, Underperforming red. The scheme is copied from an existing Space colour scheme (Revit's API cannot create one from nothing; the result window says so if the project has none). A colour fill legend and the disclaimer are placed; tags are placed in these views too.
- **Results overview:** all placed Spaces with level, number, name, usage, sDA, category, change since last run, status, preset and last run; sortable columns, filter (category / Excluded / Not run), totals; double-click selects and zooms to the Space.
- **Change since last run:** when a run writes a Space, its previous `DA_Category` and `DA_sDA` are stored in the project settings (Extensible Storage). Shown as "Uncertain → Passed", "+4 points", "new".
- **Excel export:** one row per placed Space: level, number, name, usage, analysis floor area, exterior glass area, glass/floor %, sDA, category, status, preset, engine, last run; header row bold and frozen, autofilter, disclaimer in the last row. Written by a small built-in `.xlsx` writer (Core, unit tested) so the add-in has no Excel/OpenXML dependency that could clash with assemblies loaded in Revit. Glass/floor % is included because it supports the 10 % alternative method.
- **Verify uncertain:** the same flow as Run with the Verify preset (0.25 m grid, `-ab 5 -ad 5000`). Default scope: Spaces whose `DA_Category` is Uncertain; or the selection. Writes `DA_Preset = Verify`.

## 2026-11-25: Phase 2e – Run (Live) in Revit

- **Flow:** Run extracts the model on Revit's thread (≈2 s on Vejlsøvej), shows a start dialog (scope, tags, plan views), writes the job to `%LOCALAPPDATA%\QuickDaylight\jobs` and starts `QuickDaylight.Worker.exe` as a separate process. A **modeless progress window** (with Cancel, which kills the Worker) follows its JSON-lines progress; Revit stays usable. When the Worker exits, an **ExternalEvent** writes the results in one transaction. Only one run at a time.
- **Scope:** all analysable Spaces, or the selected Spaces (selecting Space tags also works), extended to the rest of their merge groups.
- **Written per analysed Space:** `DA_sDA` (integer), `ING_DA_sDA` (tag text, e.g. `55%`), `DA_Category`, `DA_Status = OK`, `DA_LastRun` (ISO 8601 to the minute with offset), `DA_Preset`, `DA_Engine`. Mapping in Core (`ResultParameters`, unit tested).
- **Spaces in scope that are not analysed** get their results **cleared** (no stale sDA on a tag) and `DA_Status = Excluded` (excluded by user / no windows) or `Warning` (not enclosed). The reason is listed in the result window.
- **Merged zones:** Spaces with the same `DA_MergeGroup` are evaluated as one zone: sDA over all their points pooled, written to every Space in the group; the result window also shows each Space's own sDA. Each Space keeps its own grid and 0.5 m edge zone, so the open boundary between merged Spaces loses a 0.5 m strip on each side (v1; a grid on the merged outline is later).
- **Tags are placed after the results are written, and a tag error can no longer roll back the results** (first Revit test: a tag lookup with `OfClass(typeof(SpaceTag))` threw – SpaceTag is not a native class – and the whole transaction was undone). Space tags are found by category `OST_MEPSpaceTags`. The result window lists tags per view.
- **Tag type:** `ING_Tag_Space_2,0_Dagslys` has two types, `Space Name, Number, sDA` and `Space Name, Number, 10pct`. Run places the **sDA** type (by name). A Space that already has a tag of this family in the view (either type) is not tagged again; tags of the other type are left unchanged and counted in the result window.
- **Tags:** the Quick Daylight Space tag is placed at the Space's location point in each chosen plan view on the Space's level, unless that view already has our tag for the Space (other tags are left alone). The chosen views and the "place tags" choice are **stored in the project** (Extensible Storage, JSON on a DataStorage element) and pre-selected next time.
- **Scene granularity – one scene for the whole building per run** (all extracted geometry, all Spaces' points traced together). Benchmark on Vejlsøvej (50 Spaces, 17,505 surfaces, Live, 20-core PC, sky cached):

  | Scenes | Wall time | oconv | rcontrib | sDA vs whole building |
  |---|---|---|---|---|
  | **One for all Spaces** | **6.8 s** | 0.7 s | 5.4 s | – |
  | One per Space, full geometry | 75.5 s | 35.1 s | 19.6 s | mean −0.4, max 10 points (noise) |
  | One per Space, geometry within 15 m | 38.3 s | 12.5 s | 12.5 s | mean +6.0, max 33 points (missing shading) |

  Process start-up and `oconv` per scene dominate small scenes, and Radiance's octree makes a large scene cheap to trace. Cropping is both slower than one scene and biased. Per level would sit between the two and loses shading from other storeys, so it is not offered.

## 2026-11-25: Spaces are the analysis zones; the ARK rooms are optional

After the first test on the Vejlsøvej VENT model (160 Spaces placed by Revit, 116 ARK rooms). **This replaces the room-based parts of the 2c/2d entry below.**

- **Every MEP Space is an analysis zone**, whether or not it has a room in the linked model. The floor outline is the **Space's own finish boundary** (outer loop), the floor level is its level + base offset. The tool should not depend on how the ARK model's rooms are made (user's decision).
- **Windows are assigned to Spaces** by probing 0.5 and 1.0 m on both sides of the glass plane (`ZoneLocator`, Core, unit tested). A Space extends from its floor to the next level above (at least its own height; top storey at least 4 m). Exterior = a Space on one side and nothing on the other. A side inside a room of the linked model without a Space counts as "inside", so a window into an unzoned room is interior glazing, not a window. Interior glazing is reported as one count line.
- **Merge suggestions** use the Spaces' boundary segments: space separation lines in the host, or room separation lines in the link.
- **Sync never changes existing Spaces** (they may belong to the ventilation engineer): no renaming, renumbering, moving, height changes or deletion. It only writes Quick Daylight parameters: `DA_LinkedRoomUid` when a Space without one lies in a room (same level, location inside the room outline; area no longer needs to match when the outline is known), and `DA_Usage = Bolig` when empty.
- **Creating Spaces is optional:** Sync asks "Create N Spaces for rooms without one?" (default Yes in a project without Spaces, No otherwise). New Spaces get the room's name and number and Revit's default height.
- Spaces whose room is gone, or that never had one, are analysed on their own boundary; a stale `DA_LinkedRoomUid` is cleared. Several Spaces in one room are listed (each is analysed separately).
- **Room heights** are no longer checked (the ARK rooms had Revit's default 2.00 m; heights do not enter the analysis).
- **True north comes from the linked ARK model**: its own true north plus the rotation of the link instance. The host's own true north is shown only if it differs. (The VENT host reported 0.0°.)
- Model check and Diagnostics accept any loaded link (rooms not required); links with rooms are offered first. Building geometry still comes from that one link.

## 2026-11-24: Phase 2c/2d – Spaces, extraction, Model check

Built and tested together (one Revit test round). *Partly superseded on 2026-11-25 (see above).*

**Create/Sync Spaces (2c)**
- One MEP Space per **placed and enclosed** room in the linked model. Rooms not placed / not enclosed are listed and skipped.
- Matching logic is in Core (`SpaceSyncPlanner`, unit tested): stored `DA_LinkedRoomUid` first; fallback for Spaces without a valid UniqueId: same level (±0.10 m), location inside the room outline, area within ±10 %, then room number to choose between several. Still more than one candidate → reported as ambiguous and left unchanged (no dialog per room; the brief's "ask the user" is a report line with what to do). If two Spaces claim the same room, the first keeps it.
- On sync: name, number and height follow the room; a Space outside its room is moved to the room's location point; a room moved to another level is reported (delete and re-sync). **Usage, exclude, glass override and merge group are never changed**; `DA_Usage` is set to `Bolig` only when empty.
- Spaces whose room is gone are **kept** (they hold settings), get `DA_Status = Warning` and are listed.
- Levels are matched by elevation (±0.10 m) to existing host levels. Missing levels are reported, not created (copy/monitor them).
- The link must be **Room Bounding**; Sync offers to turn it on in the link type.
- Revit warnings during the batch (not enclosed, duplicate numbers) are suppressed and summarised in the report.
- With several links holding rooms, the user picks one; the choice is remembered for the Revit session.

**Extraction and simplifier v1 (2d)**
- Built from the Revit API on the linked model with its transform (no IFC). Elements in secondary design options, or past/demolished/future in the last phase, are skipped.
- Rule table per `BuiltInCategory` in Core (`SimplifierRules`): walls, floors, roofs, ceilings → **planar faces** (a planar face with one loop = one polygon; faces with holes, e.g. walls with window openings, are triangulated); structural framing and columns → **box**, dropped below 0.3 m; windows, doors, curtain panels → **glazing**; everything else excluded (furniture, casework, plumbing, generic models, stairs, **railings in v1**, mullions).
- Materials: slab/roof faces up → floor 0.20, down → ceiling 0.70, edges → exterior wall 0.50; ceilings 0.70; walls 0.50 (interior/exterior by wall function); structure 0.50; frames 0.70. Coplanar merging is not done in v1.
- **Glazing** (`WindowBuilder`, unit tested): the family geometry is replaced by glass pane(s) in the plane of the largest glass face plus a frame (0.70) covering the rest of the element's extent in that plane. Both sides of a pane (and double glazing within 0.10 m) count once; separate sashes stay separate panes. No glass material found → frame factor 0.8. Reveals come from the wall's own cut geometry. Works for skylights (any plane orientation). Glass = material class "Glass", name containing "glas", or transparency ≥ 50 %. Opaque doors → closed panel 0.50; opaque curtain panels → panel 0.50.
- **Exterior glazing per room:** `FromRoom`/`ToRoom` (last phase) where one side is a room and the other is outside; otherwise rooms found at points 0.5 and 1.0 m either side of the glass (curtain panels, skylights). Interior glazing (rooms on both sides) does not count. Rooms with no exterior glazing are **excluded – no windows**.
- **Merge suggestions:** rooms sharing a room separation line on their boundary; chains become one group named by room numbers (e.g. `1.01+1.02`). Model check can write them to `DA_MergeGroup` in one step. (Pooling merged zones in the run comes in 2e.)
- Floor outline = the room's finish boundary, outer loop only (inner loops such as columns are ignored in v1). Floor level = room level + base offset. Height check uses the room's unbounded height (< 2.2 m or > 8 m is reported); ceiling/slab detection is later.
- **North:** `NorthAngleDegrees = −ProjectPosition.Angle` of the host's active location (Revit's angle is from true north to project north). **To verify in Revit** on a model with a known true north.
- **Diagnostics export** writes `job.json` (a complete Worker job: surfaces + analysable Spaces), `modelcheck.json` and `modelcheck.txt` to `%LOCALAPPDATA%\QuickDaylight\diagnostics\<time>_<project>`. The job can be run offline with `QuickDaylight.Worker --job job.json`.

## 2026-11-24: Phase 2b – the Space tag reads ING_DA_sDA

- `ING_Tag_Space_2,0_Dagslys.rfa` shows **`ING_DA_sDA`** and **`ING_DA_10pct`**, not `DA tag`. Both come from the company file `K:\CAD\Revit\Revit 2024\05_Development\CLD\ING_SharedParameters.txt` (group "Daylight", TEXT):
  - `ING_DA_sDA` `166bc3ef-96e4-49d0-8290-6f65fcf4fb23`: **the add-in writes the tag text here** (e.g. `55%`).
  - `ING_DA_10pct` `34e5c0d6-caba-497c-b971-2cf24da11ff2`: result of the alternative method (BR18 glass area rule). Added to Spaces; **not written by the add-in**.
- They are copied into the bundled shared parameter file with the same name, GUID and type, so projects that already use the company file get the same parameter.
- **`DA tag` and `DA number` are removed** from the bundled shared parameter file (user's decision: the old room tag parameters only confuse). Setup does not touch them in projects that already have them. This replaces the earlier "DA tag is written" mapping.
- The tag check looks at the family's `SharedParameterElement`s (where label parameters live in a tag family) as well as its family parameters, and lists what it found if the tag parameter is missing.

## 2026-11-24: Phase 2b – Setup

- **Parameter list in Core:** `ParameterSchema` (Core/Output) is the single list of names, GUIDs and types. A unit test checks that `resources/Dagslysberegning_shared_parameters.txt` matches it exactly.
- **Shared parameter file:** the 11 `DA_*` parameters from brief 8.1 were added with new fixed GUIDs in a new group **"Quick Daylight"**. The file is still UTF-16 LE with BOM, like Revit writes it. Types: `DA_sDA` INTEGER, `DA_Exclude` YESNO, the rest TEXT.
- **Binding:** Setup points Revit at the bundled file only while it reads the definitions, then restores the user's own shared parameter file setting (also on errors). All parameters are **instance** parameters on **MEP Spaces**, in the parameter group *Analysis Results*. If a project already has one of the parameters on other categories, Spaces are added to the existing binding.
- **Conflicts are reported, not fixed:** a different parameter with the same name, or a type parameter with our GUID, gives a warning and is left alone.
- **Filled region types:** `DA_00-10` … `DA_90-100` = **10 bands** (the brief says "11 bands" but the names give 10; to confirm). Created by duplicating any existing filled region type: solid fill found by property (not by its language-dependent name), band colour, no background, not masking, line weight 1. Existing types with these names are left unchanged, so users can adjust colours. **Colours are provisional** (blue → yellow → red) until the current legend's colours are supplied.
- **Space tag:** loaded only if no family with its name is in the project (never overwritten). After loading, Setup opens the family and checks that it uses the tag parameter (`ING_DA_sDA`, by GUID), and warns if not.
- **Re-running Setup** is safe: everything is checked first, and only missing items are added. One undo step.

## 2026-11-24: Phase 2a – add-in skeleton

- **Revit API references:** NuGet `Nice3point.Revit.Api.RevitAPI` / `RevitAPIUI`, the **oldest release of each year** (2025.0.2, 2026.0.4), with `ExcludeAssets="runtime"` so Revit's own DLLs are never copied. Building against the oldest update keeps the add-in from using API that only exists in later updates. CI builds both years without Revit installed.
- **Build configurations:** `Debug`/`Release` = Revit 2025 (what the solution and CI build); `Debug R25`/`Release R25`, `Debug R26`/`Release R26` select the year. The year is also a compile constant (`REVIT2025`, `REVIT2026`).
- **Package layout:** the add-in folder holds the add-in DLLs, `resources` (shared parameter file, Space tag), `Worker` (worker exe + `weather\DRY_2001-2010.epw`) and `bin\radiance`. The Worker finds Radiance by searching upwards from its own folder, so the same layout works for the installer.
- **Local deploy:** Debug builds copy the package to `%APPDATA%\Autodesk\Revit\Addins\<year>\QuickDaylight` and the manifest to `…\Addins\<year>`. Skipped on CI (`CI=true`) and in Release builds. Revit must be closed for the copy to replace loaded files, and restarted to load changes.
- **Ribbon icons:** generated in code (coloured square with a short glyph), so no image files for now.

## 2026-11-24: Phase 2 planning

- **Space tag:** the add-in uses `resources/ING_Tag_Space_2,0_Dagslys.rfa` (Space Tags category), not `Room_tag_DA.rfa` (a room tag cannot tag MEP Spaces). It reads `ING_DA_sDA` (confirmed in Revit, see above).
- **Plan views:** the user selects which existing plan views to use for tags (and later heatmaps). The add-in does not create its own views. The selection is stored in the project.
- **Analysis model source:** built directly from the Revit API (element geometry of the linked model, with the link transform), not via IFC export. Reasons: no export step per run; room ↔ window relations (`FromRoom`/`ToRoom`, hosts), `UniqueId`s, categories, materials and room boundaries are available directly; geometry can be cached per family type. The Revit layer converts what it reads into a Revit-free analysis model (JSON, in Core), and the simplifier and scene writer work on that, so they are unit tested without Revit.

## 2026-11-24: Phase 1 – core calculation

- **Radiance version:** 6.0.3 (LBNL release `rad6R0P3`, Windows zip), pinned with SHA256 in `tools/fetch-binaries.ps1`. The binaries report themselves as "6.1a 2026-11-20"; that is what LBNL ships in the 6.0.3 package. Programs need `RAYPATH` to include `bin/radiance/lib`; the engine sets it per process.
- **Live preset tuned to `-ab 4 -ad 1024 -lw 2e-4`** (brief's starting point was `-ab 2 -ad 1024 -lw 1e-3`). Shoebox, 5 runs each, 0.5 m grid unless noted:

  | Parameters | sDA runs | Mean | rcontrib |
  |---|---|---|---|
  | `-ab 2 -ad 1024 -lw 1e-3` (brief) | 62 60 65 60 60 | 61 | 0.07 s |
  | `-ab 3 -ad 1024 -lw 5e-4` | 77 73 70 70 72 | 72 | 0.09 s |
  | **`-ab 4 -ad 1024 -lw 2e-4`** | 78 80 80 77 75 | **78** | 0.12 s |
  | `-ab 5 -ad 1024 -lw 2e-4` | 85 82 78 78 83 | 81 | 0.15 s |
  | `-ab 5 -ad 2048 -lw 1e-4` | 83 85 82 82 82 | 83 | 0.21 s |
  | Verify `-ab 5 -ad 5000 -lw 2e-4`, 0.25 m | 81 80 81 81 82 | 81 | 0.53 s |
  | Reference `-ab 7 -ad 20000 -lw 1e-5`, 0.25 m | 85, 86 (ab 8) | ~85 | 6–8 s |

  `-ab 2` misses most of the light reflected to the back of the room (about 20 points below Verify). The chosen setting is about 3 points below Verify, so Live tends to be conservative (few false passes), at ~1.7× the cost of `-ab 2`. **Re-tune on the validation projects in phase 2** (one shoebox is not enough). Run-to-run noise on a 60-point grid is ±3 points (one point = 1.7 points of sDA).
- **Glass:** Radiance `glass` (Fresnel reflection ≈ 0.08), not a `BRTDfunc` with fixed 0.15 reflectance. A setting comes with the material layers in phase 2.
- **Sky:** `gendaymtx -m 1 -O1` (Reinhart MF:1, 145 patches + ground, visible radiation) from a `.wea` written in C#, for all 8760 hours; the 4380 hours are picked afterwards. Illuminance = 179 × (0.265 R + 0.670 G + 0.065 B). Cached in `%LOCALAPPDATA%\QuickDaylight\cache\sky` per EPW content, selected hours, north angle and ground reflectance.
- **Ground — OPEN, user to decide:** most reference projects used Honeybee's default 0.20, but 0.10 (BR18) is probably correct. 0.20 stays the default until decided.
- **Ground:** the sky's ground hemisphere (implicit ground plane below the horizon) uses reflectance **0.20** via `gendaymtx -g`, matching Honeybee's default sky matrix. The verified Honeybee calculations normally have no terrain defined and rely on this default plane. BR18's 0.10 for natural surroundings applies only to terrain that is modelled explicitly. Configurable per job (`groundReflectance`). (Changed from 0.10 on the user's information.) Effect on the shoebox: Live 75–77 % → 87 %, Verify 80–84 % → 88–90 %. The Live tuning table above was measured with 0.10; Live still sits a few points below Verify.
- **North:** `northAngleDegrees` = angle from project north (+Y) to true north, counter-clockwise positive. Applied as `gendaymtx -r <angle>` (verified: `-r 90` moves the noon sun from −Y to +X). Geometry is not rotated.
- **Daylight coefficients:** `rcontrib -I+ -faf … -e MF:1 -f reinhart.cal -b rbin -bn Nrbins -m sky_glow` with a uniform glow over the full sphere. Scenes are grey, so the three channels are equal; the mean is used.
- **Hour selection ties:** broken by hour index (earlier first), so the result is always exactly 4380 hours. If any hour lacks illuminance data, the whole file is ranked by irradiance.
- **Rounding and categories:** sDA is rounded half away from zero to an integer, and the category uses that integer (59.5 % → 60 % → Passed), so label and colour always agree. Bands: 0–39 Underperforming, 40–59 Uncertain, 60–100 Passed.
- **Sensor grid:** cell centres on a grid aligned to the floor's bounding box; a point is kept if inside the floor and ≥ edge offset (0.5 m) from every boundary edge. Each point keeps its column/row for heatmaps.
- **Scene granularity:** phase 1 uses one scene per job; all spaces' points are traced together. The per-Space vs per-level benchmark is phase 2.
- **Runner location:** the end-to-end runner (`AnalysisRunner`) lives in `QuickDaylight.Radiance` so it can be tested; the Worker exe is a thin CLI. Progress is JSON lines on stdout.

## 2026-11-24: Bundled weather file and provided resources

- **Weather file is bundled.** `resources/weather/DRY_2001-2010.epw` (Danish reference year, DMI) is committed and shipped with the add-in and worker as the default weather file. This replaces the brief's "don't commit it". Reason: the repository is private and the tool stays inside INGENIØR'NE, so this is internal use. **Do not distribute the installer or repository outside the company** without checking DMI's terms. Users can still pick another EPW in settings (stored per user).
- The EPW has 8760 hourly rows; global horizontal illuminance is non-zero in 4803 hours, so the default ranking key (illuminance) is well defined for the 4380-hour selection.
- The file is stored byte-for-byte (`.gitattributes`: `-text`). The worker copies it to `<output>/weather/`.
- *(Superseded: `DA tag` and `DA number` were removed in phase 2b.)* **Shared parameter file** `resources/Dagslysberegning_shared_parameters.txt` (UTF-16, kept binary in git) held only two parameters in group "Room tag parameter":
  - `DA tag` (TEXT) `4ef01154-aa29-4dc0-9b81-89ed5498b49d`
  - `DA number` (NUMBER) `d0f5de76-9517-4090-99e9-90507b6b4311`

  **Mapping (confirmed by the user):**
  - `DA tag` is the text that `Room_tag_DA.rfa` reads, e.g. `55%`. The add-in writes it on every run (sDA as an integer + `%`), keeping the existing GUID.
  - `DA number` is the old raw sDA value and is no longer really used. The add-in does **not** write it; it stays in the file so older projects still load. `DA_sDA` (integer) is the new value field.
  - The other `DA_*` parameters from brief section 8.1 are added to this file with new GUIDs in phase 2.

## 2026-11-24: Phase 0 setup

- **Repository name:** `Christian-Degn/early-stage-daylight-analysis` (private), not `QuickDaylight` as suggested in the brief. The repository already existed. Projects and namespaces still use `QuickDaylight`.
- **SDK:** `global.json` pins .NET SDK 8.0.400 with `rollForward: latestFeature`, matching the .NET 8 target that Revit 2025 needs.
- **Solution format:** classic `QuickDaylight.sln`, because the .NET 8 SDK cannot read `.slnx`.
- **Revit and Preview projects:** not in the solution yet. They are added in phase 2 (Revit) and phase 4 (Preview), once the Revit API references and WebView2 setup are in place, so CI stays green until then. (Revit project added in phase 2a.)
- **Test framework:** xUnit. Radiance tests use `[RadianceFact]`, which skips the test when the Radiance binaries are missing (as on CI).
- **Shared build settings:** `Directory.Build.props` sets net8.0, nullable and warnings as errors for all projects.
