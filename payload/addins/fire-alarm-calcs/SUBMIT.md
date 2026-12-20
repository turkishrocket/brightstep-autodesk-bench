# SUBMIT: Fire Alarm Battery Calculation and Voltage Drop for AutoCAD (not ready: QA and host run missing)

**Plan week: none yet.** Only after an `autodesk-qa-gate` PASS and a host run dated after the last code change
(SPEC H0-H4, NEXT.md). Kill rule and H0 gate in SPEC.md.
1. Host QA in AutoCAD 2025, 2026, 2027 on Windows (NEXT.md). Never submit before.
2. Set MarketplaceAppId in src/FireAlarmCalcs.Core/Product.cs from the publisher portal; `RELEASE=1 ./build.sh`.
3. Windows DLLs: `rm -rf /tmp/adsk-pub/fire-alarm-calcs-out; addins/_shared/ci-public.sh fire-alarm-calcs
   addins/fire-alarm-calcs/ci/ci.json`, then `addins/_shared/repack-from-ci.sh fire-alarm-calcs <qa subdir>`
   (default FROM_CI=$BIN; build.sh maps it to $BIN/FireAlarmCalcs.AutoCAD); md5.txt must say 0 DLLs not in CI.
4. Upload dist/FireAlarmCalcs.bundle.zip, LISTING.md store copy, screenshots, privacy/EULA/support/help pages
   (site/fire-alarm-calcs/, deploy list site/_tools/deploy-fire-alarm-calcs-md5.txt; not deployed yet), price per
   SPEC ($12.99/month, $99/year, 14-day trial). Read OUTBOX.md first; log the submission there.

## URLs (not live yet)
- Privacy: https://brightsteptech.com/apps/fire-alarm-calcs/privacy/
- EULA: https://brightsteptech.com/apps/fire-alarm-calcs/eula/
- Support: https://brightsteptech.com/apps/fire-alarm-calcs/support/
- Help (Documentation URL): https://brightsteptech.com/apps/fire-alarm-calcs/help/

## Release notes v1.0.0
First release. FACALCS palette: fire alarm device count by block name, office device table with data-sheet
citations, circuits from an attribute or Assign, battery Ah per panel, lumped NAC voltage drop, Checks list,
native AutoCAD tables and Excel. AutoCAD 2025, 2026 and 2027 on Windows.
