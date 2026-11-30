# UiPreview

Renders the Dagslys window look to PNG **without Revit**: the real `PlanView` and `Theme` from the add-in, with
the header, tab strip and a few panel controls around them. Use it to check UI changes before asking the user to
test in Revit. Windows only (WPF); not part of the solution or CI.

Inputs come from the user's PC and must not be committed (client data):

- `--job`: a Diagnostics export, `%LOCALAPPDATA%\QuickDaylight\diagnostics\<export>\job.json` (Spaces and surfaces);
- `--latest`: optional, a result store's `%LOCALAPPDATA%\QuickDaylight\projects\<model key>\latest.json` (heatmap);
- `--rooms`: optional name prefix, to show only some rooms (e.g. `D.`), as when only a few were analysed;
- `--z`: cut height above the lowest floor, default 1.0 m.

```powershell
dotnet run --project tools/UiPreview -- --job "$env:LOCALAPPDATA\QuickDaylight\diagnostics\<export>\job.json" --latest "$env:LOCALAPPDATA\QuickDaylight\projects\<key>\latest.json" --out "$env:TEMP\dagslys.png"
```

It writes `dagslys.png` (heatmap mode) and `dagslys-category.png` (category mode). All results count as current;
counted-window symbols are not drawn (that needs the Revit extraction).
