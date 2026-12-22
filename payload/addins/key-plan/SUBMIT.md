# Submit: Key Plan for Revit (#304)

Price $5.99 a month or $49 a year, 14-day trial. Build v1 22 Dec 2026, nothing submitted. The spec says "spec only until
a Windows Revit host exists": host QA (H0 first) is the gate. Do not submit before every step below.

## State (22 Dec 2026, builder)
Built for 2024-2027; Core tests (32) and licensing tests pass; Windows CI and dist md5 in PROGRESS.md. NOT run in Revit.
No QA yet. Pages generated, not deployed (`site/_tools/deploy-key-plan-revit-md5.txt`).

## Steps
1. Windows CI (public bench, $0): `rm -rf /tmp/adsk-pub/key-plan-out; addins/_shared/ci-public.sh key-plan addins/key-plan/ci.json`; summary pass, outputs > 0 for 2024-2027.
2. `addins/_shared/repack-from-ci.sh key-plan <qa subdir>`; dist DLL md5 = CI md5.
3. Harness: add `_shared/DesignAutomation/Suites/key-plan/` (what it must test: NEXT.md), then run on the desktop twin and/or APS DA.
4. Pre-host QA by a fresh `autodesk-qa-gate`: spec invariants 1-8 with QA's own shapely oracle on 3 fresh seed sets.
5. Host QA in 2024-2027, **H0 first** (crop frame of GetCropShape on rectangular, rotated, sketched, scope-box and
   dependent plans, project north rotated, shared coordinates offset). Write the proven frame per year into
   `Product.CropFrameFor` (src/KeyPlan.Core/Product.cs) with the evidence path. If the frame differs per year or view
   type and can't be told apart: stop (kill rule). Then H1-H5 (H5 Check-rate ceiling 15%).
6. Blind `customer` pass on the listing and the Help page.
7. Pages: deploy the four `key-plan-revit` pages after QA.
8. Publisher portal: create the app, set `MarketplaceAppId` in Product.cs, `RELEASE=1 FROM_CI=... SKIP_TESTS=1 ./build.sh`.
9. Upload `dist/KeyPlan.bundle.zip`, paste LISTING.md, screenshots from host QA; price $5.99/month and $49/year,
   14-day trial; log in OUTBOX.md; row in RELEASES.md.

## Release notes v1.0.0
First release.
- A copy of your key plan on every sheet that shows a plan, at the same spot, with the shown area filled from crop regions and scope boxes.
- Done / Check / Skipped per sheet; rerun updates only our unedited fills; Remove Key Plans lists and selects our copies (never deletes); one Undo per run.
- Revit 2024, 2025, 2026 and 2027.

## Review notes for Autodesk reviewers (paste as is; attach the sample model)
Hi, thanks for reviewing Key Plan for Revit. Open the attached model: sheet A100 has the key plan view "Key Plan" placed
in its corner, and sheets A101-A103 each show one part of Level 1 cropped by a scope box. Click Key Plans on the
Brightstep tab, pick "Key Plan" and click Run. Each sheet gets a copy of the key plan with its part hatched, and the
result window lists every sheet. Remove Key Plans lists and selects the copies the add-in made, so you can delete them yourself (it never deletes anything), and one Undo removes a run. The only
network call is the Autodesk license check. Thanks!
