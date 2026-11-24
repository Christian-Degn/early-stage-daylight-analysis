# Decisions

Decisions not covered by `docs/BRIEF.md`, newest first. Each entry: date, decision, reason.

## 2026-11-24: Bundled weather file and provided resources

- **Weather file is bundled.** `resources/weather/DRY_2001-2010.epw` (Danish reference year, DMI) is committed and shipped with the add-in and worker as the default weather file. This replaces the brief's "don't commit it". Reason: the repository is private and the tool stays inside INGENIØR'NE, so this is internal use. **Do not distribute the installer or repository outside the company** without checking DMI's terms. Users can still pick another EPW in settings (stored per user).
- The EPW has 8760 hourly rows; global horizontal illuminance is non-zero in 4803 hours, so the default ranking key (illuminance) is well defined for the 4380-hour selection.
- The file is stored byte-for-byte (`.gitattributes`: `-text`). The worker copies it to `<output>/weather/`.
- **Shared parameter file** `resources/Dagslysberegning_shared_parameters.txt` (UTF-16, kept binary in git) holds only two parameters in group "Room tag parameter":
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
- **Revit and Preview projects:** not in the solution yet. They are added in phase 2 (Revit) and phase 4 (Preview), once the Revit API references and WebView2 setup are in place, so CI stays green until then.
- **Test framework:** xUnit. Radiance tests use `[RadianceFact]`, which skips the test when the Radiance binaries are missing (as on CI).
- **Shared build settings:** `Directory.Build.props` sets net8.0, nullable and warnings as errors for all projects.
