# SPEC: Fire Alarm Battery and Voltage Drop Calculation for AutoCAD (#186)

Written 20 Dec 2026 by the pain researcher from `research/IDEAS-2026-12-20-batch18.md` (row 186). The riser diagram
from the same counts (#187) is v1.1.
Build folder (proposed): `addins/fire-alarm-calcs/` (C#, AutoCAD .NET, .bundle for AutoCAD 2025-2027). Licence, trial
and bundle frame: `addins/title-blocks-excel` and `addins/_shared/Licensing`; XLSX writing: reuse
`title-blocks-excel/src/TitleBlocks.Core/RegisterXlsx.cs`; block name and attribute reading: reuse what
`addins/plant-schedule` and `addins/one-line-diagram` already do (dynamic block effective names, attribute maps).
Counting, the device table, battery and voltage drop maths and the report live in a host-free `FireAlarmCalcs.Core`
project (`net8.0`, `dotnet test` on the build Mac). Host runs: the AutoCAD suite of `addins/_shared/DesignAutomation`
once the APS card item clears, and the Windows host day.

**Spec only for 2027:** needs a Windows AutoCAD host. No .NET in AutoCAD LT or AutoCAD for Mac: neither is listed.

## Pain and who pays
Every fire alarm permit set must carry a battery (secondary power) calculation and a notification appliance circuit
(NAC) voltage drop calculation. California's hospital office writes it as policy: "All fire alarm drawings submitted
for approval shall include calculations demonstrating that the voltage at each notification appliance does not fall
below its listed minimum nameplate voltage" (HCAI PIN 63, effective 28 Apr 2016,
hcai.ca.gov/document/pin-63-fire-alarm-voltage-drop-and-testing). Permit files show the calcs done again per job on
each panel maker's own worksheet (Portland ME permit PDFs 2013-2018, parcelsfolder.portlandmaine.gov, e.g.
`.../2016-01088 Fire Alarm System/2. Documents/Voltage Drop Calcs.pdf`; Puyallup WA point-to-point report with
20.4 V start, 16 V minimum, 19.41 V end of line, permits.puyallupwa.gov/Portal/Permit/GetFile/140131). Today the
designer counts the device symbols on the plan by hand, types them into a maker's calculator (Honeywell CLSS, System
Sensor, Eaton: free, one brand each, no CAD link) or an Excel sheet, and does it again at every revision. A submitter
asks the Mike Holt forum for an Excel power user to build the formula sheet
(forums.mikeholt.com/threads/fire-alarm-battery-and-voltage-drop-calculations.2575711, date not read: 403).
People pay: **FireDeck Submittals $29.99/mo** (battery calc, voltage drop, device matrix; Capterra/GetApp);
Fiverr "design fire alarm system with riser, voltage drop and battery calculation" **$100-200 a job**; AlarmCAD
(price not read). Marketplace: **no fire alarm calculation add-in** (view #151: first page is Revit placement and
wiring tools).
Search (Keyword Planner US exact, 20 Dec, `kp/us21-2026-12-20.tsv`, `kp/us22-2026-12-20.tsv`): "fire alarm drawings"
390 ($5-14), "fire alarm design" 320 ($3.38-14.74), "fire alarm riser diagram" 110, "fire alarm design software" 70
($3.85-19.49), "fire alarm shop drawings" 70, "fire alarm plans" 70, "fire alarm battery calculation" 50, "fire alarm
battery calculator" 50, "fire alarm voltage drop calculator" 50, "fire alarm autocad" 10.
All year: yes. Repeat: fire alarm designers at FA contractors and MEP firms, every permit submittal and every
revision (weekly at a busy FA contractor).

**How we beat the leaders:** counts come from the plan the designer already drew (FireDeck and the maker calculators
make them type counts); any panel brand, because the user's device table holds the data-sheet currents; every number
traces to highlighted blocks, and anything not counted is listed, so no reviewer gets a short total.

## Stories (v1)
1. **Run it.** I run `FACALCS`. A palette opens on the **Devices** tab: every block name in the drawing whose name or
   layer matches the fire alarm defaults (`FA`, `FIRE`, `SMOKE`, `HORN`, `STROBE`, `PULL`, `DET`, `SPKR`; editable under
   Details) with its count. For each block I pick a row from my device table (or leave it "not fire alarm").
2. **My device table.** The table is mine, saved as an office JSON file and exportable: device name, type (SLC
   device, NAC appliance, panel/power supply load, other), standby current (mA), alarm current (mA), minimum listed
   operating voltage (V, NAC only), candela or setting (optional label), and a **required citation**: maker, model,
   data sheet number or title, revision/date, page. A row without a citation cannot be saved. We ship **no current
   values**: the table starts empty, with one greyed example row whose numbers are labelled "example, not a real
   device".
3. **Circuits.** On the **Circuits** tab I say where each device's circuit comes from: a block attribute (I pick the
   tag, e.g. `CIRCUIT`, `NAC`, `ADDR`; values like `N1-2` or `NAC-1` are read as text) or, when my blocks have none,
   "Assign": I select devices in the drawing and type the circuit name; the name is stored as XData on those block
   references (input, not a result). I add panels (name, panel standby and alarm current with citation, NAC rating
   per circuit in A, NAC output voltage at end of battery discharge with citation, default blank) and say which
   circuit names belong to which panel (prefix rule `N1-*` -> FACP-1, or a list).
4. **Lengths.** Each NAC needs a length to its last appliance. I either pick a polyline (its length is read; the wire
   route drawn in plan) or type the length. A vertical/routing allowance % (default 0, shown on the result) and the
   wire gauge (12, 14, 16, 18 AWG, solid or stranded) are per circuit, default from Details.
5. **Result.** The hero shows per panel: **battery required Ah**, the battery I picked from my list and PASS or
   CHECK, and the count of NACs with PASS / CHECK. Below: a battery table per panel (rows by device type: qty,
   standby mA each, alarm mA each, totals), and a voltage drop table per NAC (devices, total alarm current, NAC
   rating, length, gauge, ohms/1000 ft, drop V, end-of-line V, minimum V, PASS/CHECK). Clicking any row highlights
   those blocks (transient graphics) and zooms to them.
6. **Checks.** A second tab lists everything not counted or not proven, with zoom: "14 blocks named SD-2 have no
   device row", "3 devices have no circuit", "NAC N1-3 has no length", "Panel FACP-1 has no end-of-discharge voltage
   cited", "Device row Horn Strobe 15cd has no minimum voltage". The hero shows "Not counted: 17 devices" in amber
   whenever the list is not empty. **Nothing in Checks enters a total, and a total with any Check on its panel is
   labelled "incomplete", never PASS.**
7. **Deliver.** "Place tables" puts native AutoCAD Tables (battery per panel, voltage drop per NAC, device legend with
   citations) at a picked point, usually on a layout sheet so they plot with the set; a rerun replaces them (found by
   an Xrecord tag). "Save Excel" writes `<drawing> Fire Alarm Calcs.xlsx`: Battery, Voltage Drop, Devices (one row
   per counted block with handle, layer, circuit), Checks, Settings (hours, margin, wire table, device table with
   citations, date, drawing name).

## How it calculates (the 80%)
- **Counting:** block references in model space (and inside nested blocks one level down, Details: on) by effective
  name (dynamic blocks resolve to their definition name). Each counted block = one device of its row. Anonymous
  blocks with no effective name, blocks on frozen/off layers (Details: include, default no), and blocks inside xrefs
  (Details: include, default no) are listed in Checks with their counts.
- **Battery (secondary power):** per panel,
  `Ah = (sum standby A x standby hours + sum alarm A x alarm hours) x (1 + margin)`.
  Defaults: standby 24 h, alarm 5 min (0.0833 h); "voice evacuation system" check box sets alarm 15 min; margin 20%.
  These defaults are shown on the result ("24 h / 5 min / +20% margin") and in Settings. The builder reads the NFPA 72
  secondary-power clauses in NFPA's free read-only copy of the 2019 and 2022 editions and cites the exact section for
  each default in `DATA-SOURCES.md`; sources we read disagree on the margin in the 2022 edition (20% vs 25%:
  open-exam-prep.com NICET guide 6.3 vs ecmag.com, both unverified against the code text), so **the margin is a
  user choice of 20% or 25% labelled with the edition**, default 20% only if the builder's read confirms it for the
  edition named; otherwise the default label says "check your adopted edition". Standby and alarm loads include the
  panel's own current and every SLC device; NAC appliances add alarm current only (standby = their table value,
  normally 0). Battery size: the smallest battery in my battery list (Ah values I keep, e.g. 7, 12, 18, 26, 33, 55)
  that is >= Ah required; above the panel's maximum charger Ah (from the panel row, cited) = CHECK.
- **NAC load:** sum of alarm currents of the appliances on the circuit vs the circuit's rating: over = CHECK.
- **Voltage drop (lumped, all load at the end of the line, the conservative method):**
  `drop = I_total x 2 x L x (ohms per 1000 ft / 1000)`; `end-of-line V = start V - drop`.
  Start V = the panel's cited NAC output at end of battery discharge; if blank, **CHECK** (we never default it; the
  typical 20.4 V in HCAI PIN 63 is shown as a hint, not used). Minimum V = the highest minimum listed voltage of any
  appliance on the circuit (from the device rows); blank = CHECK. Optional "spare %" (HCAI PIN 63 asks for 10% on
  visible circuits in California) reduces the allowed drop, off by default. Wire ohms per 1000 ft: uncoated copper
  from NEC Chapter 9 Table 8 (the builder cites each value line by line in `DATA-SOURCES.md`; editable per office).
  End-of-line V < minimum = CHECK with the shortfall in volts and the length at which it would pass.
- **Not in v1 totals:** point-to-point voltage drop (v1.1: needs device order along the circuit), SLC wire
  capacitance/resistance limits, 24 V auxiliary power outputs, separate NAC power supplies feeding other NACs
  (enter them as a panel with their own battery: supported; daisy-chained supplies: Check), candela-to-current
  lookup (the device row carries the current for one setting: one row per setting), voice amplifier wattage.

## Decisions
- **Currents only from the user's cited device table, never our numbers** (owner brief). No shipped data sheet
  values, no "typical" currents, no maker library in v1. A device row without a citation cannot be saved. The device
  legend table and Excel print the citation of every row used, so a reviewer can check each current.
- **Unsure = Check, never a better number** (life-safety, irrigation lessons). Missing start voltage, minimum voltage,
  length, circuit, device row or charger limit = Check; any Check on a panel makes that panel's result
  "incomplete". Lumped voltage drop is the conservative choice; point-to-point (smaller drops) waits for v1.1.
- **Stateless and drawing-wide.** Every Count reads everything again; no stored results, no "what changed" stamps
  (irrigation IRRSCHEDULE lesson). Stored in the drawing: circuit XData the user typed, the Xrecord naming placed
  tables, and the palette settings for this drawing (panels, lengths) in one named dictionary.
- **No guessing of circuits from geometry** (inspection-report lesson): no tracing of wiring lines to infer which
  device is on which circuit. Circuit = attribute or explicit Assign.
- **Help text and EULA:** "This tool does the arithmetic; the designer of record checks the inputs, the adopted code
  edition and the data sheets." One line, also in Settings. Every help sentence about defaults is checked against the
  code (search-sites B60 lesson).
- **Simplicity:** one command, one palette, three tabs (Devices, Circuits, Result) plus Checks; hours, margin, wire
  table, layer filters, nested/xref options under "Details".
- **Units:** mA and A shown as typed; lengths in ft when INSUNITS is inches/feet/unitless (one-line note), m when mm/m
  (wire table then in ohms/km, converted and tested both ways).
- **Checkbox wording:** check / checked / uncheck.

## Inputs and outputs
In: the open drawing (block references, attributes, polylines), the office device and battery tables (JSON), clicks.
Out: transient highlights; XData on assigned blocks; native AutoCAD Tables on layer `FA-CALCS`; XLSX with Battery,
Voltage Drop, Devices, Checks, Settings.

## API (GA)
AutoCAD .NET: `BlockReference` (`DynamicBlockTableRecord` for effective names, `AttributeCollection`),
`BlockTableRecord`, `Polyline`/`Line` (`GetDistanceAtParameter` / length), `ResultBuffer` XData with a registered app
name, `DBDictionary` + `Xrecord`, `Table`, `TransientManager`, `Editor.GetSelection`, `PaletteSet`, one read
`Transaction` per Count, one write `Transaction` per Assign and per table placement. XLSX via `RegisterXlsx`. No
preview APIs, no cloud services, no undocumented APIs.

## Not in v1
Riser diagram (#187, v1.1 from the same counts), point-to-point voltage drop, candela/strobe synchronisation checks,
device spacing or coverage (NFPA 72 Ch. 17/18 layout: a separate product if asked), maker device libraries, SLC
loop calcs, Revit, BricsCAD, LT, Mac.

## Test plan
Unit (no host, build Mac, `dotnet test` on `FireAlarmCalcs.Core`):
- Battery by hand: panel 120 mA standby / 300 mA alarm + 40 SLC devices at 0.3 mA / 0.3 mA + 20 appliances at
  0 / 100 mA: standby 0.132 A x 24 h = 3.168 Ah; alarm (0.312 + 2.0) A x 0.0833 h = 0.1927 Ah; sum 3.3607 x 1.20 =
  4.033 Ah -> 7 Ah from list [7, 12, 18]. Voice: alarm 0.25 h. Margin 25% variant. Test currents are test fixtures
  labelled fake, never shipped.
- Voltage drop by hand: 1.5 A, 300 ft, 14 AWG solid at the cited Table 8 value (taken from DATA-SOURCES, not
  hard-coded): drop = 1.5 x 600 x R/1000; start 20.4 V typed as a panel input; compare with the Puyallup and
  Portland sample sheets' arithmetic (recompute their published inputs, expect their outputs within rounding).
- Checks: each missing input (start V, min V, length, circuit, device row, citation, charger limit) gives exactly
  one Check row and turns its panel "incomplete"; no Check row value enters any total.
- Counting on 30 hand-made drawings: dynamic blocks with visibility states, anonymous blocks, nested one level,
  frozen layers, xref blocks, same block name on two circuits, attribute value with spaces or lower case
  (`n1-2` = `N1-2`), Assign XData overriding an attribute (XData wins, listed in Settings).
- Invariants on 500 random drawings: counted + Check device count = total fire alarm block count; every device
  counted once; same drawing = same result.
- Units: ft and m, ohms/1000 ft and ohms/km round-trip; every unit word in the parser map.
- Device table JSON round-trip; a row without citation is refused.
Host (Windows, AutoCAD 2025-2027; DaHarness.AutoCAD for the database part), riskiest first:
- **H0 (riskiest): do real fire alarm plans carry a circuit per device?** Collect 5 or more public FA plan DWGs
  (public bid sets, permit files with DWGs, maker sample drawings with a licence to use) and record per drawing: % of
  FA blocks whose circuit comes from an attribute, % counted at all, blocks not matched. If the common drawing has no
  circuit attribute, Assign must take under 2 minutes for a 100-device floor in the blind run; otherwise v1 adds
  "assign by window per circuit with a running list" before listing.
- H1: effective names of dynamic and anonymous FA blocks from maker block libraries (System Sensor, Notifier,
  Edwards CAD blocks) resolve to one row each; nested and xref options count as stated.
- H2: placed tables read at 1/8" on a layout, plot to PDF, citations column wraps; replace on rerun keeps position.
- H3: 2,000-device drawing counts in under 3 s; highlights and zoom work through paper-space viewports.
- H4: Count writes nothing (handles and database unchanged before/after); Undo removes Assign XData and placed tables
  each in one step.
- Blind `customer` run (fire alarm designer persona): from a real FA plan to a saved Excel with battery and voltage
  drop per panel in under 15 minutes, no help page; the persona can say which devices were not counted and where each
  current came from.

## Price
$12.99 a month or $99 a year, 14-day trial with every feature (FireDeck $29.99/mo; Fiverr $100-200 a job).

## Listing
Name: "Fire Alarm Battery Calculation and Voltage Drop for AutoCAD" (the phrases people type: "fire alarm battery
calculation" 50, "fire alarm voltage drop calculator" 50; check the trademark guide and the name limit before submit;
fallback "Fire Alarm Battery Calculation for AutoCAD"). Short: "Counts the fire alarm devices on your plan by panel
and circuit, then gives battery amp-hours and NAC voltage drop from your own data-sheet currents, to tables and
Excel." Phrases it carries: "fire alarm battery calculation", "fire alarm voltage drop", "fire alarm calculations",
"fire alarm design". Say plainly: you enter currents from your data sheets; lumped voltage drop in v1; the designer
of record checks the inputs and the adopted code edition.

## Kill rule
Listed 90 days with fewer than 3 paid subscriptions and fewer than 15 trials: unlist and stop work. If H0 shows the
common drawing has no circuit data and Assign misses the 2-minute floor target after one fix round, do not list.
After a third QA round that finds a flattering number (a PASS that should be a Check), cut the affected output from
v1 (life-safety stop rule).
