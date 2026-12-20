# SUBMIT: Fire Truck Turning for AutoCAD (not ready: host QA missing)

**Plan week: not in calendar yet (built 20 Dec).** Only after a host QA PASS dated after the last code change, and after
SPEC H0 (3 public accepted exhibits) passes: H0 failing on 2 of 3 after one fix round = do not list (SPEC kill rule).
Open decision first: listing name "Fire Truck Turning Radius for AutoCAD" (SPEC) vs "Fire Truck Turning for AutoCAD"
(code, bundle, site pages); see LISTING.md header.

1. Host QA in AutoCAD 2025, 2026, 2027 on Windows (SPEC H0-H4, blind `customer` run). Never submit before.
2. Set MarketplaceAppId in src/FireTruckTurning.Core/Product.cs from the publisher portal (and Name, if the listing name
   wins); `RELEASE=1 ./build.sh`.
3. Windows DLLs: `addins/_shared/ci-public.sh fire-truck-turning fire-truck-turning/ci/ci.json` (rm -rf the out dir
   first; trust only a fresh summary.json with outputs > 0), then `addins/_shared/repack-from-ci.sh fire-truck-turning <qa subdir>`
   and check md5.txt says 0 DLLs not in CI.
4. Upload dist/FireTruckTurning.bundle.zip, LISTING.md text, screenshots, privacy/EULA/support pages (site/fire-truck-turning/,
   deploy list site/_tools/deploy-fire-truck-turning-md5.txt; generated 20 Dec, NOT deployed), price per SPEC.

## URLs (generated 20 Dec 2026, not deployed; live status not checked)
- Privacy: https://brightsteptech.com/apps/fire-truck-turning/privacy/
- EULA: https://brightsteptech.com/apps/fire-truck-turning/eula/
- Support: https://brightsteptech.com/apps/fire-truck-turning/support/
- Help (Documentation URL): https://brightsteptech.com/apps/fire-truck-turning/help/

## Further steps
5. Save `samples/FireTruckTurning-Sample.dwg` (feet site plan: drive aisle polyline, curb layer, a wall layer with a
   dumpster enclosure, two lane lines at a corner) and capture the shots and video (LISTING.md shot list and storyboard).
6. Publisher portal (Brightstep account per ACCOUNTS.md; read OUTBOX.md first): new app, AutoCAD 2025-2027,
   $14.99/month and $119/year, 14-day trial; paste the LISTING.md store copy, keywords, what's new and captions;
   Documentation URL = help page; privacy and EULA URLs (above); review notes below; attach the sample.
   Submit and log in OUTBOX.md. After approval: row in RELEASES.md, URL in STATE.md and SCORECARD.json.

## Release notes v1.0.0
First release.
- FIRETRUCKVEHICLE: your department's truck from its turning data sheet, with the computed radii and a check of the
  sheet's own values; saved in your vehicle library.
- FIRETRUCK: the swept path along a polyline, line or arc, or a corner turn between two lane lines; body envelope,
  wheel tracks, outlines, curb and wall conflicts listed with stations and depth, and a vehicle data table.
- The drawing stops where the truck can't steer, and says why.
- FIRETRUCKUPDATE: every turn redrawn from the drawing as it is now; a turn whose path was erased gets a CHECK note.
- One Undo per run. AutoCAD 2025, 2026 and 2027 on Windows.

## Review notes for Autodesk reviewers (paste as is)

Hi,

Thanks for looking at Fire Truck Turning for AutoCAD. We've attached FireTruckTurning-Sample.dwg, a small site plan in
feet with a drive aisle, curbs and a dumpster enclosure, so you can try it straight away.

1. Open the sample and run FIRETRUCK (or its button on the Add-ins tab). The first time, a form opens with an example
   truck: click Save and use.
2. Pick the drive aisle polyline near its start. Then select one curb line, press Enter, select the enclosure, press
   Enter, and click where the table goes.
3. You'll see the swept path, the wheel tracks and any conflicts in red, listed on the command line and in the table.
   Every run is one Undo.

It runs as a 14-day trial with every feature, so you won't need a license, only to be signed in to AutoCAD with your
Autodesk account. The only network call is Autodesk's own entitlement check. It isn't code-signed yet, so AutoCAD may
ask once whether to load it.

Thanks,
Eralp, Brightstep Tech
