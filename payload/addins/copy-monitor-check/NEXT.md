# Next: Copy Monitor Check for Revit

## Before submit (gates)
1. Fresh `autodesk-qa-gate` pre-host round: Core tests, `bash tests/mutate.sh`, and QA's own **Python numpy oracle** (SPEC invariant 1:
   10,000 cases x 3 fresh seed sets + a clock seed, expected numbers from first principles). The builder's fuzz is C#
   (tests/CopyMonitorCheck.Core.Tests/FuzzTests.cs): it is independent of Drift (expected = the applied host-frame move) but not of the language.
2. Host QA H0-H7 (SPEC). **H0 is a stop rule**: record what `GetMonitoredLinkElementIds()` returns for copied levels, grids,
   fixtures and a monitor-only grid, after unload and after deleting the source. If it returns SOURCE ids, add them as step 0 of
   pairing (Checker.Run) and keep steps 2-5 as the fallback. If it returns nothing usable: stop (kill rule).
3. H2 numbers vs Coordination Review text and the measure tool, written into PROGRESS.md.

## Harness suite (not built: needs a host model with a link and copy/monitor relations, which a DA work item can't create)
`_shared/DesignAutomation/src/DaHarness.Revit/Suites/copy-monitor-check/`: Core by project reference only; tests:
`cmc_h0_finding` (IsMonitoring*/GetMonitored*Ids contents per element kind), `cmc_rows_equal_monitoring` (Checker rows = elements with
either flag), `cmc_level_projectelevation_finding` (ProjectElevation vs Elevation with Elevation Base = Survey Point),
`cmc_remember_one_undo` (Remember writes one DataStorage in one transaction, rolled back). Run on the desktop twin with a sample
host + link pair (the reviewer model of SUBMIT.md).

## Host-only unknowns to watch in QA
- LocationPoint.Rotation on face-hosted fixtures: rotation is "relative to the default coordinate system"; a fixture on a sloped
  or vertical face may report rotation in its face plane. If H2 shows wrong turns on face-hosted fixtures, make them Check.
- Grid.Curve Z and 3D extents: v1 compares plan only; H4 decides whether extent changes matter.
- Workshared: DataStorage created by two users at once (both kept; newest read). Measure in H7.

## Later (not v1)
Two-product bundle with Link Coordinates Check (board question). Batch over many host models. Columns/walls measurement.

## Blind buyer Priya (22 Dec, qa/2026-12-22-blind-buyer.md): v1.1 candidates
- Several host models (M/E/P) in one combined report; a real first-run screenshot with OK vs Check counts on the listing;
  a dated history of every run, not only "since last run". First-run advice "run once when the models agree" does not help a
  buyer who does not know whether they agree: consider a first-run 'baseline' explainer.
