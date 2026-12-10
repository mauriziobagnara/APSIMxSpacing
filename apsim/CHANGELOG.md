# Spacing.Tool2 / Spacing.Core changelog

Newest first. The current version is in `VERSION`. The interface used by rSpacing is described in `RSPACING_INTEGRATION.md`.

## 0.09.10

### Fix (December 2026): every run starts from an empty results database

Before each run, `SimulationRunner` now deletes the scenario's results database left by an earlier run (`.db`, `.db-wal`, `.db-shm` next to the `.apsimx`). A leftover database, for example from an interrupted run, could be read together with the new results and double them: this happened once in the T05 integration test (180 kg N/ha of mineral fertiliser reported as 360). If an old file cannot be deleted, for example because it is open in another program, the run stops with a clear error instead of reading old results.

**Build:** rebuild the solution; one file changed (`src/Spacing.Core/Simulation/SimulationRunner.cs`), no package, reference or framework change. Results of normal runs are unchanged.

Rotation options: repeated crops, sowing rules and fixed sowing dates, scheduled irrigation, residue removal, cover crops, intercrops, perennials, configurable outputs. Tool2 still reads only the `Soil` section of a run specification.

**Build:** rebuild the full solution in Visual Studio 2026 (`spacing.sln`). No package, reference or framework change, and no new file.


**Compatibility:** a request without the new fields gives the same simulation as 0.09.09. On the five-year request and on the 0.09.09 management-events request:
- `crop_summary` is byte-identical;
- `Report` and the daily output are identical apart from two new columns, `RotationSlot` (Report) and `ResidueRemoved_kgha` (daily);
- yields are identical to the last digit.

**One intended numeric change.** The old per-crop managers received N doses and irrigation parameters as text rounded to 0.1 kg N/ha, 0.1 mm or 0.01. The Rotation manager now applies the exact requested values: for example 40.25 kg N/ha instead of 40.3.
- Requests with values at that precision give identical results: T06, T07 and 18 of the 51 T08 runs.
- The other T08 runs (LHS doses) differ by at most 1.7 % on a single harvest yield.


### Structural change: one Rotation manager does all field management

Up to 0.09.09, fertilisation and automatic irrigation were separate managers for each crop (`Fertilise_{Crop}_*`, `Irrigate_{Crop}`), triggered by the crop name. With the same crop twice in a sequence, those managers could not tell the slots apart.

Now the `Rotation` manager does everything slot by slot: sowing, organic inputs, tillage, fertilisation, automatic and scheduled irrigation, terminations, residue removal and harvests. It always knows which slot occupies the field.

The order of operations within a day is unchanged, which is why the existing requests give identical results:
1. organic inputs and tillage, then sowing;
2. fertiliser and irrigation on the sowing day after sowing;
3. on other days, scheduled operations first, then automatic irrigation.

### 1. Same crop more than once in a rotation

`crops` may repeat a crop, e.g. Wheat → Oats → Maize → Wheat. Each entry is a slot with its own management.

**Cultivars:** there is one APSIM `Plant` node per crop model. When slots of the same crop use different cultivars or `parameter_overrides`, extra cultivar nodes are created: `{Crop}_cal`, `{Crop}_cal2`, and so on. Calibration overrides apply to every slot of that crop.

**Outputs:**
- the harvest Report has a new column `RotationSlot` (1-based);
- the daily output gets the slot from `RotationCrop` and the dates;
- the yields in `result.json` remain a mean per crop model;
- `crop_summary` has one row per crop period.

### 2. Sowing conditions and fixed sowing date

- **`management.sowing_date`** (`d-mmm`): the crop is sown on that day, the first one after the previous slot has ended. No window and no conditions apply.
- **`management.sowing_rule`**: conditions checked on each day of the window. A value of 0 disables the criterion.

  | Field | Meaning |
  |---|---|
  | `min_esw_mm` | minimum extractable soil water (SW − LL15) in the top `esw_depth_mm` (0 = whole profile) |
  | `min_rain_mm` | minimum rain over the last `rain_days` days, today included |
  | `min_soil_temp_c` | minimum mean temperature of the top soil layer over the previous `temp_days` days (CERES soil temperature model) |
  | `sow_at_window_end` | if `true`, sow on the last day of the window even when the conditions were never met; otherwise sowing moves to next year's window |

  The sowing message in the APSIM summary records the values found, e.g. *"ESW 304 mm rain 16 mm/5 d soil temperature 13.6 °C/5 d"*.

### 3. Irrigation on a fixed schedule

New **`management.irrigation_schedule`**: a list of `{ "amount_mm", "trigger", "date", "days", "stage" }`.
- Triggers: `Date`, `DaysAfterSowing`, `Stage`, `Sowing` and `DaysAfterPreviousHarvest`.
- It can be combined with automatic irrigation (`auto_irrigate`).
- Calendar dates (`Date`) apply only while the crop is in the field. The same rule now covers fertiliser applications with a `Date` trigger, as in 0.09.09.

`split_fertiliser` also accepts `DaysAfterPreviousHarvest`, with `days` (or `days_after_sowing`), so that fertiliser can be applied before sowing.

### 4. Residue removal, cover crops, intercrops, perennials

- **`residue_removal`** (per crop): `{ "fraction": 0–1, "method": "removal" | "burn" }`.
  - When the slot ends, after harvest, that fraction of all surface residue is removed. The new daily column `ResidueRemoved_kgha` records it.
  - APSIM has no separate burning model: with both methods, the C and N removed leave the system.
- **`termination`** (per crop, for cover crops): `{ "trigger": "Date" | "DaysAfterSowing" | "Stage", "date", "days", "stage" }`.
  - The crop is ended with `EndCrop` and not harvested, so its biomass stays in the field as residue. `EndReason = terminated`.
  - These rows do not enter the mean yields.
- **`intercrop`** (per crop): a list of `{ "name", "cultivar", "sowing_density", "sowing_depth", "row_spacing", "parameter_overrides" }`.
  - The listed crops are sown with the main crop, and each ends on its own. The slot ends when all have ended.
  - Every crop in a slot must be a different APSIM model.
  - The slot's fertiliser, irrigation, tillage and organic inputs apply to the whole field. `Stage` triggers refer to the main crop.
- **`perennial`** (per crop): `{ "years", "harvest_date" }`.
  - The crop stays in the field for `years` years.
  - Every year on `harvest_date` the harvested organ is removed and the harvest is reported (`EndReason = harvested`). The organ is `Grain`, or the first reproductive organ, e.g. Grapevine `Berry`. `Plant.Harvest()` is not called: it moves the phenology to its end stage, and in a test this crashed the Grapevine model the next day.
  - After `years` years the crop is ended (`EndReason = perennial_end`), and that row is excluded from the mean yields.
  - The stall and maximum-days checks do not apply.

### 5. Configurable outputs

New top-level **`report`** object:

| Field | Effect |
|---|---|
| `harvest_variables` | added to the harvest Report |
| `daily_variables` | added to the daily report |
| `daily_exclude` | default daily variables to drop, by alias or expression (e.g. `"VP_hPa"`) |
| `daily_event` | e.g. `"[Clock].EndOfMonth"`; default `"[Clock].EndOfDay"`. With any event other than daily, `crop_summary` cannot be built |

- Variables use the APSIM Report syntax, e.g. `"[Wheat].Grain.N * 10 as Wheat_GrainN_kgha"`.
- An invalid variable stops the APSIM run with exit code 2 and the APSIM message.

**Also:** the per-crop report columns are created only for organs the crop model has. Grapevine has no `Grain` organ, so its yield column `{Crop}_GrainYield_kgha` uses `Berry`. Before, a crop without these organs made the report fail.

### Problem found and fixed during development: the APSIM file converter

The generated `.apsimx` declares version 168, so APSIM runs every file converter up to its current version (201) when it loads the file.

One converter (`UpgradeToVersion186`) renames quoted strings in the code of any manager that mentions Wheat, e.g. `"Flowering"` → `"Anthesis"` and `"FlagLeaf"` → `"FlagLeafAppearance"`. Because the Rotation manager names every crop, a Maize stage written in its code became a Wheat stage, and the run failed.

Stage names are therefore passed as manager parameters (`OpStages`, `TermStages`), which the converter does not touch. The 0.09.09 stage-triggered fertilisation was not affected, because it already passed the stage name as a parameter.

### Cultivar check and default cultivars

- **Cultivar check.** Tool2 now checks that the base cultivar of every crop exists in the APSIM resource of that crop before it builds the simulation. A missing cultivar stops the run with exit code 3 and the message `<Crop>: cultivar '<name>' non definito nella risorsa APSIM della coltura.` Before, APSIM failed later with exit 2.
- **Default cultivars.** Soybean now defaults to `Generic_MG1` and Grapevine to `SauvignonBlanc`. The old defaults were `Baxters_Black` and `Cabernet_Sauvignon`, which are not cultivars of the APSIM resources.
- Files changed: `src/Spacing.Core/Simulation/CultivarLibrary.cs` (`CultivarLibrary.Exists`) and `src/Spacing.Core/Simulation/RotationBuilder.cs` (check in `BuildMembers`, new defaults).
- A request with an unknown cultivar gives exit 3.

## 0.09.09

Management events independent of sowing.

**Build:** rebuild the full solution in Visual Studio 2026 (`spacing.sln`). No package, reference or framework change. One new source file, `Spacing.Core/Simulation/ApsimResources.cs`; the SDK-style project picks it up automatically.


**Compatibility:** a request without the new fields gives the same simulation as 0.09.08. On the five-year Soybean–Wheat–Maize request, the harvest report and `crop_summary` are byte-identical, and the daily output differs only by the new column `FertMineralN_kgNha` (see section 2). rSpacing 0.10.07 works unchanged; rSpacing 0.10.08 exposes the new fields.

### New: `ApsimResources`

Validates request values against the APSIM `Models.dll` actually used, so mistakes are caught before the run (exit code 3):
- fertiliser types and their N fraction (`Fertiliser` resource);
- residue types and their carbon fraction (`SurfaceOrganicMatter` resource);
- phenological stage names of each crop (`Phenology` phases of the crop resource).

### 1. Initial surface residue as input

Before: the field always started with 500 kg/ha of wheat stubble, C:N 80.

Now: an optional top-level `surface_residue` object, with `name`, `type`, `mass_kg_ha`, `cn_ratio`, `standing_fraction` and `cp_ratio`. Missing fields keep the old values. `type` must be an APSIM residue type.

### 2. Fertilisation by date and stage, with depth and any N fertiliser

Before: N could only be applied at sowing or N days after sowing. The basal dose was always `UreaN`, at the surface, and the product amount was taken as kg N/ha.

Now:
- **`split_fertiliser[].trigger`** also accepts:
  - `Date`, with `date` in `d-mmm` (e.g. `"1-mar"`);
  - `Stage`, with `stage`, an APSIM stage name such as Wheat `FlagLeafAppearance`.

  Both apply once per season, only while the crop is in the field. A stage application happens on the first day after the stage is reached. An application whose trigger is never reached is skipped, with a warning in the APSIM summary.
- **`split_fertiliser[].depth_mm`**, plus `basal_fertiliser_type` and `basal_fertiliser_depth_mm` for the sowing dose.
- **Doses stay in kg N/ha for every type.** Tool2 passes APSIM `dose / N fraction` of product. For example, 50 kg N/ha as `DAP` (18 % N) becomes 277.8 kg/ha of product.

  Types available in this APSIM build: `NO3N`, `NH4N`, `NH4NO3N`, `UAN_N`, `UreaN`, `UreaNO3` and `NH4SO4N` (N fraction 1), `UreaGranular` (0.46), `DAP` (0.18) and `MAP` (0.11). Types without N, such as `RockP`, are rejected.
- **New daily column `FertMineralN_kgNha`:** the mineral N actually applied. `FertN_kgNha` (`[Fertiliser].NitrogenApplied`) is the product amount, so it equals N only for types with an N fraction of 1.

### 3. Organic inputs of any type, at any time

Before: only `manure`, only on the sowing day.

Now:
- `organic_residue_type` accepts any APSIM residue type. Applied mass = N × C:N ÷ the carbon fraction of that type, e.g. `manure` and `fym` 0.08, `cm` 0.277, crop residues 0.4.
- New per-crop list `organic_applications`. Each entry has `amount_kg_n_ha`, `residue_type`, `cn_ratio` and a `trigger`:
  - `Sowing`;
  - `DaysAfterSowing` (`days`);
  - `Date` (`date`);
  - `DaysAfterPreviousHarvest` (`days` after the end of the previous crop, or after the start of the simulation for the first crop).
- `nitrogen_organic_kg_ha` is still applied at sowing and is added to the list, unless the list already has a `Sowing` entry. This is the same rule as for mineral N.

### 4. Tillage independent of sowing

Before: one tillage operation on the sowing day.

Now: an optional per-crop list `tillage_operations`. Each entry has a `type` (conventional, minimum or no-till), optional overrides `incorporation_fraction`, `depth_mm`, `cn_reduction` and `cn_rain`, and the same triggers as organic inputs. For example, autumn ploughing on `"15-nov"` before a spring crop.

The list replaces the sowing-day `tillage_type`. An empty list means no tillage. Without the list, behaviour is unchanged.

**Season of an operation.** An operation belongs to the crop it is listed under. Its season runs from the end of the previous crop to the end of this crop, so it can fall in the fallow before sowing or during the crop. On the same day, organic inputs come before tillage. An operation not executed by the end of the crop is reported as a warning.

Both organic inputs and tillage operations are now carried out by the `Rotation` manager from one list of operations. Without the new lists, that list holds exactly the 0.09.08 operations: organic input, then tillage on the sowing day, with the same messages.

### Left for a later version

- the same crop twice in a rotation;
- sowing rules on soil or weather conditions, or a fixed date;
- irrigation on a fixed schedule;
- residue removal, cover crops, intercrops and perennials;
- configurable report variables;
- using the run-spec `Rotation` and `Management` sections.

## 0.09.08

Crop-end handling, exit codes and validation.

**Build:** rebuild the full solution in Visual Studio 2026 (`spacing.sln`). No package, reference or framework change. Same 10 warnings as 0.09.05.


### 1. EndCrop after harvest

Problem: some crop models end the crop themselves at harvest (for example Sorghum). The 0.09.07 rotation manager then called `EndCrop()` a second time, and the run stopped with *"EndCrop method called when no crop is planted"*.

Fix: `Harvest()` and `EndCrop()` are now called only while the crop is still alive.

### 2. Exit code reflects the outcome

Problem: up to 0.09.07, Tool2 exited with 0 even when the APSIM simulation failed. An invalid request ended in an unhandled exception with a stack trace.

Fix — new exit codes:
- `0`: success.
- `2`: APSIM simulation failed (`result.json` holds `success = false` and the error).
- `3`: invalid request or unexpected error, reported as one `ERRORE: …` line on stderr.

### 3. Unknown fertiliser triggers rejected

Problem: a trigger other than `Sowing` or `DaysAfterSowing` was silently skipped, so the dose disappeared.

Fix: unknown triggers are now rejected when the request is read (exit 3, with crop name and allowed values), and again in `RotationBuilder`. Matching is case-insensitive. Negative doses or days are rejected too.

### 4. Crop failure detected instead of blocking the field

Problem: a crop ended by the crop model itself was never recognised. In the test case, sorghum sown on 20 May 2020 was killed on 9 Nov 2020: *"Crop failed due to loss of leaf area"* after frost. The rotation waited on the dead crop until the 400-day forced end in June 2021 and lost a season. The failure was also absent from the yield report, because a dead crop raises no `Harvesting` event.

The rotation manager now ends every crop for one of four reasons (`EndReason`):

| Reason | When | What happens |
|---|---|---|
| `harvested` | the crop is ready for harvest | normal harvest |
| `failed` | the crop model has already ended the crop | yield 0; the rotation moves to the next crop the same day |
| `stalled` | `Phenology.Stage` has not advanced for `StallDays` consecutive days (default 150) | crop ended |
| `max_days` | the crop has been in the field for more than `MaxCropDays` (default 400) | crop ended |

- Both limits are configurable in the request through `rotation_safety`.
- Every end raises the manager event `CropEnded`, which now triggers the harvest `Report` instead of `[Crop].Harvesting`. Failures therefore get a row and count in the mean yields.
- New output columns: `EndReason` in `Report` and in `crop_summary_*.csv`.

### Also fixed

`crop_summary_*.csv` rows were written with the culture-dependent number format, so Italian Windows would have produced decimal commas inside a comma-separated file. They are now culture-invariant, like the other CSVs. The file had always been empty before 0.09.06, so the problem was never visible.

## 0.09.07

Soil, initial N, tillage and organic N read from the request. It includes the 0.09.06 corrections (rotation, harvest, cultivar, basal N and outputs).

**Build:** rebuild the full solution in Visual Studio 2026 (`spacing.sln`), or run:

```text
dotnet build src/Spacing.Tool2/Spacing.Tool2.csproj -c Debug -f net8.0
```

No NuGet package, project reference or target framework changed. No compiler diagnostic was suppressed. The build gives the same 10 warnings as 0.09.05.


### 1. Soil parameters read from the input (they were constants in the code)

**What was checked before changing anything.** In 0.09.05, `SoilAdapter.cs` wrote these values as constants, whatever the input:

| Parameter | Constant value |
|---|---|
| AirDry | 0.5 × LL15 |
| KS | null |
| SWCON | 0.3 |
| SoilCNRatio | 12.5 |
| FBiom, FInert | fixed by depth |
| FOM | formula |
| KL, XF | fixed profile (0.07 → 0.04), 1 |
| WaterBalance parameters | fixed |

- The compiled `Spacing.Core.dll` of your 19 Nov Debug build contains the same constants.
- The `.apsimx` files of the 19 Nov Windows runs contain them too.
- Tool2 did not parse `--run-spec` at all.

So the rSpacing documentation of `new_spacing_soil_spec()` ("translated by `Spacing.Tool2` into APSIM `Physical`, `Water`, `Organic`, `Chemical` … nodes; no C# recompilation is required") was not true for 0.09.05 or 0.09.06.

**Now:**
- `SoilLayer` has optional `AirDry`, `KS`, `SWCON`, `SoilCNRatio`, `FBiom`, `FInert`, `FOM`, `Urea` and `SW`.
- `SoilProfile` has `CropParameters` (LL/KL/XF per crop) and `Water` (WaterBalance and FOMCNRatio parameters).
- The historic values are used **only** for absent fields. Tool2 lists them on stderr and in `result.json` (`inputs.soil_defaults_applied`).
- `--run-spec`: the `Soil` section of an rSpacing run spec is translated into the profile and replaces `soil_profile`. The other sections are reported as unused.
- The profile is validated before APSIM, with clear errors: `AirDry ≤ LL15 ≤ DUL < SAT`, `SAT ≤ 1 − BD/2.65` (the same rule APSIM applies), `SW` within `[AirDry, SAT]`, and crop LL within `[AirDry, DUL]`.

### 2. Initial NO3/NH4/Urea in kg N/ha

`SoilProfile.InitialNUnits` now defaults to `"kgha"` (APSIM `InitialValuesUnits = 1`). `"ppm"` is still accepted. Run-spec soil is always kg/ha.

### 3. Tillage and organic N simulated (they were ignored)

All values below are defined in `AgronomicAssumptions` (`Domain/CropRotation.cs`) and can be overridden per crop in the request. On the sowing day, in this order:

1. **Organic N** (`nitrogen_organic_kg_ha > 0`):
   - added as an APSIM `manure` surface residue with `SurfaceOrganicMatter.Add`;
   - mass = N × C:N / 0.08 (`manure` has 8 % C), with C:N = 15 (mature cattle FYM);
   - so 20 kg N/ha corresponds to 3.75 t/ha and 25 kg N/ha to 4.69 t/ha.
2. **Tillage** (`tillage_type`):
   - residues are incorporated with `SurfaceOrganicMatter.Incorporate`;
   - the runoff curve number is lowered with `WaterBalance.Tillage`:

| tillage_type | Incorporated fraction | Depth | CN2 reduction | Lasts for (cumulative rain) |
|---|---|---|---|---|
| conventional (plough + seedbed) | 0.90 | 250 mm | 20 | 100 mm |
| minimum (disc / shallow tine) | 0.50 | 120 mm | 10 | 75 mm |
| no-till (direct drilling) | 0 | — | 0 | — |

3. **Sowing.**

- With no-till, manure stays on the surface.
- Limitation: APSIM represents tillage through residue incorporation and runoff only, not through tillage-induced SOM mineralisation.
- New daily outputs: `OrgN_kgNha`, `TillageFincorp`, `SurfaceOM_kgha`.
- An unknown `tillage_type` stops the run.

### Changed files

| File | Change |
|---|---|
| `src/Spacing.Core/Domain/SoilProfile.cs` | optional soil fields, `CropParameters`, `Water`, `InitialNUnits = kgha` |
| `src/Spacing.Core/Adapters/SoilAdapter.cs` | uses input values, records defaults, validates the profile |
| `src/Spacing.Core/Domain/CropRotation.cs` | tillage/organic fields, `AgronomicAssumptions` |
| `src/Spacing.Core/Simulation/RotationBuilder.cs` | manure + tillage in the `Rotation` manager, new daily outputs |
| `src/Spacing.Tool2/Program.cs` | `--run-spec` Soil, new management fields, reporting of soil defaults and management |
| `RSPACING_INTEGRATION.md` | request contract updated |

## 0.09.05

Base: v0.09.04, preserving the Visual Studio 2026 package graph.

Changes:

- fixed APSIM runtime compilation of threshold irrigation Manager scripts by
  importing `Models.Interfaces` for `ISoilWater`;
- added the complete RStudio end-to-end example to the solution;
- added CSV summaries and PNG plots to the RStudio workflow;
- no package version was changed;
- no compiler diagnostic was suppressed.

## 0.09.04

This release uses Maurizio Bagnara's Visual Studio 2026-updated v0.09.03 solution
as its source base. No executable source or package version was changed.

Changes:

- regenerated the package inventory from all current `.csproj` files;
- synchronized the package-security baseline with the versions actually saved by
  Visual Studio 2026;
- removed the two obsolete v0.09.03 inventory documents to prevent conflicts;
- retained the solution-wide NuGet audit and build-blocking NU1901-NU1904 policy.

## 0.09.02

`Spacing.Tool2` now resolves relative input paths from the request JSON directory.
If a request or Visual Studio launch profile contains an absolute path copied from
another workstation, Tool2 retries by file name in the request directory, the
configuration directory, the current directory, the executable directory, and up
to eight parent directories.

The same resolver is used for the external `.met` file, observations CSV, and
calibration-parameter JSON. Weather generation now uses `SimulationUnit.StartYear`
and `SimulationUnit.EndYear`, including years supplied by rSpacing.

## 0.09.01

### APSIM.Shared / Mapsui

`MapRenderer.cs` was migrated from removed Mapsui APIs to the current renderer contract:

- rendering uses the `Map`-owned `Navigator`;
- `RenderToBitmapStream(Map, float, RenderFormat)` replaces the obsolete viewport/layer overload;
- asynchronous calls to removed `RefreshData`, `AbortFetch`, and `Cancelled` members were removed;
- bitmap-registry markers were replaced by a vector `SymbolStyle`;
- obsolete `FetchingPostponedInMilliseconds` assignment was removed.

No file was excluded from compilation and no compiler diagnostic was suppressed.

### Models / SQL Server

`WriteTableToSqlServer.cs` now imports `Microsoft.Data.SqlClient`. `Models.csproj` now references `Microsoft.Data.SqlClient` 6.1.3 instead of the obsolete `System.Data.SqlClient` 4.8.6 package. No warning was downgraded or suppressed.

## Package security policy (since 0.09.04)

`Directory.Build.props` enables the NuGet audit for direct and transitive packages and turns NU1901-NU1904 (known vulnerabilities, any severity) into build errors. No diagnostic is suppressed. `PACKAGE_INVENTORY.tsv` lists every `PackageReference` of the solution.
