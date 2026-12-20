# NEXT: host checks (Windows, AutoCAD 2025 / 2026 / 2027), riskiest first

Nothing below has run inside AutoCAD yet: the add-in is compiled on Windows CI only (no Windows host, 20 Dec 2026).
Host-free logic (counting, battery, voltage drop, checks, JSON, XLSX) is covered by Core unit tests.

- **H0 (riskiest, SPEC): do real FA plans carry a circuit per device?** 5+ public FA plan DWGs: % of FA blocks with a
  circuit attribute, % counted, blocks not matched. If most have none, Assign must do a 100-device floor in under
  2 minutes in the blind run; else add "assign by window per circuit with a running list" before listing.
- **H1 Block names.** Maker CAD blocks (System Sensor, Notifier, Edwards): dynamic blocks with visibility states
  resolve to their master name (one row each); nested one level and xref options count as stated; layer-0 children
  take the parent's layer; xref block names "XREF|NAME" read as NAME.
- **H2 Tables.** Placed on a layout at 3/32 in text: columns fit (width from the longest cell, capped at 40 chars:
  citations may wrap/overflow), title row merged, plot to PDF; rerun erases our tagged tables (XData tag "TABLE",
  app BRIGHTSTEP_FACALCS; SPEC said an Xrecord tag: XData on the table is the same idea) and places the new stack at
  the first old table's position and space.
- **H3 Speed and zoom.** 2,000 devices count in under 3 s (the palette does NOT recount on its own after an edit: since
  fix-r1 it hooks Database ObjectModified/Appended/Erased and shows "Drawing changed: count again"; it recounts on Count
  again, its own edits, our commands and a document switch);
  highlight + zoom uses ViewTableRecord CenterPoint in WCS: wrong when the view has a twist, a UCS or the target is
  not the origin, and in paper space through a viewport (zooms the paper). Fix with WCS->DCS if it fails.
- **H4 Writes.** Count writes nothing (handles and DBMOD unchanged after FACALCS with no edit and no out-of-date table; since fix-r1 FACALCS marks out-of-date placed tables STALE, one Undo step); palette edits write the
  setup Xrecord (inputs only, under document lock, not a command: check how Undo treats them); Assign and Place
  tables undo in one step each.
- **H5 Palette.** Device grid combo shows the office rows; editing a cell saves and recounts (LostFocus binding);
  the device table's "add row" works; Save refuses rows without a full source and shows why; trial dialog; ribbon
  button on the Add-ins tab.
- **H6 (fix-r1) Stale and not-counted.** After copying 20 strobes the hero says "Drawing changed: count again" and no
  PASS; a zoom from a Result row does NOT trigger it (ViewportTableRecord/ViewTableRecord ignored: check other objects a
  zoom or REGEN touches). Count again (= FACALCS) rewrites placed tables made before the edit (title STALE, every status
  cell CHECK, XData "STALE") in one Undo step; tables from before fix-r1 have no fingerprint and are marked too.
  Paper-space blocks: fire alarm ones = Check, others in "Other blocks not matched [layout X]"; an unloaded xref = Check
  line. Range refusal dialog on palette save (negative mA, allowance 150, margin 10, hours 4) and old values come back.
  Other-loads grid: rows saved per panel; unknown panel name refused.
- Blind `customer` run (FA designer persona): real FA plan to saved Excel with battery and voltage drop per panel in
  under 15 minutes, no help page.

## QA prehost-r1 minors not fixed in fix-r1 (20 Dec)
- m3 length parser strips commas ("1.000" = 1 ft, "1,5" = 15): treat a comma as ambiguous = refuse.
- m4 a picked length shows at 1 dp; a palette save re-parses it and turns "polyline" into "typed".
- m5 Devices-tab Count counts every reference of the name, not what is counted.
- m7 zoom on an xref child zooms to the whole xref.
- m8 nested children hidden by a dynamic-block visibility state are still read (host H1).
- m9 default words catch FIREPLACE, SMOKE_DAMPER, HORNET (safe, noisy).
Fixed in fix-r1: m1 (no-min-V Check now on its panel), m2 (hours < 24, margin < 20, alarm min below 5/15 = Check), m6
(help privacy line), m10 (NaN = Check). Buyer: NFPA 72-2016 and 2022 not offered (no verified final text); a candela
lookup and shipped screenshots of the placed table are still open (screenshots need the host).

## Known limits in v1 (by design, from SPEC)
Lumped drop only; no SLC limits; one row per candela setting; nested blocks one level; MINSERT listed, not counted;
the wire table is fixed (NEC Table 8, DATA-SOURCES.md), office overrides not in the UI yet.
