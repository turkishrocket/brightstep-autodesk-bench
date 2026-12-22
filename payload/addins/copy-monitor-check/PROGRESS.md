# Copy Monitor Check for Revit: progress

## RESUME (read first)
- 22 Dec 06:02 start (builder). Tree copied from link-coordinates (Geometry, Units, Xlsx, Pdf, Store/App/Windows patterns); link-coordinates not edited.
- 06:46: builder round DONE. Nothing half done. Next = fresh autodesk-qa-gate pre-host round, then host QA H0 (stop rule). See NEXT.md.
- Windows CI (public bench) run 50983557045, 06:45: PASS, 2024/2025/2026/2027 built, 60 Core + 130 licensing tests, outputs 10 (qa/ci-2026-12-22/summary.json).
- dist repacked from CI: 8 of 8 DLLs byte-equal to CI (qa/ci-2026-12-22/md5.txt); dist/CopyMonitorCheck.bundle.zip md5 23dc53372d27c68cd283f516608ef679.
- tests/mutate.sh on the build Mac: baseline green, 8 of 8 mutations caught.
- Pages: 4 pages for copy-monitor-check-revit generated in /tmp (all other slugs byte-equal to site/), copied in; md5 in site/_tools/deploy-copy-monitor-check-revit-md5.txt; 375 px: scrollWidth 375 on all four. Not deployed.
- NOT run inside Revit (no Windows host). H0 decides whether this ships.

## What is built
| Part | Files |
|---|---|
| Pairing (SPEC steps 1-6), drift, reasons | src/CopyMonitorCheck.Core/Checker.cs, Drift.cs, Model.cs |
| Run record (text in one DataStorage field), Since last run | Core/Record.cs, Revit/Store.cs |
| Report, Excel (5 sheets), PDF (summary + Changed/Check rows) | Core/Report.cs, Xlsx.cs, Pdf.cs |
| Revit reader (IsMonitoring*, GetMonitored*Ids, ProjectElevation, Grid.Curve, LocationPoint) | Revit/Reader.cs |
| Command (write after the window closes, one named transaction), window | Revit/Command.cs, Windows.cs, App.cs |

API members verified offline in Nice3point RevitAPI.xml 2024.3.60 and 2027.4.0 (22 Dec): Element.IsMonitoringLinkElement,
GetMonitoredLinkElementIds, IsMonitoringLocalElement, GetMonitoredLocalElementIds, Level.ProjectElevation, Grid.Curve,
Grid.IsCurved, LocationPoint.Rotation (throws for some elements: caught = Check), DataStorage.Create, ElementId.Value,
RevitLinkType.IsNestedLink, FamilyInstance.Host, MultiSegmentGrid.GetGridIds.

## Decisions (beyond the spec text)
- Storage on one DataStorage (SPEC), not ProjectInformation; several (two users) = read and write the newest by date, delete nothing.
- The write happens when the result window closes (so the checkbox and a changed tolerance count); refused licence / read-only / record owned by another user = checkbox off + amber "Run not remembered".
- Exact match with a DIFFERENT name for a level/grid is Check ("A different link level sits exactly here: renamed or moved?") when another candidate carries the copy's name (grid-row shift trap). Step 4 veto uses the 10x band, not only the tolerance.
- A pair the run could not use (link unloaded, shape changed) is kept in the record so the next run pairs again.
- FamilyInstance in Structural Columns, Columns, Structural Framing, Doors, Windows = kind Other (Check "not measured in v1").
- Local monitors: no name compare (a local monitor watches a differently named element by nature).

## Tests (build Mac, 22 Dec)
60 tests. Fuzz (generator knows the true source and the applied host-frame move; numbers to 1e-6): 10,651 / 10,724 / 10,745 cases on
seeds 61403 / 144919 / 273557 + clock seed 1537788442: **0 wrong pairs**. Check share: levels 7.7-8.4 %, grids 7.8-8.7 %,
fixtures 18.5-20.1 % (fixtures moved before a remembered run are Check by design). Traps: renamed+moved, two levels at one
elevation, reversed grid, grid row shifted one spacing (with and without stored pair), rename-and-reuse, dense 2 ft fixtures.
Tolerance edges tol +/- 1e-9 for 7 delta types. Speed: 3,204 copies over 6 links in Core well under 5 s.

## Known residual (documented, not fixable without a source id from the API)
- A neighbour moved exactly onto a deleted source's spot, with no copy of that neighbour and no remembered run: pairs as a rename. Fixtures: same for a neighbour moved onto a deleted fixture's spot. A remembered run removes both.

## Help claims audit (invariant 7, builder round, 22 Dec; reasons and defaults also by tests/HelpTests.cs)
| Help claim | Code |
|---|---|
| Pair by last run, then exact unique match (no 2nd within 10x tol), then unique same name (levels, grids) | Core/Checker.cs:81, :100, :116 |
| Fixtures pair only by last run or exact match; moved before first run = Check | Checker.cs:113 |
| Reversed grid is the same grid; offset at copy midpoint; ends only = OK + note | Drift.cs:50, :59 |
| Level elevation from project origin through the link placement | Model.cs:38 (+ Revit/Reader.cs Level.ProjectElevation) |
| Remember this run checked by default, saved when the window closes, one named transaction | Revit/Windows.cs:87, Command.cs:65-71, Product.cs:38 |
| Read-only / record owned by another user / trial ended: report shown, "Run not remembered", export off after trial | Command.cs (why), Windows.cs:87-93 |
| Click a row = select + show; Show source = the link instance (local: the local element) | Windows.cs:180, :196-205 |
| Tolerance under Details, Check again, saved with the run | Windows.cs:113, :210; Command.cs:35 |
| Record of another model ignored with a note | Core/Record.cs:182 |
| File name `<project> copy monitor YYYY-MM-DD.xlsx`; 5 sheets; PDF = summary + Changed/Check rows | Report.cs:32, :100; Pdf.cs TableRows |
| Columns, framing, doors, windows, walls etc. = Other (Check); multi-segment = Check | Reader.cs:107, :31 |

## Fuzz on fresh seeds (22 Dec 06:40, build Mac)
CMC_SEED_RANGE=500000:300: 300 seed runs, 3,213,649 cases, 0 wrong pairs, every number within 1e-6 ft / 1e-6 deg.
An earlier "intermittent" red was the test's own xUnit precision overload (rounds both sides to 6 decimals; 5e-10 apart at a
rounding boundary); replaced with |expected - actual| <= 1e-6. Not a product fault.
