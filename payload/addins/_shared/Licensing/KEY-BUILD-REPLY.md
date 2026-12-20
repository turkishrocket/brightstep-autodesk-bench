# Key licensing client: build reply (17 Dec 2026, autodesk-builder)

Built ahead, not wired, not deployed. Add-ins build exactly as before: `Licensing.props` is unchanged and still
compiles `Licensing.cs` only. Not QA'd: this needs an independent `autodesk-qa-gate` pass after wiring (README "Key mode").

## Files
| File | Change |
|---|---|
| `src/KeyLicensing.cs` (new) | `LicenseKey` (normalise + check symbol), `KeyHashes`, `IKeyClient` + `HttpKeyClient` (HTTPS POST, 10 s, system proxy + Windows proxy credentials, http only for loopback), `LeaseVerifier` (ECDSA P-256 / SHA-256 / P1363, keys by kid; `Release` knows only prod-1 = placeholder `REPLACE_WITH_PROD_1_PUBLIC_KEY_BEFORE_RELEASE`, so no lease verifies until build replaces it), `LeasePayload.Accepts`, `KeyLicenseCheck : ILicenseCheck` (`Check`, `EnterKey`, `RemoveKey`, `HasKey`), `LicenseMode`, partial `LicenseOptions` (Mode, ProductCode, BuyUrl, Endpoint = `https://brightsteptech.com/api/license`, AddinVersion, OsUserName), `LicenseChecks.Create`, flat `MiniJson`, `Base64Url` |
| `src/Licensing.cs` | Additive only: 4 enum values (`KeyNeeded`, `SeatsFull`, `Revoked`, `Expired`, none may run) and `partial` on `LicenseOptions`. `EntitlementLicenseCheck` untouched |
| `src/Brightstep.Licensing.csproj` | `TargetFrameworks` netstandard2.0;net48 (net48 = compile check with `Microsoft.NETFramework.ReferenceAssemblies` 1.0.3, PrivateAssets=all) |
| `tests/KeyLicenseTests.cs` (new) | 60 test cases (SPEC s.6 Licensing list + vectors + plumbing) |
| `tests/vectors/lease-test-1.json` (new) | test-1 key pair (raw b64, SPKI PEM, PKCS8 PEM: TEST KEY ONLY), a WebCrypto-signed lease + context and accept/reject times, 3 valid + 3 invalid keys |
| `tests/make-vectors.mjs` (new) | Regenerates the vector file with Node WebCrypto (same stack as the Cloudflare server) |
| `tests/Brightstep.Licensing.Tests.csproj` | Copies `vectors/**` to output |
| `README.md` | "Key mode (built ahead, not wired)": exact wiring lines and the QA re-run list |
| `research/specs/license-lease-FORMAT.md` | One additive line: public key encoding = base64 of 65-byte `04||X||Y` (it was unspecified) |

## Tests
Before: 24 (`dotnet test tests --filter ...LicenseTests` on the build Mac: `Passed: 24, Total: 24`). After: 84 (88 after the follow-up below).
```
remote_mac.sh run companies/autodesk/addins/_shared/Licensing 'zsh -lc "dotnet build src -c Release; dotnet test tests -c Release"'
  Brightstep.Licensing -> .../src/bin/Release/netstandard2.0/Brightstep.Licensing.dll
  Brightstep.Licensing -> .../src/bin/Release/net48/Brightstep.Licensing.dll
    0 Warning(s)
    0 Error(s)
Passed!  - Failed:     0, Passed:    84, Skipped:     0, Total:    84, Duration: 40 ms - Brightstep.Licensing.Tests.dll (net8.0)
```
Run on the build Mac (this Mac's load was 47-80). Mutation check: with signature verification disabled and the expiry
rule loosened, 5 tests failed (vector, release key, day 7 + 1 s, tampered payload, tampered signature); code restored.
SPEC s.6 Licensing cases, each covered: valid lease; tampered byte; wrong product/user/machine; test key rejected with
release key set; day 7 ok / day 7 + 1 s blocked; clock back 1 day (plus clock wound back after use); every server
status -> state + message; unreachable with/without lease (after and during trial); trial unchanged, 14 days, 0 calls
without a key; malformed key 0 calls; key removed -> KeyNeeded, not a new trial.

## net48
Compiles (0 warnings) against the .NET Framework 4.8 reference assemblies on the build Mac. Never RUN on .NET Framework:
`ECDsa.Create(ECParameters)` + `VerifyData` (P1363 on Framework's ECDsaCng) and `HttpClientHandler.DefaultProxyCredentials`
need a first run in Revit 2024 on the Windows machine (wrapped in try; a failure means "no lease verifies", not a crash).

## Behaviour choices to confirm
- Online check once per host session when a key is stored, even with a valid saved lease (SPEC s.1 "offline 7 days
  after a successful check", s.2 "one call per host session"). The brief's order "trial, saved lease, online" would
  skip the call while a lease is valid and shrink the offline window. Extra call only when the user is blocked anyway.
- A refused key (seats_full, unknown_key, ...) from `EnterKey` is not saved; a stored key the server later refuses is
  kept (renewal can re-enable it), its lease is deleted at once, so refund/cancel stops at the next session.
- Trial in key mode = today's trial file and HMAC (AppId empty), so a running trial carries over to a key-mode build
  if `Product` and `SigningSalt` stay the same (tested).
- `key-<code>.dat` is HMAC-signed and stores the last time seen, so winding the clock back over 1 day blocks the
  saved lease (same rule as the trial). An edited key file = no key.
- unknown_key and wrong_product map to `KeyNeeded` with their own messages (no extra enum values).

## Open questions
1. Server side: run `license-server` tests against `tests/vectors/lease-test-1.json` (lease, hashes, 6 keys) to prove
   cross-compatibility both ways; the C# side already verifies a WebCrypto-signed lease.
2. Windows CI restores `Microsoft.NETFramework.ReferenceAssemblies` now (the test project references the multi-target
   src project). Build-only package from nuget.org; first CI run will show if the public bench can fetch it.
3. build.sh RELEASE=1 check for the placeholder key, endpoint host and BuyUrl (SPEC s.5) is not written: it belongs
   to the wiring change.
4. The test-1 private key is in the repo by request (test vectors). It must never be the prod key; `LeaseVerifier.Release` cannot use it.

## Follow-up (17 Dec, CEO request after the 21:45 FORMAT change)
| Item | Done |
|---|---|
| Check symbol weights `(2i - 1)` | `LicenseKey.CheckSymbol` in `src/KeyLicensing.cs` |
| Vector keys regenerated | `make-vectors.mjs` now KEEPS the test-1 key pair (the server signs its vector with it; `--new-key-pair` to change, then the server must regenerate). Public and private key byte-identical to before; 3 valid + 3 invalid keys new; `check_weights: "2i-1"` in the file |
| Every single substitution rejected | `Every_single_symbol_substitution_of_a_valid_key_is_rejected`: 3 keys x 20 positions x 31 symbols = 1,860 cases. Under the old weights the same key let 33 substitutions through (node check) |
| Server vector test | `Server_signed_lease_passes_the_contract_rules` (same test-1 public key, hashes, signature, iat/exp, accept/reject times, wrong product/user/machine, release verifier refuses it, full `EnterKey` path takes it) and `Server_generated_keys_pass_the_client_check` (5 server keys). Reads `license-server/test/vectors/server-lease-test-1.json` read-only (found by walking up from the test bin, or `BS_SERVER_VECTOR`). Absent = the test returns (Windows CI payload has no license-server/); `BS_REQUIRE_SERVER_VECTOR=1` makes absent a failure |

Build Mac run (server vector pushed to the mirror with `remote_mac.sh push companies/autodesk/license-server/test/vectors`, file of 21:14):
```
BS_REQUIRE_SERVER_VECTOR=1 dotnet test tests -c Release
    0 Warning(s)
    0 Error(s)
Passed!  - Failed:     0, Passed:    88, Skipped:     0, Total:    88, Duration: 47 ms - Brightstep.Licensing.Tests.dll (net8.0)
```
At 21:10 the server's keys still used weight `i`; the 21:14 file uses `(2i - 1)` (all 5 pass). The server lease is
re-signed on every `npm test`, so this proves the rules, not fixed bytes: re-run after the server's next change.
Open: in CI the server-vector tests pass without checking anything (no file). The cross-check is a local/build-Mac
run with `BS_REQUIRE_SERVER_VECTOR=1`.

## Fix r1 (17 Dec, after independent QA `qa/2026-12-17-key-route-r1.md`; qa/ not edited)
| QA item | Fix | Test(s) |
|---|---|---|
| M3 pooled VDI loses the key | Key record HMAC = salt + product code + **host user**, no machine. Lease stays user + machine bound, so a new VM name activates online with the same user_hash (same seat server-side) | `Pooled_vdi_new_machine_name_keeps_the_key_and_activates_online`, `Key_belongs_to_the_host_user_not_to_the_windows_profile` |
| M4 ProductCode fallback | Key mode throws `ArgumentException` unless ProductCode matches `^[a-z0-9]+(-[a-z0-9]+)*$`; no fallback to Product | `Key_mode_needs_a_server_product_code` (6), `Server_slugs_are_accepted` (3) |
| M5 wrong cause in messages | Separate outcomes: unreachable / lease answer with good signature but outside its dates (= PC date wrong) / bad answer. Blocked messages: "could not reach Brightstep's license server. Check your internet connection. If it works, write to contact@brightsteptech.com."; "Your computer's date looks wrong..."; "must be confirmed online every 7 days, and the last check was more than 7 days ago..." Every stopping message names contact@brightsteptech.com (no support@ address exists; contact@ is on all 267 pages), no em or en dashes. A clock put right after running fast recovers at the next good server answer | `Pc_clock_fast_while_online_says_the_date_looks_wrong` (QA Q6), `Clock_wound_back_offline_says...`, `Clock_put_right_after_running_fast...`, `Offline_day_7...` (QA Q5 wording), `Server_unreachable_after_trial_without_any_lease...`, `Every_message_that_stops_the_user_names_support_and_has_no_dash` |
| m1 normalise | Drops every `char.IsWhiteSpace` (NBSP, CR/LF), U+2010-2015, U+2212, U+FE58, U+FE63, U+FF0D, soft hyphen, zero-width chars, BOM | `Pasted_key_with_unicode_spaces_and_dashes_normalises` (5) |
| m4 refused key ends trial | A stored key the server refuses during the trial returns Trial (days left kept) + "Your license key was not accepted: ..."; `EnterKey` of a refused new key keeps the old key and lease | `Refused_stored_key_does_not_end_trial_days_left`, `Refused_new_key_keeps_the_saved_key_and_lease` |
| m5 freeze per click | While blocked, at most one server call per 60 s (`BlockedRetry`); `EnterKey` (explicit Activate) always calls | `Blocked_calls_the_server_at_most_once_a_minute` |
| m6 expired wording | "Your subscription has ended. Restart it from the link in your license email." | `Each_server_status_maps_to_its_message` |
| m7 release gate | `release-check.sh <dll or source dir> [slug]`: fails on placeholder prod key, no prod key, test-1 key anywhere, endpoint not exactly https://brightsteptech.com/api/license, BuyUrl not https://brightsteptech.com/apps/<slug>/buy/ (or wrong slug), no BuyUrl | `tests/release-check.test.sh`: 22 cases (13 source, 6 synthetic DLL, 2 real built DLLs that must fail today, 1 usage) |

Build Mac (`~/.dotnet/dotnet`), server vector pushed first (file of 21:28, md5 0d4af359... same on both machines):
```
    0 Warning(s)
    0 Error(s)
Passed!  - Failed:     0, Passed:   112, Skipped:     0, Total:   112, Duration: 54 ms - Brightstep.Licensing.Tests.dll (net8.0)
./release-check.sh src/bin/Release/netstandard2.0/Brightstep.Licensing.dll
RELEASE-CHECK FAIL: prod-1 public key is still the placeholder (LeaseVerifier.Prod1PublicKey)   (expected today)
release-check tests: 22 passed, 0 failed
```
Mutation check: key record bound to machine again, 60 s throttle off, ProductCode check off -> 11 tests failed; restored (cmp).

Open after r1:
- The trial record (Licensing.cs, unchanged by rule) is still machine-bound: on pooled VDI a user still in the trial
  sees "trial ended" on the next VM. Paying users are fixed (M3); fixing the trial changes Licensing.cs behaviour for
  every add-in, so it needs its own decision.
- "Internet works but our server is down" cannot be told apart without a call to a third host (no-network rule), so
  the message uses the CEO's fallback wording.
- release-check reads the DLL's strings; it cannot prove which string sits in `Prod1PublicKey`, only that the
  placeholder and the test key are absent and some P-256 point is present. Source mode checks the literal itself.
- ProductCode vs `license-server/src/products.ts` and buy-page slug per add-in: the wiring step's build.sh (README step 2).
- B1, M1, M2, m2, m3, m8, m9 are server items (not touched here).

## Fix r2 (17 Dec, after independent QA `qa/2026-12-17-key-route-r2.md`; qa/ not edited)
| QA item | Fix | Test(s) |
|---|---|---|
| M6 code vs site slug | ProductCode = the `code` in `addins/_shared/products.json` (= live site slug; file by the server builder, 21:37). README wiring step 3 has the table per add-in folder (e.g. schedules-excel -> `schedules-to-excel`, keynotes -> `keynote-manager`). Tests now use `schedules-to-excel` | `Every_products_json_code_is_a_valid_product_code_and_its_buy_url_matches` (17 codes; fails if the file is missing under `BS_REQUIRE_SERVER_VECTOR=1`) |
| M7 429 = "check your internet" | HTTP 429 is its own outcome: "Brightstep's license server is busy. Try again in a few minutes." (never mentions the internet). Retry-After (seconds or HTTP date) is honoured by Check and EnterKey: no call before it, minimum 60 s, maximum 1 h. A key entered during a 429 is saved. A valid lease keeps running | `Rate_limited_is_its_own_message...`, `Rate_limited_with_a_valid_lease_keeps_running`, `Retry_after_is_honoured_by_check_and_enter_key`, `Rate_limited_without_retry_after_waits_60_seconds`, `Parses_retry_after` (4), `Unreadable_retry_after_is_null` (3), `Http_client_maps_429_with_retry_after` and `Http_client_reads_a_200_reply_and_treats_500_as_unreachable` (real loopback TCP server) |
| M8 release-check false passes | Strict: `release-check.sh <addins/<addin> dir> <code> [dll...]`, code required. Reads products.json (fail closed if unreadable): code must exist and the dir must be that entry's add-in. Add-in source: `Mode = LicenseMode.Key` (Entitlement = fail), ProductCode and BuyUrl single literals equal to the entry, any `Endpoint =` only the single literal or `LicenseOptions.DefaultEndpoint`, no `new HttpKeyClient(<own url>)`. KeyLicensing.cs: DefaultEndpoint the single literal, Prod1PublicKey a real point. All strings (source + DLL): any `/api/license` other than the endpoint, loopback hosts, other `*.brightsteptech.com` hosts, http brightsteptech URLs, other buy URLs, the placeholder, the test-1 key (SHA-256 fingerprint and X coordinate embedded in the script, no file needed) = fail. Comment stripping keeps string literals intact | `tests/release-check.test.sh`: 31 cases, each asserting the failure REASON, not only the exit code. QA's five: A loopback Endpoint in source and in DLL, B no slug (exit 2) and another add-in's BuyUrl, C test-1 key under prod-1 with no vectors file in the tree, D `Host + "/api/license"` with a staging host, E Mode left at Entitlement |
| m-c refusals | A refusal no longer stops asking for the session: while blocked, asks again after 60 s (a freed seat or fixed card works without a restart). seats_full and unknown_key (or any unknown answer) never delete a valid lease; revoked, expired, wrong_product do. seats_full: "All seats on this license are in use. Ask your admin to free a seat, then try again." | `After_a_refusal_the_same_session_asks_again_after_60_seconds` (QA N1), `One_wrong_unknown_key_answer_keeps_a_two_day_old_lease` (QA N3), `Each_server_status_maps_to_its_message` (now checks no-lease and with-lease per status) |

Build Mac (`~/.dotnet/dotnet`), server vector pushed first (file of 21:45, md5 44c78ad1... both machines), products.json
written into the mirror (md5 600bb144... both machines; pushing all of `_shared` would `--delete` mirror-only outputs):
```
    0 Warning(s)
    0 Error(s)
Passed!  - Failed:     0, Passed:   128, Skipped:     0, Total:   128, Duration: 68 ms - Brightstep.Licensing.Tests.dll (net8.0)
release-check tests: 31 passed, 0 failed
```
Mutation check: refusal blocks the session again, seats_full drops the lease, 429 read as non-200 -> 3 tests failed
(one per mutation); restored (cmp). My first release-check rewrite stripped `//` inside URL literals, so 25 "fail"
cases passed for the wrong reason; caught by printing reasons, fixed, and the tests now assert each reason.

Open after r2:
- `tests/vectors/lease-test-1.json` still uses product `schedules-excel` in its lease context. It is only a signed
  string for the crypto contract; the server vector and the C# tests pass. Change it only together with the server
  (it shares the key pair).
- release-check in DLL mode still cannot tie a string to `Prod1PublicKey`; the source check does, and the script
  now always needs the source dir.
- `EnterKey` during a 429 with Retry-After returns the busy message without calling, even for a different key.
- All 17 products.json codes have a `site/<code>/` folder, but none has a `site/<code>/buy/` page yet (checked
  17 Dec). release-check checks the URL, not that the page exists: the buy pages are a gate of the wiring change.

## Fix r2b (17 Dec): the 125/128 in room-data-sheets ./build.sh
**Cause: my own mutation check, not a flaky test.** For the r2 mutation check I edited `src/KeyLicensing.cs` in place
(3 rules broken), ran it on the build Mac (synced to the mirror at 20:46:32 build-Mac time), then restored the file
only locally. `room-data-sheets/build.sh` tests `../_shared/Licensing` from the mirror as it is (no sync of _shared),
so a build in that window ran my mutated copy. The 3 failures it reported (seats-full message, 60 s re-ask, 429
Retry-After) are exactly the 3 tests my mutations break (`Each_server_status_maps_to_its_message(seats_full)`,
`After_a_refusal_the_same_session_asks_again_after_60_seconds`, `Http_client_maps_429_with_retry_after`). The mirror
copy is now the restored one (md5 7a5fa6e0... local = mirror). Those tests use the fake clock and a local TCP server
on port 0; no real-clock or timing dependency found. **No code or test changed** (QA r3 reads the same code).

Runs after the fix (build Mac, `~/.dotnet/dotnet`, server vector pushed first):
```
remote_mac.sh run companies/autodesk/addins/_shared/Licensing  (3 runs in a row, BS_REQUIRE_SERVER_VECTOR=1)
Passed!  - Failed:     0, Passed:   128, Skipped:     0, Total:   128, Duration: 64 ms - Brightstep.Licensing.Tests.dll (net8.0)
Passed!  - Failed:     0, Passed:   128, Skipped:     0, Total:   128, Duration: 64 ms - Brightstep.Licensing.Tests.dll (net8.0)
Passed!  - Failed:     0, Passed:   128, Skipped:     0, Total:   128, Duration: 68 ms - Brightstep.Licensing.Tests.dll (net8.0)
release-check tests: 30 passed, 0 failed   (29 fixed cases + 1 per built Release DLL present in src/bin; 31 earlier with 2)
remote_mac.sh run companies/autodesk/addins/room-data-sheets ./build.sh
Passed!  - Failed:     0, Passed:    70, Skipped:     0, Total:    70, Duration: 34 ms - RoomDataSheets.Core.Tests.dll (net8.0)
Passed!  - Failed:     0, Passed:   128, Skipped:     0, Total:   128, Duration: 68 ms - Brightstep.Licensing.Tests.dll (net8.0)
dist/RoomDataSheets.bundle and dist/RoomDataSheets.bundle.zip ready
```
Rule for next time (proposed for company memory): mutation checks on shared code run on a COPY (own temp dir or
worktree), never on the live `_shared` source; every add-in build on the build Mac reads the mirror's `_shared`.
Related risk, not seen here: two add-in builds at once run `dotnet test ../_shared/Licensing/tests` in the same mirror
bin/obj and can collide (build errors, not wrong asserts).

## Fix r3 (17 Dec, after independent QA `qa/2026-12-17-key-route-r3.md`; qa/ not edited)
Client behaviour unchanged (only doc comments and the ProductCode error text in KeyLicensing.cs name the new code).
| QA item | Fix | Tests (`tests/release-check.test.sh`, each asserts the reason) |
|---|---|---|
| M9 DLL not tied to the add-in | A DLL is now required (usage exit 2 without one). Every DLL must hold the code (`schedules-to-excel`), the exact buy_url and the same prod-1 key as the source; any other products.json code or old add-in folder code (e.g. `schedules-excel`) as a string = fail | QA P1 stale DLL; old code next to new; another product's code; no buy URL; other prod key; 2nd DLL (other Revit year) stale; no DLL = exit 2 |
| m-i source false passes | Every `LicenseOptions` creation (`new LicenseOptions {..}`, `new LicenseOptions()`, target-typed `LicenseOptions o = new() {..}`) needs `Mode = LicenseMode.Key` in its own initializer; any other LicenseMode value, a `(LicenseMode)` cast, `.Mode = 0/default` fail; `HttpKeyClient` built with any argument (also `HttpKeyClient c = new("...")`) fails; `typeof(<licensing type>)` fails; in licensing wiring files (any file naming LicenseOptions, KeyLicenseCheck, HttpKeyClient, IKeyClient, LicenseChecks) the only URL literals allowed are the endpoint and `https://brightsteptech.com/apps/<code>/...` | QA P2, P3, P5, P7; target-typed `new()` without Mode; `new LicenseOptions()`; `o.Mode = 0`; staging URL constant in a wiring file |
| m-n false fails | `ProductCode = Product.Code` / `BuyUrl = Product.BuyUrl` pass when the name resolves to exactly one `const`, `static readonly`, `=>` or `{ get; } =` literal (a mutable field fails). Only brightsteptech.com URLs with `/buy` are compared to the buy URL; `https://www.autodesk.com/buying` passes outside wiring files (inside one it fails as "URL in licensing wiring", by the m-i rule) | QA P4 pass; Product.Code = old code; mutable field; QA P6 pass (source and DLL); P6 URL inside a wiring file fails |
| m-k old code in samples | README wiring sample and KeyLicensing.cs doc/error text use `schedules-to-excel` and point to products.json. README step 2 lists the r3 rules | n/a (text) |

Checked before writing the wiring rule: no add-in wiring file holds a URL literal today; the only other `Mode =` in add-in
code is `BindingMode.TwoWay` (not touched: the Mode rules look only at LicenseMode, casts and `.Mode = 0/default`).
Mutation check was not run on live `_shared` (r2b rule); the release-check tests already run every case on a temp copy.

Build Mac, server vector pushed, products.json written into the mirror; mirror md5 = local (KeyLicensing.cs 7f82f253..., release-check.sh bc9e9e28...):
```
    0 Warning(s)
    0 Error(s)
Passed!  - Failed:     0, Passed:   128, Skipped:     0, Total:   128, Duration: 79 ms - Brightstep.Licensing.Tests.dll (net8.0)
Passed!  - Failed:     0, Passed:   128, Skipped:     0, Total:   128, Duration: 72 ms - Brightstep.Licensing.Tests.dll (net8.0)
release-check tests: 52 passed, 0 failed    (local: 51; one test per built Release DLL present)
```
Open after r3:
- Old-short-code check is exact string equality on DLL strings. A real string equal to another add-in's folder name
  (e.g. "keynotes", "excel-table") would fail a good build; none expected, the first wired build will show it.
- `.Mode = 0` is checked only by name, so an unrelated enum property named Mode set to 0 in add-in code would fail
  (none today). Reflection through other names or `dynamic` is not caught (contrived).
- The tests take ~70 s locally (each case copies a tree and runs python): fine for build.sh, not for every keystroke.
- A buy URL check proves the string, not the page: no `site/<code>/buy/` page exists yet (r2 note stands).

## Fix r4 (17 Dec, after independent QA `qa/2026-12-17-key-route-r4.md`; qa/ not edited)
| QA item | Fix | Tests |
|---|---|---|
| M10 Key options in an Entitlement check | release-check first normalises the add-in source: `using X = Brightstep.Licensing[.Type];` aliases resolved, `Brightstep.Licensing.` and `global::` qualifiers dropped. Then: `EntitlementLicenseCheck` / `AutodeskEntitlementClient` anywhere (code, nameof, typeof, alias target, type name in a string) = fail; `LicenseChecks.Create(` required; `new KeyLicenseCheck(` = fail; every LicenseOptions creation (now also qualified/aliased) needs `Mode = LicenseMode.Key` in its initializer. Belt and braces: `EntitlementLicenseCheck` throws `ArgumentException` when `options.Mode == Key` | release-check: QA R4, R5 (pass), R6; `global::` qualified; type alias `using E = ...EntitlementLicenseCheck`; nameof; type name in a string; no Create; direct KeyLicenseCheck. C#: `Entitlement_check_refuses_key_options` |
| m-p `=>` members | `Name => "literal"` is no longer read as an assignment (`=(?![=>])`); the resolver counts it as a constant. Today's `BuyUrl => string.IsNullOrWhiteSpace(...)` fails with the right reason ("does not resolve to exactly one constant string literal") | `Code =>`/`BuyUrl =>` literals pass; today's expression form fails for the right reason |
| m-q alias + message | Aliases as above (R5 passes). The placeholder message is now per DLL ("x.dll: holds the prod-1 placeholder") and only from DLL strings; a source-only placeholder reports the source line and never names a DLL | R5; "placeholder prod key" asserts no "dll" in the output; "dll: placeholder" asserts the per-DLL message |
| m-t host DLLs only | `*.Core.dll` arguments are skipped with "NOTE: skipped X.Core.dll: not a host DLL"; only Core DLLs = usage exit 2. README step 2: host DLLs only, one per year | Core skipped with note (pass); only Core (exit 2) |

**Change to Licensing.cs (additive, compiled into every add-in):** `LicenseMode` and `LicenseOptions.Mode` moved
from KeyLicensing.cs to Licensing.cs (Licensing.cs cannot see KeyLicensing.cs, which add-ins do not compile), plus the
constructor guard. Default Mode = Entitlement, so today's add-ins behave the same; no add-in source names `LicenseMode`
or sets `.Mode` today (grep). Licensing.cs alone (what Licensing.props compiles) builds for netstandard2.0 and net48
with 0 warnings (temp project on the build Mac).

Build Mac, server vector pushed, products.json in the mirror; mirror md5 = local (Licensing.cs 4817a562...,
KeyLicensing.cs cba9a039..., release-check.sh 4f407625...):
```
src: 0 Warning(s) 0 Error(s); Licensing.cs alone (netstandard2.0 + net48): 0 Warning(s) 0 Error(s)
Passed!  - Failed:     0, Passed:   129, Skipped:     0, Total:   129, Duration: 79 ms - Brightstep.Licensing.Tests.dll (net8.0)
Passed!  - Failed:     0, Passed:   129, Skipped:     0, Total:   129, Duration: 90 ms - Brightstep.Licensing.Tests.dll (net8.0)
release-check tests: 65 passed, 0 failed   (local 64: one test per built Release DLL present)
remote_mac.sh run companies/autodesk/addins/room-data-sheets ./build.sh: 78/78 core, 129/129 licensing, dist ready
```
No mutation run on live `_shared` (every release-check case runs on a temp copy).

Open after r4:
- The Revit/AutoCAD/Inventor host layers that compile the changed Licensing.cs build on Windows CI only; the next CI
  run of any add-in is the host-compile proof (the standalone compile above covers the file itself).
- release-check still reads source with regexes, not a C# parser: `dynamic`, reflection through computed names, or a
  helper method in another assembly are not followed (contrived).
- `EntitlementLicenseCheck` throwing at construction would surface as a host error if an add-in ever ships Key
  options to it; release-check stops that build first.
