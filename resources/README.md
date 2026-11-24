# Resources

Files that ship with the add-in:

- `Dagslysberegning_shared_parameters.txt`: shared parameter file (UTF-16). Holds `DA tag`, `DA number` (legacy) and the `DA_*` parameters. Must match `ParameterSchema` in Core; a unit test checks this.
- `ING_Tag_Space_2,0_Dagslys.rfa`: **Space tag** (category Space Tags, saved in Revit 2024) showing name, number and sDA % from `DA tag`. This is the tag the add-in loads and places.
- `Room_tag_DA.rfa`: the older room tag. Kept for reference; it cannot tag MEP Spaces.
- `weather/DRY_2001-2010.epw`: Danish reference year (DMI), the default weather file. **Internal use at INGENIØR'NE only; do not distribute outside the company.**
- Default material and simplifier rule JSON (phase 1–2).
