# Progress: Key Plan for Revit (#304)

## 22 Dec 2026, builder v1 (03:20-04:40 CET run)
- Layout as ada-clearance: `src/KeyPlan.Core` (host-free, netstandard2.0, Clipper2 vendored as `KeyPlan.Clipper2Lib`),
  `src/KeyPlan.Revit` (thin host: App.cs ribbon/commands/licence, Host.cs reads + writes, Runner.cs orchestration,
  Windows.cs first screen + result window), `tests/KeyPlan.Core.Tests`, `bundle/`, `build.sh`, `ci.json`.
- Core: `Geo` (Clipper2 union/intersect/clean, validity check, 1/64 in arc chords, hull, 1/256 in content hash),
  `Planner` (shown area per view with the spec's Check rules; two readings of the crop frame, scope box decides while
  H0 is unproven; union per sheet, clipped to the key plan crop), `Rerun` (ownership table), `Record`, `Placement`.
- Tests (32, build Mac and Windows CI): planner rules, never-a-quiet-fill mutations, fuzz oracle on 3 fresh seed sets x 1,500
  sheets (rect/rotated/L/U/notch/split/dependent/scope box, both crop frames, rotated key plan; own point-in-polygon
  oracle, no Clipper): 0 wrong Done rows, 0 wrong fills under the true frame rule; touching crops and slivers give
  valid loops; rerun ownership fuzz (3 seeds x 300 models x 4 rounds of random user edits): edited fills kept,
  unchanged rerun never grows our count.
- Revit layer compiles for 2024, 2025, 2026, 2027 (build Mac, `ci/compile-check.sh`, 0 errors).
- Pages: `key-plan-revit` added to `site/_tools/make_pages.py`; md5 in `site/_tools/deploy-key-plan-revit-md5.txt`;
  375 px: scrollWidth 375 on all four pages. The make_pages run also rewrote `lighting-comcheck-revit/help` from that
  builder's in-progress source: restored to its previous bytes.

## Windows CI and dist (04:04 CET)
Public bench run 50959130265 (sha af90b57faf, deleted after, per ci-public): PASS, build ok 2024-2027, 162 tests
(32 Core + 130 Licensing), 0 failed, 0 warnings, outputs 10. `repack-from-ci.sh key-plan ci-2026-12-22-v1`: dist DLLs
not in CI 0 of 8; `qa/ci-2026-12-22-v1/md5.txt` + summary.json. `dist/KeyPlan.bundle.zip` md5 7885c4f52c7f0b31b65a919c7e30a445.
KeyPlan.dll 2024 d5541abc..., 2025 5c22e60d..., 2026 471fe8aa..., 2027 ddb88bf8...; KeyPlan.Core.dll 6049736e... (all years).

## Host version matrix
| Revit | Build | Unit tests | Run in Revit |
|---|---|---|---|
| 2024 (net48) | CI ok | pass | NOT RUN (no Windows host) |
| 2025 (net8) | CI ok | pass | NOT RUN |
| 2026 (net8) | CI ok | pass | NOT RUN |
| 2027 (net10) | CI ok | pass | NOT RUN |

## Help claims vs code (audit each QA round; lines as of the final v1 source)
| Help claim | Code |
|---|---|
| Copy on every sheet that shows a plan, same box center and rotation | Runner.cs:81-83, Host.cs:202 (WithDetailing), Host.cs:217-223 (Create, type, Rotation, SetBoxCenter) |
| Filled area = crop regions, scope box crops included; which view types count | Host.cs:71-73, Host.cs:77-125, Sheets.cs:89-122 |
| 2+ plans = union + Check | Sheets.cs:146 |
| Crop off = Check; other cropped plans still filled | Sheets.cs:92, 150-166 |
| Clipped to key plan; outside % / nothing filled | Sheets.cs:157-161 |
| Split = union + Check | Sheets.cs:119 |
| Scope box differs > 1/16 in = Check, crop drawn | Sheets.cs:117-118 |
| Arcs as chords within 1/64 in, row says so | Host.cs:94-101, Sheets.cs:120 |
| Rotated crop without scope box = Check until confirmed | Sheets.cs:103-115, Product.cs CropFrameFor |
| Edges under 1/24 in simplified = Check | Geometry.cs Clean, Sheets.cs:164-165 |
| Done = one plan, proven, inside key plan, inside title block, no overlap | Sheets.cs:168, Runner.cs:176-179 |
| Skipped (no plan, prefix, Revit can't add a view, removed by you) | Runner.cs:77, 83-89, 133-137; Rerun.cs Decide/Final |
| Never move user viewports; moved = note | Runner.cs:178 |
| Rerun: only our unedited fills; edited kept + Check; deleted not redrawn; nothing doubles | Rerun.cs Decide, Runner.cs:114-160 |
| Removed by you + More options to bring back | Rerun.cs Decide, Windows.cs:88 |
| Key plan crop change not pushed, note | Runner.cs:98-102 |
| Borrowed in workshared = Check, nothing changed | Host.cs:133-137, Runner.cs:112 |
| Remove deletes only our copies + fills (marked and in our record); type kept; one Undo | Runner.cs:191-210, App.cs RemoveCommand |
| One Undo per run | App.cs:155-169 (one Transaction in one TransactionGroup, Assimilate; a refused commit rolls the group back) |

## Review (Fable, read-only, 22 Dec 04:00): 5 findings, all fixed
Record mutated before sub-transaction commit (now a clone, saved after Commit); Remove trusted the marker alone
(now marker AND UniqueId in our record, so a user's duplicate of our copy is theirs); Commit status ignored (now a
rolled-back run shows no Done row); key-plan fill drawn mid-run copied into later copies (hash added at once); box
read before regeneration (Regenerate after Place).

## Deviations from the spec (v1)
- Key plan crop/scale/template changes are not pushed to existing copies; a note tells the user to Remove and Run.
- The key plan view must have its crop on (first screen refuses otherwise) instead of per-sheet Check rows.
- Spline/ellipse crop edges: view unread (Check), not tessellated.

## Next step
Fresh `autodesk-qa-gate` (pre-host invariants with its own shapely oracle), harness suite per NEXT.md, then host H0 per
year before anything else. Nothing was run inside Revit.

## QA r1 fix (22 Dec 04:21-04:48, builder): ready for a fresh QA round
dist `KeyPlan.bundle.zip` md5 297d34a628504efc8e9d2324f707ac4e (from public CI run 50965281110: build 2024-2027 ok, 167 tests =
37 key-plan + 130 Licensing, 0 failed; `qa/ci-2026-12-22-r1fix/`, 0 of 8 dist DLLs not in CI; Core 2025 md5 bdb7c484...).
Changes: M1 `Record.Key` + `Act.OtherKeyPlan` (Rerun.cs Decide/Say; Runner sets rec.Key); M2 `Rerun.Changed` +
`Act.SheetChanged` (Found.KeyFillFromSheet / ForeignCopyFrom filled in Runner.cs); M3 fill type in its own committed
SubTransaction before the sheet's (Runner.cs, host-only: not unit-testable, H4 must inject a failure on sheet 1);
m1 `Geo.Invalid` vertex-on-other-edge (OnEdge 1/2048 in); m2 reuse branch keeps an edited fill (Check, no 2nd fill);
m3 dupes need our mark (Host.cs Write.Copy); m4 CanViewBeDuplicated -> Skipped; m6 help Done row + 2 help lines; m7
Sheets.cs Simplified also when !Geo.Near(fill, clipped, Inch64). m5 left for the CEO (note-only).
Tests: RerunR1Tests + Invalid_catches_a_loop_that_doubles_back_m1 (RerunTests.cs; restored from the build Mac mirror
after a local truncation, then edited).
m1 tolerance: OnEdge = 2e-6 ft (1/2048 in rejected legit 1/64-in needles in Touching_crops fuzz; QA spike is 1e-6 ft off).
Red-first: m1 test FAILS on the old dist Core (`qa/2026-12-22-r1fix/red.txt`); RerunR1Tests use new API (no compile on old Core).
Oracle (QA's shapely oracle on the new Core, 2 fresh seed sets x 5,000): 0 wrong Done, 0 invalid loops, 0 rule breaks;
Done share 9.7%/10.2% vs 9.7-10.5% before (`qa/2026-12-22-r1fix/oracle-*.json`).
Pages: only key-plan-revit/help changed (temp make_pages copy), md5 1b5989f4a5986953a7d7032785854171 in
`site/_tools/deploy-key-plan-revit-md5.txt`; other lists unchanged except the known contours, weld-map, v9.13-v9.16a.
Open: M3 and m4 are host-only (H4: inject a failure on sheet 1; type must survive). m5 = CEO decision (note-only kept).
Help claims vs code: OtherKeyPlan Rerun.cs:119,150; SheetChanged Rerun.cs:120 + Changed(); Skipped "can't copy" Runner.cs:162;
Done placement wording Runner.cs placement block (!isRef).

## QA r2 fix (22 Dec ~05:05-, builder): RESUME NOTE
Fixes (source, all in):
- M1 stray fills: `Rerun.StrayFills/StrayNote/StrayRow/WithStray` (Rerun.cs); Runner.cs reads every FilledRegion owned by the key
  plan before the loop; any not named in a record with no copy = run note naming key plan + element ids, every non-Skipped row
  Check with a row line. Never deleted. Help line + Done row ("no filled region in the key plan that we didn't draw").
- m1: new reference sheet says "Use Remove Key Plans on <old sheet>, then Run"; old reference sheet names where the key plan is
  now (`Found.KeyPlanSheet`, Runner sets refSheet number) and says "Remove Key Plans on this sheet". Help line updated.
- m2: "This sheet held a copy we placed and now holds the key plan itself ... Use Remove Key Plans on this sheet, then Run."
- m3: `Record.FillType` (type UniqueId, field 9, old records = not compared), `Found.CurrentFillType`, `Rerun.FillEdited`
  (shape or type changed = KeepEdited) used in Decide and in the Create-reuse branch. Help: "changed a fill's shape or its
  filled region type". Line style / visibility changes are NOT detected (not claimed in help).
- m4: "graying".
Tests: 44/44 local (37 + 7 new: RerunR2Tests, RerunR2OldApiTests). Red: RerunR2OldApiTests 2/2 FAIL on old dist Core
bdb7c484 (`qa/2026-12-22-r2fix/red.txt`); the other new tests use new API (no compile on old Core).
Pages: help regenerated in a temp make_pages copy (/tmp/kp-pages), only key-plan-revit/help copied in, md5 a613c229...
in `site/_tools/deploy-key-plan-revit-md5.txt`; eula/privacy/support unchanged.
CI: public run 50969308599 PASS: build 2024-2027 ok, 174 tests (44 key-plan + 130 Licensing), 0 failed, outputs 10.
Repacked with repack-from-ci.sh (qa/2026-12-22-r2fix): dist KeyPlan.bundle.zip md5 edd024d4fd1d803f4c591be2e3866e26, 0 of 8 dist DLLs not in CI; zip help has the new Done row. READY for a fresh pre-host QA r3.
Host-only: M1 behaviour inside Revit (H1: a user hatch in the key plan shows in every copy and every row is Check).

## QA r3 M1 fix (22 Dec, RESUME note)
- Changed: `Rerun.CopyStrays` + `CopyStrayRow` (Core/Rerun.cs); Revit/Runner.cs after the key-plan stray line reads every
  FilledRegion owned by our copy for the sheet; any not the recorded fill = row Check, ids named, nothing deleted.
  StrayNote, row text and help (bundle/Help/KeyPlan.html lines 34, 48) now say "delete it from the key plan, then use
  Remove Key Plans and Run".
- Tested: tests/KeyPlan.Core.Tests/RerunR3Tests.cs (run 2 with no key stray, copy holds one = Check, not Done). Local
  dotnet test 46/46 pass. Red: the old Core has no CopyStrays, so the test is compile-red against dist edd024d4 (the
  Revit-side read itself needs host H1).
- CI: `_shared/ci-public.sh key-plan key-plan/ci.json` started 22 Dec (log /tmp/kp-r3-ci.log, out /tmp/adsk-pub/key-plan-out).
  Then `_shared/repack-from-ci.sh key-plan 2026-12-22-r3fix`, then pages (make_pages.py temp copy, key-plan-revit only,
  update deploy-key-plan-revit-md5.txt). Not yet done at this note.
- Pages done: help regenerated in temp copy /tmp/kp-pages.lv80, only key-plan-revit/help copied in (md5 d8a256bacf20efc1e233f4e7d35fa9fc; eula, privacy, support unchanged); deploy-key-plan-revit-md5.txt updated. Remaining if this note is last: CI result + repack (dist zip md5).
- CI public run 50971879719: Revit 2024-2027 builds ok, tests 46 + 130 pass, 0 failed. Repacked from CI (`qa/2026-12-22-r3fix`): dist DLLs not in CI 0 of 8. **dist/KeyPlan.bundle.zip md5 d468bdf6402e061c48456c6e0dd21910.** Ready for QA r4 (fresh). Host H1 (stray in a copy) still UNVERIFIABLE until Windows Revit.

## QA r4 fix (22 Dec, builder): RESUME NOTE
- M1/m1 (source in): `Record.Owned/OwnedKnown` (field 10, "=uid,uid"; old records = unknown), `Item`, `Rerun.UserItems /
  CarriedHatches / KeepCopyOnRemove / UserItemsRow / RemoveKeptLine / Kind / HatchCategory` (Core/Rerun.cs). Host: `Read.Items`
  (OwnedByView, any kind) + `Read.Dependents` (Host.cs); Create snapshots the new copy's owned UniqueIds; run rows: carried
  hatches = Check "delete it from this sheet's key plan copy", user items/dependent views = Check named by kind + id;
  `Runner.Remove(doc, only, kept)` keeps a copy holding user items or dependent views (record kept, line listed in the dialog).
  Key plan strays now count detail items / detail groups / masking regions. Dialog (App.cs) + help 34/48/57 match.
- m2 (in): ScheduleSheetInstance boxes (not title-block revision schedules) join the overlap check; help says "view or schedule".
- Tests 54/54 local (RerunR4Tests 6, RerunR4OldApiTests 2). Red: RerunR4OldApiTests 2/2 FAIL on old Core 714cd013 (qa/2026-12-22-r4fix/red.txt).
- Next: CI ci-public.sh, repack-from-ci.sh key-plan 2026-12-22-r4fix, pages (help only), md5 file.
- CI public run 50979896838 PASS: Revit 2024-2027 build ok, tests 54 + 130, 0 failed, outputs 10 (qa/2026-12-22-r4fix/summary.json).
  Repacked (repack-from-ci.sh, 0 of 8 dist DLLs not in CI): **dist/KeyPlan.bundle.zip md5 a16a9d36f327bbb0502d5362012ad93d**.
- Pages: temp make_pages (/tmp/kp-pages.TbCQ), 216 other pages cmp-identical; only key-plan-revit/help copied in, md5
  2b855aaa8831597392da964dce43807c; eula/privacy/support unchanged; deploy-key-plan-revit-md5.txt updated. 375 px not rechecked (prose only).
- READY for fresh QA r5. Host-only (H4): Remove with a text note/region/detail item/dependent view in one copy keeps it and lists
  it; a Revit-made element appearing in a copy after creation would show as "item you added" (false Check, never a loss);
  a duplicated key-plan note the user edits inside a copy is in the snapshot and goes with the copy on Remove.
## QA r5 fix (22 Dec 06:40-, builder): RESUME NOTE
- Plan: M1 content fingerprints (Item.Sig, Record.Owned uid~sig, Rerun.EditedItems, fill edited keeps copy), m1 KeyNotes hash (field 11). Then red test on dist Core a16a9d36, CI, repack 2026-12-22-r5fix, pages.
- Source in (06:40): Item.Sig/Role, Record.Snapshot (uid~sig) + KeyNotes (field 11), Rerun.EditedItems / Fingerprint / NotesHash /
  KeyNotesChanged / KeyNotesRow / RemoveKeptFillLine; KeepCopyOnRemove(.., fillEdited). Host: Read.Sig (category, type, location,
  box in view, text + formatting + leaders, region boundary, line ends, dimension values, group members; throw = ""). Runner: snapshot
  with sigs + KeyNotes at copy time; run rows name changed items; notes-changed Done->Check; Remove keeps copy on edited item or
  edited fill, keeps an edited key plan fill. RerunR4Tests Made() now carries fingerprints. Tests 64/64 local. Red: RerunR5OldApiTests
  2/2 FAIL on dist a16a9d36 Core 9ce9e91f (qa/2026-12-22-r5fix/red.txt). Help 34/50/58, App.cs dialog, spec (Why copies), NEXT stop rule.
- CI started 06:40 (log /tmp/kp-r5-ci.log, out /tmp/adsk-pub/key-plan-out). Next: repack-from-ci.sh key-plan 2026-12-22-r5fix, pages.
- CI public run 50983334803 PASS: Revit 2024-2027 build ok, tests 64 key-plan + 130 Licensing, 0 failed, outputs 10
  (qa/2026-12-22-r5fix/summary.json). Repacked (repack-from-ci.sh, 0 of 8 dist DLLs not in CI): **dist/KeyPlan.bundle.zip md5
  d2a6ba8b9a4c5abe57bee68d509fb88f**; zip help has the fingerprint text.
- Pages: temp make_pages (/tmp/kp-pages.2frA), 219 other pages cmp-identical (link-coordinates-check-revit/help differs from
  another builder's source, not copied); only key-plan-revit/help copied in, md5 dc5ed268d04d1b21b1088429a96150ce; eula, privacy,
  support unchanged; deploy-key-plan-revit-md5.txt updated. 375 px not rechecked (prose only).
- READY for fresh QA r6. Host-only (H4): untouched copy still removed (fingerprint stable across reads/sessions); edited carried
  text / reshaped hatch keeps the copy, named; key plan label change = notes-changed Check. Stop rule in NEXT.md.
## QA r6 fix (22 Dec 07:13-, builder, CEO stop rule): RESUME NOTE
- Decision applied: Remove Key Plans is LIST-ONLY. `RemoveCommand` is `TransactionMode.ReadOnly`, no transaction; `Runner.ListOurs`
  -> Core `Remover.List(records, onlySheet, IRemoveHost)` lists our copies (sheet, view name, id) and our fills in the key plan,
  selects them (`Selection.SetElementIds`), dialog says "We don't delete anything; select these and press Delete if you want them
  gone." The Revit `RemoveHost.Delete` throws. Dead code gone: `Runner.Remove`, `Rerun.KeepCopyOnRemove/RemoveKeptLine/
  RemoveKeptFillLine`, `Product.RemoveTransactionName`, More options "Add key plans again..." (`RunOptions.RecreateRemoved`).
- Run start: a record whose copy view is gone (or a key-plan fill record for a sheet the key plan is not on, fill gone) is
  dropped; row `Rerun.CopyGoneRow` "What we made for X earlier was deleted, so we forgot it and treat this sheet as new."
  Copy kept but viewport deleted = placed again (Decide recreate always true).
- M1: `Record.FillSig` (field 12) = `Rerun.ShapeSig` (per edge kind, ends, mid point, arc centre + radius); `Found.CurrentFillSig`;
  `FillEdited` compares it (unreadable now = edited; older records: FillHash only). Host `Read.FillSig`; carried regions' Sig uses
  FillSig; detail curves use the full curve. Not covered: a region's edge line style (no GetLineStyleId in the API, checked 2027 xml).
- M2: Sig adds `IndependentTag.TagText` and every instance parameter value (`Rerun.ParamParts`, sorted by id).
- m1: neutral wording ("differs from what we drew", "N items not as we made them (... added, ... differs from what we drew)").
- Help, LISTING, SUBMIT, research/specs/key-plan-revit-SPEC.md updated. Tests 72/72 local (RerunR6Tests 5, RerunR6OldApiTests 2,
  R4/R5 tests moved to the `T.NotAsMade` row rule). Red: RerunR6OldApiTests 2/2 FAIL on dist d2a6ba8b Core fa010090
  (qa/2026-12-22-r6fix/red.txt); RerunR6Tests compile-red there (new API).
- Pages: temp make_pages /tmp/kp-pages.m8Rw, 227 others cmp-identical (copy-monitor-check-revit/help differs = another builder),
  only key-plan-revit/help copied in, md5 6c72471fef7055aa224a51a3d782c1c2; md5 file updated.
  OPEN: the EULA sentence "Remove Key Plans deletes only the copies and fills it made" lives in site/_tools/make_pages.py (not
  edited per brief): CEO to change it to "Remove Key Plans only lists and selects the copies it made; it never deletes".
- Sig skips the EDITED_BY parameter (changes whenever anyone borrows the element). CI run 50989703325 (07:21) superseded:
  restarted 07:25 after that edit (log /tmp/kp-r6-ci.log, out /tmp/adsk-pub/key-plan-out). Next: repack-from-ci.sh key-plan
  2026-12-22-r6fix, record dist md5 here.
- CI public run 50990301459 PASS: Revit 2024-2027 build ok, tests 72 key-plan + 130 Licensing, 0 failed, outputs 10
  (qa/2026-12-22-r6fix/summary.json). Repacked (repack-from-ci.sh, 0 of 8 dist DLLs not in CI): **dist/KeyPlan.bundle.zip md5
  fd0a477aa0e8b61110469ae12daeabcc**; zip help has the list-only Remove text.
- READY for fresh QA r7 (pre-host), except the EULA sentence in make_pages.py (CEO). Host H4 items in NEXT.md.
