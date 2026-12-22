# Next: Key Plan for Revit

## Stop rule TRIGGERED (QA r6, 22 Dec): Remove is list-only
Remove Key Plans never deletes: it lists and selects our copies; the user deletes. Rerun never deletes/replaces/redraws a fill
or item whose fingerprint differs (Check, ids named). Host H4 now: (a) `Selection.SetElementIds` with copy VIEW ids selects them
so Delete deletes the views (else select the viewports on the open sheet); (b) after the user deletes a copy, the next Run drops
the record and makes a fresh copy; (c) arc edit to our fill or a carried hatch, and a same-width parameter label edit = Check;
(d) fresh copy rerun: no false "differs" row from parameters Revit changes itself (e.g. "Edited by" in workshared models):
if one is volatile, drop that parameter id from Sig.

## CEO stop rule (22 Dec, after QA r5)
If the next QA finds another path where Remove deletes something the user drew, v1 Remove becomes list-only: we never
delete views; Remove lists our copies and the user deletes them.

## Host H4 for QA r5 M1/m1
- A fresh, untouched copy must be removed (every element Revit puts in it must fingerprint the same on a later read; if one
  is volatile, e.g. a box that moves on regenerate, every copy would be kept: drop that part from `Read.Sig`).
- Edit a carried text note (text or bold) and reshape a carried hatch in one copy, then Remove: the copy stays, both named.
- Change a key plan label: rows that were Done become Check "Key plan notes changed ...". A key plan crop change also
  changes the crop element's box if Revit lists it as owned by the view: then the notes row shows too (false Check, safe).

## DA harness suite (for whoever owns `_shared/DesignAutomation`; this builder did not touch it)
Add `Suites/key-plan/` (+ suite.props, SuiteRegistry row). Headless DB document, no UI. Each case asserts on the
model after `Runner.Run(doc, key, new RunOptions(), write: true, year, notes)` inside one Transaction:
1. **H0 frame (first, per year):** build Level 1 with (a) a rectangular crop, (b) a crop rotated 30 deg, (c) a sketched
   L crop (`SetCropShape`), (d) a scope-box crop (scope box rotated 15 deg), (e) a dependent view of a cropped parent,
   in a model with project north rotated 20 deg from true north and a shared-coordinate offset. Record for each:
   `GetCropShape()` points, `CropBox.Transform`, scope box corners. Write which reading (model / crop box transform)
   equals the scope box outline and a hand-placed detail line check. Result goes into `Product.CropFrameFor(year)`.
2. **H1 copies:** the copy is `WithDetailing`, keeps view template, scale, crop; a fill made in copy A is not in copy B
   or in the key plan; our fill already in the key plan is NOT duplicated into new copies (Write.Copy deletes it).
3. **H2 split crop:** `SplitRegionHorizontally` then move a piece: union of `GetCropShape` loops vs model area shown.
4. **H3 placement:** 3 title block sizes; `GetBoxCenter` of every copy = reference within 1/256 in; rotated reference
   viewport -> same `Rotation`; box outside title block / overlapping a viewport -> row Check naming the view.
5. **H4 rerun:** (a) unchanged rerun: count of marked elements equal, every non-marked element unchanged (compare a
   dump of ids + parameters before/after); (b) move a scope box -> unedited fill replaced; (c) edit a fill vertex ->
   kept, Check; (d) delete a fill -> not redrawn, Check; (e) delete a copy -> "Removed by you", nothing made, then
   `RecreateRemoved = true` -> made again; (f) new sheet -> gets a copy; (g) Remove (all, one sheet) -> only marked
   elements gone, our FilledRegionType kept; (h) Undo after a run: element count back to before (desktop twin only).
6. **FilledRegion.Create Z:** fill in a plan whose level is at 12 ft: created at the level elevation (Write.Fill
   falls back to z = 0 on ArgumentException; log which one Revit accepted).
7. **Speed:** 200 sheets / 400 plans under 60 s.
8. **Hash round-trip:** `Read.FillHash` of a fill just drawn equals `plan.FillHash` (Revit may reorder or merge
   boundary points; if not equal, every rerun would call our own fill "edited").

## Open items / risks
- H0 unproven: `Product.CropFrameFor` returns Unproven for every year, so rotated crops without a scope box are Check.
- Crop changes to the key plan are not pushed to copies (spec: push when our hash still holds). v1 says so in a note
  ("Remove Key Plans and Run to copy it again"); push is a v1.1 item after H1.
- One DataStorage record element: in workshared models two users running at once both edit it (borrowing conflict =
  Revit's message; the run is one transaction, so nothing half-written). Measure in H4.
- Arc crops are evaluated with `Arc.Evaluate` at the Geo.Arc chord count; a crop edge that is neither a line nor an arc
  makes the view unread (Check "the crop could not be read"). H0: confirm crops never hold ellipses/splines.
