# SUBMIT: Gas Pipe Sizing for AutoCAD (not ready: QA, H0 and host run missing)

**Plan week: none yet.** Only after an `autodesk-qa-gate` PASS, a host run dated after the last code change, and the
spec's H0 gate (3 of 5 real gas drawings usable as drawn; NEXT.md). Never submit before.
1. Host QA in AutoCAD 2025, 2026, 2027 on Windows (NEXT.md H0-H3).
2. Set MarketplaceAppId in src/GasPipeSizing.Core/Product.cs from the publisher portal; `RELEASE=1 ./build.sh`.
3. Windows DLLs: `rm -rf /tmp/adsk-pub/gas-pipe-sizing-out; addins/_shared/ci-public.sh gas-pipe-sizing
   addins/gas-pipe-sizing/ci/ci.json`, then `addins/_shared/repack-from-ci.sh gas-pipe-sizing <qa subdir>` (default
   FROM_CI=$BIN; build.sh maps it to $BIN/GasPipeSizing.AutoCAD) and check md5.txt says 0 DLLs not in CI.
4. Upload dist/GasPipeSizing.bundle.zip, LISTING.md copy, screenshots, privacy/EULA/support/help pages
   (site/gas-pipe-sizing-autocad/, deploy list site/_tools/deploy-gas-pipe-sizing-autocad-md5.txt; not deployed yet),
   price per SPEC. Read OUTBOX.md first; log the submission there.

## URLs (not live yet)
- Privacy: https://brightsteptech.com/apps/gas-pipe-sizing-autocad/privacy/
- EULA: https://brightsteptech.com/apps/gas-pipe-sizing-autocad/eula/
- Support: https://brightsteptech.com/apps/gas-pipe-sizing-autocad/support/
- Help (Documentation URL): https://brightsteptech.com/apps/gas-pipe-sizing-autocad/help/

## Release notes v1.0.0
First release.
- GASSIZE: click the meter, press Size: every section of the natural gas tree you drew is sized by the longest length
  method of IFGC Table 402.4(2) (Schedule 40 steel, under 2 psi, 0.5 in w.c. drop), with a Checks list (reason + zoom)
  of everything it could not read; nothing there gets a size.
- Write labels (one per section, layer G-GAS-SIZE, one Undo), Place schedule (native AutoCAD table, one Undo), Save CSV.
- Btu/h from block attributes (BTU, BTUH, BTU/H, INPUT, MBH, CFH) or typed once per block name. AutoCAD 2025-2027, Windows.
