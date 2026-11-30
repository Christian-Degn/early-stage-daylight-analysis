# Plan: one window, design mode in the ARK model

Status (2026-11-30): steps 1–2 tested, step 3 implemented and awaiting a Revit test.

## Goals

- One ribbon button opens one window. A new user should not need to know what "Setup" or "Model check" does.
- The tool is first of all a **design tool**: run, look, change the design, run again, compare.
- It must work in a **VENT/MEP model** (Spaces, linked ARK model) and **directly in an ARK model** (Rooms), and in the ARK model it must **not change the model**.

## Window

- **Modal** window (Revit is blocked while it is open). Workflow: open → run → view → close → change the design in Revit → open → run again → compare. Modal is more robust and much less code than a window that stays open (no requests queued for Revit's idle time, no stale data, no project closed under the window). The analysis still runs in a separate process, so the window stays responsive and shows progress.
- **Ribbon:** one button "Dagslys" (plus About).
- **Viewport** switches between **3D** (the analysis model, today's Preview) and **2D plan** (one level: room outlines, heatmap, sDA per room, windows).
- **Tabs** beside the viewport:
  - **Model:** source model (link or this model), north, materials and glass (today's Preview editing), warnings (today's Model check, summarised).
  - **Analysis:** settings template, settings, Run.
  - **Results:** plan and table, change since the previous run, run history.
  - **Documentation:** write results to Spaces, tags and heatmap in Revit views, category views, report export. Only here does the tool change the model.
- **Setup and Create/Sync Spaces run automatically** before the first analysis in a VENT model; they only show something if there is a problem. In an ARK model there is nothing to set up.

## Settings templates

- **Early stage** (default) and **Documentation**.
- Picking a template fills in its values: grid spacing, `-ab`, `-ad`, `-lw`, edge zone, threshold, ground reflectance. Each value can then be changed on its own (e.g. `-ab 3 → 5`) without the others changing; a marker shows "modified from template".
- The choice and any changes are saved per model (VENT: in the project; ARK: in the local store, see below).
- **Documentation must be calibrated** against Grasshopper/Honeybee and LightStanza results on the reference projects (Viby Bakke, Real Bright II, 2025.396).

## Level and room selection

- Choosing a level in the 2D view selects **which rooms/Spaces are analysed: those on that level**. The whole building is still the geometry (other storeys and wings shade).
- In the plan, rooms can be selected interactively (click, Ctrl-click, rectangle, Esc) and **Run selected** analyses only those (≈1.5 s per room inside the window after the first run; ≈3–4 s for the first, which includes reading the model).
- The legend can select by result (e.g. "all Uncertain") and run them with the Documentation template (replaces "Verify uncertain").
- Each level's results are kept; switching back to a level shows its heatmap and sDA at once. Each room keeps its latest result with date and settings, so a level can mix rooms from different runs; the plan shows which.

## ARK model: design mode, model stays clean

- **Zones = the Rooms of the open model; geometry = the open model itself** (no link). Everything else (grid, Radiance, heatmap, report) is the same as for Spaces.
- **Nothing is written to the model:** no parameters, no tags, no Extensible Storage. Results are shown in the window only. Material/glass overrides and settings live in the local store.
- Live studies: the architect changes a window, opens the window again and re-runs the selected rooms.

## Local result store (no data in the model)

- Folder `%LOCALAPPDATA%\QuickDaylight\projects\<model key>\`. The model key comes from the model's internal project id (ProjectInformation UniqueId) plus its path, so "Save As" or a copy still finds earlier results; nothing is written to the model to identify it.
- Per run: date, settings, level, and per room (by UniqueId) sDA, category and point results (compact; ≈50–150 KB for 50 rooms).
- **Comparison:** each room shows the change since its previous run ("D.1.06: 47 % → 58 % (+11)"). Runs can be named ("Option A – larger window") to compare design options.
- If the model changed after a run, its results are still shown, marked "from earlier run".
- **Retention:** the latest result per room is always kept; the last 20 runs per model are kept automatically, older ones are deleted when the add-in starts; named runs are kept until deleted. A "Manage results" list shows runs with date, level and size, with delete.
- Results are on the user's PC only (fine for a design tool). The store could later be placed in the project folder to share it.

## VENT model

- Same window and workflow; results are kept in the local store first.
- "Write to model" in the Documentation tab writes the Space parameters, tags, heatmap (AVF or filled regions), category views and the report, as today.

## Order of work (proposal)

1. Local result store + level-based runs (works for VENT today).
2. The window: 3D/2D viewport, tabs, templates; fold today's buttons into it.
3. ARK mode (Rooms, this model as geometry, nothing written).
4. Implement the Phase 5 Accelerad/OptiX backend (prioritised on 2026-11-30).
5. Calibrate the Documentation template on the reference projects.
