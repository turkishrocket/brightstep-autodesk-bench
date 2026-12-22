# Gas Pipe Sizing for AutoCAD: progress

Spec: `../../research/specs/gas-pipe-sizing-autocad-SPEC.md`. Builder run 22 Dec 2026 00:10-01:25 CET.

RESUME (00:40, final): v1 built, not graded. Next = autodesk-qa-gate (fresh) + host day (NEXT.md H0-H3). Nothing was run inside AutoCAD.

## Log
- 00:10 scaffold: build.sh, csproj layout, PackageContents template (new ProductCode/UpgradeCode), make_cuix.py, ci.json renamed.
- 00:25 Core written (GasTable from spec source A, Sizer, Loads, NameMap, Report/CSV); 77 tests, first run 74 pass (2 test bugs, 1 real: per-appliance Checks blocked the whole tree; fixed with path-only rows). Host layer written (Reader, Dwg, SizeWindow, Commands).

- 00:31 build Mac: 77/77 Core tests pass (fuzz: 4 seed sets x 250 trees incl. one clock-fresh set, independent oracle); `YEARS=2025 SKIP_TESTS=1 ./build.sh` compiled the AutoCAD 2025 layer and packed dist (bundle OK, zip OK).
- 00:32 public CI started (`ci-public.sh gas-pipe-sizing`); pages delegated (make_pages.py entries for slug gas-pipe-sizing-autocad).

- 00:37 help audit vs code (below); fixed two help/code gaps found: Write labels + Place schedule in one GASSIZE session would have been ONE Undo (command-level undo group) -> each now ends the command (Commands.cs Next.WriteLabels / Next.PlaceSchedule `return`); help table gained the info rows for unconnected lines without appliances, very short lines and lines inside blocks.
- CI run 50926197216 (public bench) started 00:32.

## Help page claims vs code (22 Dec, bundle/Help/GasPipeSizing.html)
| Help claim | Code |
|---|---|
| Joins only at line ends, 0.05 in / 1 mm | Core/Sizer.cs:17 Tol, :97-104 node merge |
| Gap up to 0.5 in / 10 mm = Fix | Sizer.cs:19 GapFactor=10, :119-141 |
| Tee without a joint = Fix | Sizer.cs:129 |
| Crossing = Note | Sizer.cs:287 (Blocking false) |
| Loop = Fix, nothing sized | Sizer.cs:292-296 |
| Meter not on exactly one open end = Fix | Sizer.cs:150-165 |
| End in 2 blocks / block with 2+ ends / no load / unreadable load = Fix for the path to the meter | Sizer.cs:207, :222, :215-216 (pathRows), :392 upstream rule |
| Load block with no gas end, appliances not reaching meter = Fix | Sizer.cs:229-231, :270 |
| Lines without appliances not reaching meter = Note | Sizer.cs:272 |
| Open end = Note, not in longest length | Sizer.cs:376; longest uses appliance nodes only :314-316 |
| Arcs/circles/splines/polyline arcs = Fix with length | Sizer.cs:57; AutoCAD/Reader.cs Add/Curve |
| Drawn twice / over each other / block inserted twice = Fix | Sizer.cs:48, :81, :174 |
| UP/DN/DOWN/RISE/RISER text with extra 0 = Fix | Sizer.cs:239-242, Loads.cs:115 |
| Xref with gas lines/loads or unloaded = Fix, else Note | Reader.cs:86-106 |
| Nested appliance, MEP/Plant 3D = Fix | Sizer.cs:236; Reader.cs:82 |
| Layer off/frozen = Note, read anyway | Reader.cs:43 |
| Edited label kept, Note with new size | Commands.cs:150; WriteLabels keepPieces |
| Row = first at or above L; 60.01 -> 70; > 2,000 ft nothing sized | GasTable.cs:75-80; Sizer.cs:318 |
| Load = sum downstream; cfh = Btu/h / HV, not rounded | Sizer.cs:333-345; Loads.cs:95,106 |
| Smallest size with capacity >= cfh; equal takes it; > 4 in = that section + upstream no size | GasTable.cs:84-88; Sizer.cs:383-390 |
| Fix rows stop Write labels / Place schedule | Model.cs:137 CanWrite; SizeWindow.cs:97,100; Commands re-size before write |
| Size writes nothing | Commands.cs Size(): StartOpenCloseTransaction, never committed |
| Labels: one per section, mid-section, parallel, layer G-GAS-SIZE, prefix G | Sizer.cs Label(); Commands.cs WriteLabels; Report.LabelText |
| Text height 3/32 in plotted x DIMSCALE | SizeWindow.cs:27; Commands.cs TextHeight |
| Name map saved with drawing on Write labels / Place schedule; attribute wins | Dwg.WriteMap in both; Loads.cs:98-106 |
| Lengths in feet for every unit | Units.cs; Report.cs |

- 00:40 Background-block rule (Sizer.cs BackgroundEnds=3): a no-load block spanning 3+ open ends (title block, plan block) is a Note, not an appliance; 2 ends or a load = Fix. 2 new tests; help row added. Reason: a model-space title block would otherwise block every drawing (H0 risk).
- 00:39 CI r0 (run 50926197216, pre-Undo-fix code) PASS 207 tests; superseded. CI r1 (run 50926847461, current code) PASS: 3 builds (2025/2026/2027), 79 Core + 130 Licensing tests, 0 failed, 0 warnings, outputs 8; summary.json mtime 00:39:17.
- 00:40 dist repacked from CI r1 (`repack-from-ci.sh gas-pipe-sizing 2026-12-22-ci-r1`): 0 of 6 dist DLLs not in CI. dist/GasPipeSizing.bundle.zip md5 fabeca0734a19b0ed653c2ef8672db3f. qa/2026-12-22-ci-r1/md5.txt.
- Pages (slug gas-pipe-sizing-autocad, make_pages.py lines ~992-1028 and ~1090): eula 327c902e..., help 406de7bb..., privacy 7c5739c5..., support 76a80a52...; 196 other pages md5-unchanged; all four 375 px scrollWidth 375. List: site/_tools/deploy-gas-pipe-sizing-autocad-md5.txt. Not deployed.

## Host version matrix
| AutoCAD | Compiled (CI Windows) | Run in host |
|---|---|---|
| 2025 (net8) | yes, r2 (50931812626) | no |
| 2026 (net8) | yes, r2 | no |
| 2027 (net10) | yes, r2 | no |

## Open risks
- Never run inside AutoCAD: Reader (polyline parameter walk, constant attributes, xref scan), label Xdata hash round-trip, Table layout, WPF window all untested in host.
- H0 not done: real gas drawings may be isometric / not to scale / title blocks; the spec's listing gate.
- Source B (NYC) fixture not added as a second text file: T0 compares to source A only (researcher's 560/560 A-vs-B check is in the spec).
- Ribbon icon is still pipe-takeoff's generic pipe drawing.
- 01:08 RESUME: QA r1 fix started (B1/M1-M4). Plan: drop background rule; tree-wide Check for any unread-load block within 12 in of an open end; name map 'not an appliance'; floors; MINSERT/xref/nested kinds.
- 01:05 RESUME: Core rule done + tests (QaR1Tests 26 cases, fuzz lost-% 3.4-4.0% on 3 fresh seed sets, ceiling 8%); red proof 7/7 red on old dist Core, green on new (qa/2026-12-22-fix-r1/red.txt). Next: host Reader (xref/MINSERT/nesting), Dwg map 0, SizeWindow, docs, CI.
- 01:20 RESUME: QA r1 fix DONE, waiting for fresh QA (never self-graded).
  Rule (one, structural): any block within Sizer.ApplianceReach = 12 in of an open gas end with no readable load (none, unreadable,
  < 1,000 Btu/h, nested any depth, MINSERT) = one blocking "Loads not read" row naming the blocks + BlockAll: nothing sized,
  CanWrite false. Only a stored "NAME = not an appliance" name-map line takes a block out. Background rule (BackgroundEnds) removed.
  Code: Sizer.cs:22 (reach), :73 (HV 900-1,200), :213-232 (rule; nested/MINSERT aside rows :221-222; marked Note :224);
  Loads.cs:100 (attribute < 1,000), :111-114 (map: xref prefix stripped via NameMap.Plain, not-an-appliance, < 1,000);
  NameMap.cs:29-31 (parse "not an appliance"/"none", refuse < 1,000), Format writes it back; Dwg.cs:51 (stores 0);
  Reader.cs:63 (MINSERT -> Kind MINSERT, ArrayBox :104), :82 Inner (nesting any depth, cap 8), :135 (xref blocks read as
  appliances, Kind Xref, handle insert:xH); SizeWindow.cs:143 (unread names offered in the map), :199 (HV message).
  Help/listing sentences vs code: Fix row "Any block that a gas line end reaches ... 12 in" = Sizer.cs:213-232 + Loads.cs:100,114;
  "two blocks / two or more ends" = Sizer.cs pathRows (unchanged); "marked not an appliance ... Note" = Sizer.cs:224;
  "open end with no block within 12 in" = Sizer.cs:213 (no reach -> openNoBlock Note); xref row = Reader.cs Xref() lines>0
  blocking, else Note; "inside another block (any depth) or a MINSERT away ... Fix; MINSERT no load = Note" = Sizer.cs:221-222;
  heating value 900-1,200 = Sizer.cs:73, SizeWindow.cs:199; "under 1,000 not accepted" = NameMap.cs:31; survey foot = Units.cs:19;
  LISTING "double-click a row to zoom" = SizeWindow.cs:115,123.
  Tests: 102 Core (QaR1Tests.cs: B1/M1/M2/M3/M4/m1 scenes + guard Guard_every_block_kind_at_a_gas_end_builds_a_load_or_a_check
  4 kinds x 5 load states x 3 offsets; FuzzOracleTests Unread_block_rule_lost_share...: fresh seeds 3100000/4200000/5300000 ->
  3.61%/3.44%/4.04% of clean length, ceiling 8%, marking the blocks restores identical sizes). Red proof: qa/2026-12-22-fix-r1/red.txt
  (7/7 red on r1 dist Core a461fdf4, 7/7 green on new source and on the new dist Core). Build Mac light lane 102/102.
  CI r2 run 50931812626 (public bench) PASS: 3 builds, 102 + 130 tests, 0 warnings, outputs 8. dist repacked from it
  (0 of 6 DLLs not in CI): GasPipeSizing.bundle.zip md5 ce32ce5dcdd0bd50e7b36cdf1a265412.
  Pages: only help changed (58bf1dce...); eula/privacy/support unchanged; 208 of 209 other site files md5-unchanged; help 375 px OK.
- 01:35 RESUME: QA r2 fix: Core M1 (every open end served, Sizer.cs unserved rule) + M3 (unitless refused) + M2 (Containers.cs, Reader rows) coded; 120 Core tests local green; red proof qa/2026-12-22-fix-r2/red.txt 5/5 red old, 5/5 green new. Next: docs, build Mac, CI, repack, pages.
