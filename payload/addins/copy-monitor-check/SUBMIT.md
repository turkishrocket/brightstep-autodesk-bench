# Submit: Copy Monitor Check for Revit (#314)

Price $6.99 a month or $69 a year, 14-day trial. Build v1 22 Dec 2026, nothing submitted. The spec says "spec only until a
Windows Revit host exists": host QA (H0 first, a stop rule) is the gate. Do not submit before every step below.

## State
See PROGRESS.md (tests, CI run, dist md5). NOT run in Revit. No QA yet. Pages generated, not deployed
(`site/_tools/deploy-copy-monitor-check-revit-md5.txt`).

## Steps
1. Windows CI (public bench, $0): `addins/_shared/ci-public.sh copy-monitor-check addins/copy-monitor-check/ci.json`; summary pass, outputs > 0 for 2024-2027, fresh mtime.
2. `addins/_shared/repack-from-ci.sh copy-monitor-check <qa subdir>`; dist DLL md5 = CI md5.
3. Pre-host QA by a fresh `autodesk-qa-gate`: `dotnet test tests/CopyMonitorCheck.Core.Tests` (the fuzz prints a clock seed each run), `bash tests/mutate.sh` (all caught), and QA's own Python oracle (SPEC invariant 1).
4. Host QA in 2024-2027: SPEC H0-H7. **H0 first**: what `GetMonitoredLinkElementIds()` returns for copied levels, grids, fixtures and a monitor-only grid. Kill rule: nothing usable = stop. If it returns source ids, pair by them first (NEXT.md).
5. Blind `customer` pass on the listing and the Help page.
6. Pages: deploy the four `copy-monitor-check-revit` pages (md5 list in site/_tools) after QA.
7. Publisher portal: create the app, set `MarketplaceAppId` in `src/CopyMonitorCheck.Core/Product.cs`, `RELEASE=1 FROM_CI=... SKIP_TESTS=1 ./build.sh`.
8. Upload `dist/CopyMonitorCheck.bundle.zip`, paste LISTING.md, screenshots from host QA; price; log in OUTBOX.md; row in RELEASES.md.

## Release notes v1.0.0
First release.
- One table of every copy/monitored level, grid and fixture: OK / Changed / Check, how far and which way, renames and deletions.
- First run baseline: proposed pairs shown unconfirmed as "First run"; Confirm first run saves them, and rows are OK or Changed only from a saved pair.
- Not copied list; Since last run; Excel (5 sheets) and PDF export.
- Optional run record (one hidden data element, one Undo step).
- Revit 2024, 2025, 2026 and 2027.

## Review notes for Autodesk reviewers (paste as is; attach a host model with a linked model and copied levels and grids)
Hi, thanks for reviewing Copy Monitor Check. Open the attached host model and click Check Copy/Monitor on the Brightstep
tab. There's nothing to fill in: the window lists each copied level, grid and fixture. On the first run in a model most rows say "First run": that's a baseline, because Revit doesn't tell an add-in which linked element a copy watches. Click Confirm first run, close the window, and run it again: those rows are then OK, Changed or Check. Export writes
an Excel workbook and a PDF where you choose. With "Remember this run" checked (the default), closing the window saves one
hidden data element with the run (one Undo step); unchecked, nothing is written. It makes no network call except
Autodesk's own license check once listed.
