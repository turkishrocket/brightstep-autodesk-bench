# Listing: Fire Alarm Battery Calculation and Voltage Drop for AutoCAD

> The STORE COPY block is the only text a buyer sees; give blind testers only this block. Everything under INTERNAL is
> for the team. Written by the builder 20 Dec 2026 from SPEC.md and the help page (`bundle/Help/FireAlarmCalcs.html`);
> no claim beyond them. Name: check the Autodesk trademark guide and the name limit first (fallback "Fire Alarm
> Battery Calculation for AutoCAD").

## STORE COPY (paste as is; US English)

**Name:** Fire Alarm Battery Calculation and Voltage Drop for AutoCAD

**Price:** $12.99 a month or $99 a year per user. 14-day free trial with every feature.

**Documentation URL:** https://brightsteptech.com/apps/fire-alarm-calcs/help/

**Short description (card):**
Counts the fire alarm devices on your plan by panel and circuit, then gives battery amp-hours and NAC voltage drop
from your own data-sheet currents, to tables and Excel.

**Long description:**
Stop counting device symbols by hand and typing them into a maker's calculator at every revision. Run FACALCS and
the fire alarm calculations come from the plan you already drew.

- Blocks in model space are counted when their name or layer carries one of your filter words (FA, FIRE, SMOKE,
  HORN, STROBE and others; you can change them). Blocks inside loaded xrefs are counted when you check "Count blocks
  inside xrefs" (off by default); otherwise they are a CHECK line with their count. Fire alarm blocks on a layout
  (paper space) are not counted: they are a CHECK line. An xref that isn't loaded is a CHECK line. Blocks with none of
  your filter words are listed on the Devices tab as "Other blocks not matched" with name and count: map one to a
  device row to count it. Dynamic blocks count under their real name.
- Your own device table: standby and alarm current, minimum voltage and the data sheet each value came from. Any
  panel brand. We ship no currents; you enter them from your data sheets, and the source prints next to every row.
- Circuits from a block attribute, or select the devices and assign a circuit name.
- Fire alarm battery calculation per panel to NFPA 72-2019: 24 h standby, 5 min alarm (15 min for voice), at least
  20% safety margin (you can type a larger one). Other loads per panel (relays, duct detectors, door holders, power
  supply loads) add to its battery. The battery is picked from your sizes and checked against the charger limit.
  NFPA 72-2016 and 2022 are not covered in this version: their final text was not checked.
- Fire alarm voltage drop per NAC, for 24 V DC NACs only (12 V panels aren't covered): lumped (all load at the end
  of the line), solid or stranded 18 to 12 AWG copper from NEC Chapter 9 Table 8 (75 C), end-of-line voltage against
  the highest appliance minimum, the shortfall and the length that would pass.
- Nothing is guessed: every missing input is listed, and a panel with anything missing is marked incomplete, never
  PASS. Edit the drawing and the palette says "Drawing changed: count again" instead of an old PASS. Every typed
  number is checked against a plausible range, so a slip like 260 Ah for 26 is caught before it counts. Click any row
  to highlight and zoom to its blocks.
- Native AutoCAD tables for the permit set (replaced in place on rerun) and an Excel workbook with Battery, Voltage
  Drop, Devices, Checks and Settings. Each carries your Project, Designer and Date, the code edition and margin, and
  when it was counted.

What it won't do: point-to-point voltage drop, SLC loop limits, device spacing or riser diagrams. It does the
arithmetic; the designer of record checks the inputs, the adopted code edition and the data sheets. AutoCAD LT and
AutoCAD for Mac aren't supported.

**Keywords:** fire alarm battery calculation, fire alarm voltage drop, fire alarm calculations, fire alarm design,
NAC voltage drop, secondary power, battery calculator, fire alarm drawings, NFPA 72

## INTERNAL
- Phrases (KP US exact, 20 Dec 2026, SPEC): "fire alarm drawings" 390, "fire alarm design" 320, "fire alarm battery
  calculation" 50, "fire alarm battery calculator" 50, "fire alarm voltage drop calculator" 50.
- 20 Dec 2026 text update: 2019 edition only, other loads, solid/stranded wire, stale-result CHECK, not-matched list,
  Project/Designer/Date line, plain license wording (no pre-listing note).
- Shots (after host QA): 1) palette hero with two panels; 2) Devices tab with counts and rows; 3) Checks tab with a
  highlighted block; 4) placed tables on a layout; 5) the Excel Battery sheet.
