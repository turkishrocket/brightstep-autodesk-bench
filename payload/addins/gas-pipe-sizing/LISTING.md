# LISTING: Gas Pipe Sizing for AutoCAD (draft, 22 Dec 2026)

**Name:** Gas Pipe Sizing for AutoCAD ("gas pipe sizing chart" 3,600/mo, "gas pipe sizing" 2,400, "gas line sizing
calculator" 880, US exact, Keyword Planner 21 Dec). Check the Autodesk trademark guide before submit ("for AutoCAD" after the phrase).
**Price:** $9.99 a month or $89 a year, 14-day trial (SPEC).
**Platforms:** AutoCAD 2025, 2026, 2027 (and toolsets) on Windows. Not LT, not Mac.

**Short description:** Size every section of the natural gas piping you drew, from the meter, by IFGC Table 402.4(2), then label it.

**Description:**
Click the meter, press Size. Gas Pipe Sizing reads the gas lines you drew and the appliance blocks at their ends, finds
the longest run, and sizes every section by the longest length method of IFGC Table 402.4(2): Schedule 40 steel,
natural gas, under 2 psi, 0.5 in w.c. drop. You see each section's load in Btu/h and cfh, its size and the capacity at
that size, then write the size labels on the drawing and place a schedule table, or save a CSV.

Anything it can't read (a tee without a joint, a gap, a loop, a gas end with no appliance load, gas lines in an xref, a drawing with no unit set)
is listed (double-click a row to zoom to it) and gets no size, and labels stay off until it's fixed. It never guesses
a smaller pipe.

You or your engineer check the result against your local code and utility.

**Screenshots (to make on the host day):** 1. the window with a sized tree and the hero line; 2. labels on the plan
and the schedule; 3. the Checks tab with a gap and a tee without a joint.
