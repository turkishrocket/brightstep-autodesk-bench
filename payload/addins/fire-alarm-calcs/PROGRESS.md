# Fire Alarm Calcs progress

Builder build v1, 20 Dec 2026 (from research/specs/fire-alarm-calcs-autocad-SPEC.md, copied to SPEC.md). Not graded by
the builder: needs `autodesk-qa-gate` and a Windows AutoCAD host run (NEXT.md).

## State
| Part | Where | Evidence |
|---|---|---|
| Core (host-free, netstandard2.0) | src/FireAlarmCalcs.Core: Model, Units, WireTable, Calc (count, battery, lumped VD, checks), JsonFile, Report + multi-sheet Xlsx | tests below |
| Unit tests (net8, build Mac) | tests/FireAlarmCalcs.Core.Tests: hand arithmetic (SPEC battery 4.0328 Ah -> 7 Ah, 14 AWG 300 ft 2.763 V), published examples (DATA-SOURCES s4, s5), every missing input = Check + no PASS, 500 random drawings invariant | see log lines |
| Host layer | src/FireAlarmCalcs.AutoCAD: Commands (FACALCS, FACALCSASSIGN, FACALCSLENGTH, FACALCSTABLES, FACALCSEXCEL), Dwg (read blocks, XData, setup Xrecord, tagged tables), Palette (WPF, 4 tabs + Details), transient highlight + zoom | compiled; never run in AutoCAD |
| Sources | DATA-SOURCES.md: NEC Table 8 (machine-read by a test), NFPA 72-2019 10.6.7.2.1 / .1.1 (20%) / .1.2 (15 min voice), 2022 draft 1.25, HCAI PIN 63 | read 20 Dec |
| Pages | site/fire-alarm-calcs/{help,privacy,eula,support}, deploy list site/_tools/deploy-fire-alarm-calcs-md5.txt | 375 px OK; not deployed |

## Decisions and deviations from SPEC
- Placed tables are found by XData "TABLE" (app BRIGHTSTEP_FACALCS) on each Table, not an Xrecord: same effect, simpler.
- Citation typed as one "maker; model; data sheet; revision; page" cell in the palette (all five required).
- Margin choice: 20% labelled NFPA 72-2019 10.6.7.2.1.1 (verified text); 25% labelled 2022 1.25 aging factor (first draft only).
- Unitless drawing: typed lengths in ft; a picked route polyline is refused (type it): never a guessed unit.
- Filter words match whole name parts (FA never matches FACADE); words of 4+ letters also match a part's start.
- Nested blocks inside a counted or listed FA block are never counted or listed again; nested inside other blocks count once per parent reference.
- Devices with no circuit / circuit on no panel make EVERY panel incomplete (we cannot know which panel they belong to).
- Wire table fixed in v1 (no office override UI). No DesignAutomation harness suite (not cheap today).

## Log
- 20 Dec 12:00 RESUME: folder created from SPEC; data-sources agent running; next Core.
- 20 Dec 12:08 RESUME: Core written (Model, Units, WireTable, Calc, Json, Report+Xlsx) and CalcTests; next CountTests, then first build-Mac test run.
- 20 Dec 12:17 RESUME: Core tests 34/34 target; DATA-SOURCES.md done (agent). Next: AutoCAD host layer (Commands, Palette, Dwg).
- 20 Dec 12:21 RESUME: host layer written (Commands, Dwg, Palette); ci/ci.json; next compile on build Mac, then CI.
- 20 Dec 12:29 RESUME: help, LISTING, SUBMIT written; CI running (bg, /tmp/fac-ci.log); next NEXT.md, pages, then repack after CI.
- 20 Dec 12:32 RESUME: pages generated in temp copy (FAC block added to site/_tools/make_pages.py), copied back only site/fire-alarm-calcs/*, other pages md5 unchanged except one-line-diagram/help which differs the same way without our block (pre-existing, not copied); deploy list site/_tools/deploy-fire-alarm-calcs-md5.txt; 375 px: scrollWidth 375 on all 4. Next: CI result, repack.
- 20 Dec 12:38 RESUME: CI r0 PASS (163 tests, outputs 8) on pre-fix palette; palette fix (commit edits before reset; device-grid edits kept until Save); CI r1 running.
- 20 Dec 12:47 RESUME: CI r1 PASS on final code (summary.json 12:46, 163 tests, 0 failed, outputs 8); dist repacked from CI DLLs (qa/2026-12-20-ci-r1/md5.txt: 0 of 6 not in CI); zip md5 54ca90f496383950a7b1951a3f28cf43. Builder done; next = autodesk-qa-gate (fresh) + Windows host (NEXT.md).
- 20 Dec 13:35 RESUME: fix-r1 started (QA prehost-r1 M1-M3 + buyer items); reading code. Hard stop 14:25.
- 20 Dec 13:52 RESUME: Core fix-r1 written (Ranges, OtherLoad, Editions 2019 only, NotMatched/paper/unresolved xref, Fingerprint+Stamp+Stale) + tests/FixR1Tests.cs; next: build-Mac test run, then host layer.
- 20 Dec 13:45 RESUME: Core tests 47/47 on build Mac (13 new in FixR1Tests incl. 600-run fuzz). Pages/help/LISTING fixed by docs helper (deploy md5 list updated, 375 px OK). Next: host layer (palette stale + ranges + aux grid + edition/project; paper space + unresolved xref read; table stamp/stale).
- 20 Dec 13:48 RESUME: host layer edited (palette stale on DB events + Count again = FACALCS, range refusal at save, other-loads grid, edition/project/designer, not-matched list; Dwg paper space + unresolved xref; tables tagged with fingerprint, FACALCS marks out-of-date tables STALE). CI r2 started (/tmp/fac-ci2.log).
- 20 Dec 13:56 RESUME: CI r2 built 2025/2026/2027 OK, 1 test failed on Windows (date format culture in Stamp): fixed with InvariantCulture; red proof qa/fix-r1-red/red.log 11/11 FAIL on old Core c2a21eeb. CI r3 running.
- 20 Dec 14:01 RESUME: fix-r1 done, NOT graded. CI r3 PASS (176 tests incl. 47 Core, 0 failed, outputs 8, AutoCAD 2025/2026/2027 built; qa/2026-12-20-ci-r3/). dist repacked from CI DLLs (0 of 6 not in CI): zip md5 a62f79b6269dca05edb5be3a68992e3f. Red proof qa/fix-r1-red/red.log: 11/11 QA cases FAIL on old Core c2a21eeb. Pages: deploy md5 list updated 13:56 (help/support wording aligned to code; 375 px checked by helper before that last one-phrase change). Next: fresh autodesk-qa-gate pre-host r2, then Windows host (NEXT.md H0-H6).
- 20 Dec 14:19 RESUME: fix-r2 started (QA prehost-r2 M1 voltage ranges, M2 listing/help wording). Hard stop 14:42.
- 20 Dec 14:20 RESUME: M1 Core done (Ranges.MinVolts 8-33 V, Ranges.StartVolts 16-30 V replace Volts 0-600; Calc/Model/Palette use them) + tests/FixR2Tests.cs (U29, U30, office save refused, edges, 500-run fuzz). Next: build-Mac test run, then M2 wording.
- 20 Dec 14:21 RESUME: M2 wording done in LISTING.md + bundle/Help (model space counted; xref blocks only with Count blocks inside xrefs, else Check; paper space = Check; voltage bounds paragraph). Next: test result, CI, repack, pages.
- 20 Dec 14:22 RESUME: CI r4 started (ci-public.sh, /tmp/fac-ci-r4.log, out /tmp/adsk-pub/fire-alarm-calcs-out); build-Mac Core tests running (/tmp/fac-r2-test.log). Next: repack-from-ci.sh fire-alarm-calcs 2026-12-20-ci-r4, pages.
- 20 Dec 14:24 RESUME: pages regenerated in temp copy /tmp/facpages: only fire-alarm-calcs/help changed (others md5 same, no other site page differs); help copied back, deploy md5 list updated (help 5859f8e9...); 375 px: scrollWidth 375, 0 elements past 376, white body. Waiting: build-Mac tests, CI r4.
- 20 Dec 14:24 RESUME: build-Mac Core tests 53/53 PASS (fuzz test fixed: a refused device row leaves no NAC row). First CI r4 stopped (old test); CI r4 restarted.
- 20 Dec 14:28 RESUME: fix-r2 done, NOT graded. CI r4 PASS (182 tests incl. 53 Core, 0 failed, outputs 8, AutoCAD 2025/2026/2027; qa/2026-12-20-ci-r4/). dist repacked from CI DLLs (0 of 6 not in CI): zip md5 0a3c779e18bcdf68819b3eb3c8ad624a. M1: Ranges.MinVolts 8-33 V, Ranges.StartVolts 16-30 V (our stated sanity bounds, help says so); palette refuses, loaded = Check + INCOMPLETE; FixR2Tests U29/U30/office save/edges/500-run fuzz. M2: LISTING + help say model space counted, xref blocks only with the checkbox, paper space = Check (no code change). Help page deploy md5 5859f8e9..., 375 px OK. Next: fresh autodesk-qa-gate pre-host r3, then Windows host (NEXT.md).
- 20 Dec 14:50 RESUME: fix-r3 started (QA prehost-r3 M1 ranges table, M2 route handle+stale, M3 privacy). Hard stop 16:40.
- 20 Dec 15:12 RESUME: Core+host fix-r3 code written (Ranges.Table per field with slip guess, route handle re-read + fingerprint, battery list named, hero NaN, comma, office reload, drop >10 V Check); docs fork running (help/privacy/listing/pages). Next: tests FixR3Tests, build-Mac run, red proof, CI.
- 20 Dec 14:57 RESUME (docs fork): help/bundled help/LISTING/make_pages FAC updated for r3 M2 (stale scope + route re-read), M3 (license call during trial), m4 (help only), m5, m7, ranges; help/privacy/support regenerated (only those 3 changed site-wide), deploy md5 list updated, 375 px OK on 4 pages. EULA unchanged (m4 EULA s.4 sentence open).
- 20 Dec 15:07 RESUME (resume builder): FixR3Tests.cs already on disk (M1 table/slips/W01-W05/V11/600-run fuzz, M2 route edit/erase/fingerprint drawing-wide, m1 m2 comma). Next: build-Mac test run.
- 20 Dec 15:13 RESUME: step 1 build-Mac Core tests 72/72 PASS (/tmp/fac-r3-test.log; one fix: battery-list Check text named the value twice, Calc.cs:257). Step 2 red proof qa/fix-r3-red: 10/10 r3 cases FAIL on shipped r2 Core b1d0a247 (zip 0a3c779e), control passes (red.log); same file 11/11 PASS on fix-r3 source (green.log). Next: CI r5.
- 20 Dec 15:14 RESUME: CI r5 started (ci-public.sh, /tmp/fac-ci-r5.log, out /tmp/adsk-pub/fire-alarm-calcs-out). Next: repack-from-ci.sh fire-alarm-calcs 2026-12-20-ci-r5.
