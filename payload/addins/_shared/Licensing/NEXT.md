# License-key route: open items (after pre-deploy QA r5, 17 Dec 2026: clean 0/0/4)
Report: `qa/2026-12-17-key-route-r5.md`. Fix before wiring the first add-in:
- m-w (must fix at wiring): release-check misses a target-typed `new() { ... }` LicenseOptions; a second options object with Mode = Key can pass a build that runs Entitlement (trial-only lock-out).
- m-u: a check refused at the per-key cap still writes 1 D1 row (keyip counter written first); README "Over any limit: 0" is wrong; RL_IP does not help against many IPs.
- m-v: unknown-key cap does not hold for 200 parallel requests or 1,000 IPv6 addresses in one /64 (D1 reads only).
- m-x: README sweep row counts rows, not writes (worst case ~21,600 writes/day).
- Nits: `using` alias with spaces; `o.Mode` set later; Activator.CreateInstance; in-memory limiter clears all counters when full.
Wiring gates (not defects): board vote; Autodesk answer; /buy/ pages; privacy + EULA rewrite (key check goes to Brightstep); prod-1 key pair, KEY_ENC_SECRET, SES for brightsteptech.com (platform); Stripe products + webhook secret (finance-legal); Cloudflare paid plan or RL_IP binding (money if paid: owner queue); Licensing.props compiles KeyLicensing.cs; Windows host test per listed year.

## 20 Dec 2026 18:55: trial key no longer depends on AppId (search-sites B79 m7) - FIXED in source
- `Licensing.cs` Key(): app id left out (""), so a trial started on a pre-listing build keeps its start date when the
  listed build (AppId set) runs. Red test `Trial_started_before_the_app_id_was_set_carries_over_to_the_listed_build`
  failed on the old code (TrialExpired), passes now; 130/130 on this Mac. Byte-identical key for every shipped build
  (AppId ""), so frozen dists need no rebuild; each add-in picks it up at its AppId build before submit.
- (21 Dec, TCP QA r7) KeyLicensing.cs:569 user text says 'cancelled' (US: 'canceled'). Shared code: change only in a batch that rebuilds every add-in dist, then each add-in's pages unaffected.
