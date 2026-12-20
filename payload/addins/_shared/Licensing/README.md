# Brightstep.Licensing (shared by every autodesk add-in)

No package dependencies. Tests: `dotnet test tests` (net8.0; `tests/release-check.test.sh`; on the Mac `/opt/homebrew/bin/dotnet`).

## The rule: compile it in, never ship Brightstep.Licensing.dll
Revit 2024/2025 and every AutoCAD load all add-ins into ONE AppDomain. A shared `Brightstep.Licensing.dll` is loaded
once, by the first add-in that asks, and every other add-in of ours then runs that copy, whatever version it shipped.
So each add-in compiles `src/Licensing.cs` into its own host assembly (types then belong to that assembly; no clash):
```xml
<!-- last line of the Revit/AutoCAD layer .csproj -->
<Import Project="../../../_shared/Licensing/Licensing.props" />
```
- Never add a `ProjectReference` to `src/Brightstep.Licensing.csproj` from an add-in (that project exists for the tests).
  `Licensing.props` fails the build if one exists or if `Brightstep.Licensing.dll` lands in the output.
- Do not copy `Licensing.cs` into the add-in folder: one source, so a fix reaches every add-in on its next build.
- Run `tests/` from each add-in's build.sh (`../_shared/Licensing/tests`).
- Revit 2026+: also give the add-in its own load context. `ManifestSettings` is a child of `RevitAddIns`, a sibling
  AFTER `</AddIn>`, never inside it (rvtdocs.com/2026/whats-new and /2027/whats-new samples):
```xml
<RevitAddIns>
  <AddIn Type="Application">...</AddIn>
  <ManifestSettings>
    <UseRevitContext>False</UseRevitContext>
    <ContextName>Brightstep<Product></ContextName>
  </ManifestSettings>
</RevitAddIns>
```
  Omit it for 2024/2025 (older Revit does not know the node).

## Use
```csharp
ILicenseCheck lic = new EntitlementLicenseCheck(
    () => uiapp.Application.LoginUserId,          // Revit (instance property). AutoCAD: ONLINEUSERID sysvar (not verified)
    new AutodeskEntitlementClient(),              // GET apps.autodesk.com/webservices/checkentitlement?userid=&appid=
    FileRecordStore.ForProduct("MyProduct"),      // %AppData%\Brightstep\MyProduct
    new SystemClock(),
    new LicenseOptions { AppId = "<marketplace app id>", Product = "MyProduct", SigningSalt = "<per product>",
                         HostName = "Revit" });              // "AutoCAD" for AutoCAD add-ins: used in the sign-in message
var r = lic.Check(); if (!r.MayRun) { show r.Message; stop; }
```
Keep one instance per host session: after an online "yes" it does not call again that session.

## Rules it implements
| Case | Result |
|---|---|
| Not signed in to Autodesk | NotSignedIn (cannot run, no network call) |
| Online yes | Licensed; signed record cached (HMAC-SHA256, key = salt + product + app id + user id + machine) |
| Offline, cached yes within 7 days | LicensedOffline |
| Online no | cached license deleted (refund/cancel); trial path |
| Trial | 14 days from first use, per Autodesk user id, works offline |
| Edited record, clock set back over 1 day, record copied from another machine | not accepted (trial ends / no offline license) |
| AppId empty (before listing) | no network call; trial only (every add-in ships like this until its app id exists) |

## Known limits
- No server, by the no-network rule: deleting `%AppData%\Brightstep\<product>\trial-*.dat` starts a new trial. A
  trial server keyed to the user id would close this; it needs a board decision (network call + hosting).
- The salt is in the DLL: this stops casual edits, not a cracker.
- How a marketplace "trial" price model shows in the Entitlement API is undocumented. If Autodesk returns IsValid=true
  during its own trial, our trial is simply never reached.

## Key mode (built ahead, not wired)
`src/KeyLicensing.cs`: license key sold on brightsteptech.com, checked at `https://brightsteptech.com/api/license/v1/activate`
(contract `research/specs/license-lease-FORMAT.md`, spec `license-key-SPEC.md`). It is compiled ONLY into the test
project; `Licensing.props` still compiles `Licensing.cs` alone, so every add-in builds exactly as before. The only
change to `Licensing.cs` is additive: `LicenseState` gains `KeyNeeded`, `SeatsFull`, `Revoked`, `Expired` (none may
run) and `LicenseOptions` is `partial` (Key-mode options live in KeyLicensing.cs). Default `Mode` = Entitlement.

Order: today's trial (local, same trial file, so a trial carries over) -> if a key is stored, one activate call per
host session (new 7-day lease) -> the saved lease offline. No key = no network call. Malformed key = no network call.
While blocked, at most one call per 60 s, also after a refusal (a freed seat counts without a restart); a 429 is
"server is busy" and its Retry-After is honoured (60 s to 1 h). seats_full and unknown_key never delete a valid
lease; revoked, expired and wrong_product do. A key the server refuses is not saved, and a stored key it later refuses
does not end trial days still left. `RemoveKey()` deletes key + lease; the trial does not restart. The key file is
bound to the Autodesk user (roams with the profile: pooled VDI keeps it); the lease is bound to user + machine, so a
new machine activates online (same user = same seat). Every message that stops the user names `SupportEmail`
(default contact@brightsteptech.com) and says the true cause: server unreachable, PC date wrong, or 7 days offline.

Wire it later in one add-in (after the board approves):
1. `Licensing.props`: add `<Compile Include="$(MSBuildThisFileDirectory)src/KeyLicensing.cs" Link="Shared/KeyLicensing.cs" />`
   next to Licensing.cs (that turns it on for EVERY add-in's next build: do it in the same change as step 2 for all).
2. `LeaseVerifier.Prod1PublicKey`: replace the `REPLACE_WITH_PROD_1_PUBLIC_KEY_BEFORE_RELEASE` placeholder with the
   prod-1 public key (base64 of 04||X||Y). In each add-in's build.sh RELEASE=1, after the build:
   `../_shared/Licensing/release-check.sh . <code> <built host dll per year...>` (run from `addins/<addin>`; the code
   and at least one DLL are required). Pass the HOST DLLs only, one per year: the Revit/AutoCAD/Inventor layer that
   imports Licensing.props, as packed into dist. `*.Core.dll` arguments are skipped with a note. It reads
   `addins/_shared/products.json` and fails unless: the check is built with `LicenseChecks.Create` and the add-in
   source never names `EntitlementLicenseCheck` or `AutodeskEntitlementClient` (aliases such as
   `using B = Brightstep.Licensing;` and qualified names are resolved first); every `LicenseOptions` creation has an
   initializer with `Mode = LicenseMode.Key`; ProductCode and BuyUrl are literals, or `Product.Code` / `Product.BuyUrl` style names that
   resolve to exactly one `const` / `static readonly` / `Name => "literal"` / `{ get; } =` literal, equal to that entry; the endpoint
   is the literal https://brightsteptech.com/api/license or `LicenseOptions.DefaultEndpoint`; HttpKeyClient is never
   built with an argument; files that wire licensing hold no URL literal except the endpoint and
   https://brightsteptech.com/apps/<code>/...; the prod-1 key is real and not test-1; and every DLL holds the code,
   the exact buy URL and the source's prod-1 key, and no other product's code or old short code.
3. In the add-in, REPLACE today's `new EntitlementLicenseCheck(...)` (and its `AutodeskEntitlementClient`) with
   `LicenseChecks.Create(...)`: `EntitlementLicenseCheck` now throws when given Key options. Code per add-in folder, from
   `addins/_shared/products.json` (17 Dec; the file wins if they differ):

   | addins/ | ProductCode | addins/ | ProductCode |
   |---|---|---|---|
   | room-finishes | room-finish-schedule-sync | standards-cleanup | naming-standards-and-cleanup |
   | schedules-excel | schedules-to-excel | mep-options-bar | mep-options-bar |
   | excel-table | link-excel-tables-to-sheets | options-bar | options-bar |
   | family-parameters | batch-family-shared-parameters | wall-type-legend | wall-type-legend |
   | keynotes | keynote-manager | drawing-register | drawing-register |
   | auto-dimension | auto-dimension-room-tags | bar-bending-schedule | bar-bending-schedule |
   | title-blocks-excel | title-blocks-from-excel | sheet-metal-dxf | sheet-metal-dxf |
   | delete-level | delete-level-safely | room-data-sheets, area-report | same as folder |

   BuyUrl = that entry's `buy_url` (https://brightsteptech.com/apps/<code>/buy/).
```csharp
// ProductCode = the "code" of this add-in in addins/_shared/products.json (= the live site slug), required;
// Product stays today's storage name (trial file + HMAC).
var o = new LicenseOptions { Mode = LicenseMode.Key, Product = "SchedulesToExcel", ProductCode = "schedules-to-excel",
    BuyUrl = "https://brightsteptech.com/apps/schedules-to-excel/buy/", SigningSalt = "<same salt as today>",
    HostName = "Revit", AddinVersion = "1.0.0" };                 // AppId stays empty; Endpoint = the shared default
ILicenseCheck lic = LicenseChecks.Create(() => uiapp.Application.LoginUserId, o, FileRecordStore.ForProduct(o.Product));
var r = lic.Check(); if (!r.MayRun) { show r.Message + Buy / Enter license key buttons; stop; }
// License dialog: ((KeyLicenseCheck)lic).EnterKey(text) -> show result.Message; RemoveKey(); HasKey.
```
   Keep `Product` and `SigningSalt` exactly as today, or the running trial resets/ends.
4. Host layer: the License dialog and the two trial-end buttons (SPEC s.5). Call `Check`/`EnterKey` off the UI thread
   or show a wait cursor: the first call of a session can take up to 10 s when the server is slow.

QA must re-run after wiring: `dotnet test tests` (all, with `BS_REQUIRE_SERVER_VECTOR=1` to cross-check the server vector), the add-in's own tests, and in each listed host year SPEC s.7:
trial -> trial end -> Buy opens browser -> real key (Stripe test mode) -> Licensed -> offline day 1 LicensedOffline ->
clock/lease past 7 days blocked with the message -> refund in test mode -> blocked at next session; net48 (Revit 2024)
first-run check that `ECDsa.Create(ECParameters)` verifies the prod-1 lease (compile-checked only, never run on .NET
Framework); proxy with authentication; two of our add-ins loaded together (separate key/lease files per ProductCode).
