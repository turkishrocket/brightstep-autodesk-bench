# Listing: Fire Truck Turning Radius for AutoCAD

> The STORE COPY block is the only text a buyer sees; give blind testers only this block. Everything under INTERNAL is
> for the team. Written 20 Dec 2026 (builder run) from SPEC #209 and the help page `bundle/Help/FireTruckTurning.html`
> (generated to `site/fire-truck-turning/help/`, not deployed); no claim beyond them.
> **Open decision for the CEO:** the SPEC's listing name is "Fire Truck Turning Radius for AutoCAD" (the phrase "fire
> truck turning radius", 480/mo); `Product.Name` in code, the bundle, the CUIX and the site pages say "Fire Truck
> Turning for AutoCAD". Pick one before submit; if the listing name wins, change Product.cs and rerun make_pages.py.
> Check Autodesk's trademark guide for "for AutoCAD" first. "AutoTURN" (Transoft's mark) never appears in name or keywords.

## STORE COPY (paste as is; US English)

**Name:** Fire Truck Turning Radius for AutoCAD

**Price:** $14.99 a month or $119 a year per user. 14-day free trial with every feature.

**Documentation URL:** https://brightsteptech.com/apps/fire-truck-turning/help/

**Short description (card):**
Draw your fire department's truck turning through your site plan: swept path, wheel tracks and every curb or wall it hits, ready for the fire review.

**Long description:**
The fire marshal wants a turning exhibit with the city's own truck. Type the truck once from the department's turning
data sheet, pick the drive path, and get the swept path in your drawing.

- Your truck, typed once: wheelbase, overhangs, widths and the curb-to-curb radius or tire angle per side, each in
  in, ft, mm or m. The form shows the computed curb-to-curb, wall-to-wall and inside radii as you type, and tells you
  when the sheet's own numbers disagree. Saved in your vehicle library for every drawing.
- Pick a polyline, line or arc for the front axle, or pick two lane lines for a corner turn at the tightest radius the
  truck can hold (or one you type).
- You get the body envelope with a light hatch, the wheel tracks, the truck outline every 20 ft, and a vehicle data
  table with the sheet's source and the result.
- Conflicts: pick your curb layers (the wheels may not cross; the body may overhang) and wall layers (buildings, gates,
  posts, dumpster enclosures). Every object the truck touches is marked in red and listed with its stations and how
  far inside. Add a clearance buffer if your reviewer asks for one.
- Never better than the truth: if the path turns tighter than the truck can steer, the drawing stops there and says
  so, with the angle needed and the truck's maximum.
- Plan changed? FIRETRUCKUPDATE redraws every turn from the drawing as it is now, and only its own objects.
- Feet, inches, meters or millimeters. Each run is one Undo step.

What it won't do: low-speed forward turns only (no reverse moves, no tractor-semitrailers or tiller trucks in this
version). The reviewer decides acceptance. AutoCAD LT and AutoCAD for Mac aren't supported. Drawings without units are
refused.

AutoCAD 2025, 2026 and 2027 on Windows. It also loads in Civil 3D and Map 3D, but we haven't tested it there yet.
Autodesk builds the installer; it may ask for admin rights. The add-in isn't code-signed yet, so AutoCAD may ask you to
confirm before it loads: choose to load it.

Try it free for 14 days with every feature, then $14.99 a month or $119 a year. A license is for one named Autodesk
user.

Privacy: the only network call is Autodesk's license check about your Autodesk user ID. Your vehicle library stays on
your PC. Nothing comes to us. Privacy policy: https://brightsteptech.com/apps/fire-truck-turning/privacy/
Help (how to use it, step by step): https://brightsteptech.com/apps/fire-truck-turning/help/
Support: https://brightsteptech.com/apps/fire-truck-turning/support/ or contact@brightsteptech.com

**Screenshot captions:**
1. Your department's truck, typed once from its turning sheet, with the computed radii beside the sheet's values.
2. The swept path through the site: body envelope, wheel tracks and truck outlines.
3. Conflicts in red, each listed with its stations and how far inside.
4. The vehicle data table for the fire review.
5. Too tight? The path stops where the truck can't steer, and says why.

**Search phrases (keywords field):**
fire truck turning radius, swept path analysis, truck turning radius, fire apparatus access road, turning template,
vehicle turning radius, swept path, fire lane, fire access, site plan, civil, vehicle tracking

**What's new (v1.0.0):**
First release. Your fire truck from its turning data sheet, swept paths along a drawn path or a corner turn, wheel
tracks, outlines, curb and wall conflicts, a vehicle data table, and updates after the plan changes. AutoCAD 2025 to 2027.

<!-- END STORE COPY -->

---

# INTERNAL (not store copy)

**Plan week: not in calendar yet (built 20 Dec).** Price per SPEC: $14.99/mo or $119/yr, 14-day trial.

## Host-only gaps
- Screenshots and video (need the Windows AutoCAD host), sample `samples/FireTruckTurning-Sample.dwg` (a feet site
  plan with a drive aisle, curbs, a dumpster enclosure and a corner, saved during host QA), app id, PayPal.
- SPEC H0 (match 3 public accepted exhibits within 1 ft, never inside theirs by over 0.25 ft) decides whether it lists
  (kill rule). H1-H4 per SPEC.

## Screenshot shot list (capture in host, Windows, AutoCAD 2027)
AutoCAD light theme, 1920x1080, scaling 100%, crop to the AutoCAD window.

| # | State to reach | Must be visible | Caption |
|---|---|---|---|
| 1 | FIRETRUCKVEHICLE with the example truck replaced by a named department truck | Fields with units, computed radii line, a note line | Your department's truck, typed once from its turning sheet, with the computed radii beside the sheet's values. |
| 2 | FIRETRUCK along the drive aisle polyline, no conflicts | Envelope hatch, four tracks, outlines every 20 ft, arrow | The swept path through the site: body envelope, wheel tracks and truck outlines. |
| 3 | Move the dumpster enclosure into the path, FIRETRUCKUPDATE | Red overlap hatch, numbered circle, command-line list | Conflicts in red, each listed with its stations and how far inside. |
| 4 | Zoom to the table | Result row, vehicle data, source, model note, conflict rows | The vehicle data table for the fire review. |
| 5 | Corner turn with a typed radius below the tightest | Red stop circle and message | Too tight? The path stops where the truck can't steer, and says why. |

## Video storyboard (30-60 s, no voice, captions burned in, 1080p, about 45 s)
| Time | Screen | Action | On-screen text |
|---|---|---|---|
| 0-5 s | AutoCAD site plan | Pan the drive aisles | Fire review wants a turning exhibit? |
| 5-14 s | Vehicle form | Type the department truck | Your truck, from its turning sheet. Once. |
| 14-24 s | FIRETRUCK | Pick path, curb and wall layers, table point | Pick the path. Get the swept path. |
| 24-32 s | Result | Envelope, tracks, a red conflict | Every curb and wall it hits, listed. |
| 32-40 s | Move the enclosure, FIRETRUCKUPDATE | Conflict clears, table updates | Plan changed? Update. |
| 40-45 s | End card (white) | Name and price | Fire Truck Turning Radius for AutoCAD. 14-day free trial. |
