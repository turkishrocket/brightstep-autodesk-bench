# NEXT: Gas Pipe Sizing for AutoCAD

Host-day plan (spec Test plan, riskiest first). Nothing here has been run inside AutoCAD yet.

| Step | What | Pass |
|---|---|---|
| H0 | 5+ public gas plans/risers (bid sets, permit samples): per drawing, % of appliances reached from the meter with no blocking Check; drawn length vs noted length within 5% | 3 of 5 usable as drawn, else "length from text" before listing (or backlog) |
| H1 | 2,000-segment plan: Size under 3 s; double-click a section highlights it and its path | measured (Core alone: test Two_thousand_segments_size_fast) |
| H2 | Labels and schedule plot at 1/8"; Size again + Write labels replaces ours and keeps an edited label (Xdata hash survives save/reopen) | visual + reopen |
| H3 | Undo removes Write labels / Place schedule in one step; Size alone leaves DBMOD unchanged | DBMOD read before/after |
| Blind | `customer` (MEP plumbing designer): drawn tree to labels + CSV in under 10 minutes; can say what was not sized and why | |

Open questions for host QA
- MText.Contents round-trip: the label hash is taken on `mt.Contents` after append; confirm AutoCAD does not rewrite it on save.
- Effective name of dynamic blocks and GeometricExtents of rotated appliance blocks (extents box is axis-aligned: a
  rotated long block may hold another pipe's end: that shows as "Gas end inside 2 blocks", a Fix, not a wrong size).
- Polyline2d/3d vertex-at-parameter reading (Reader.cs) on old-style polylines.
- Ribbon icon still shows the generic pipe drawing from pipe-takeoff's make_cuix.py: draw a gas-specific one.

v1.1 backlog (spec): PE table 402.4(21), branch length method (only after Appendix A Example 3 and a blind designer agree), arcs.

QA pre-host r1 (22 Dec) left for later (not text/code mismatches)
- m2: MLine / Xline / Ray on a gas layer are ignored with no row (curves inside blocks are now a Note, any Curve type).
- m3: a hand-edited label keeps its old size with a Note; say it also in the hero line and the CSV.
- m4 (spec side): the spec says "palette"; the code opens a modal window. Listing now says window/double-click.
- Host day: MINSERT array box (Reader.ArrayBox) and nested/xref block extents (corners transformed, axis-aligned) vs real objects;
  xref sub-handles "insert:xHANDLE" zoom to the xref insert; xref clip is not read (a clipped-away appliance still counts).
- H0 must measure how often the 12 in "Loads not read" rule fires on real plans (valves, furniture, title blocks): each is one
  "NAME = not an appliance" line, stored in the drawing.
