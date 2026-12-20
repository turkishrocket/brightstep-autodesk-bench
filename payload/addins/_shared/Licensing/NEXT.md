# License-key route: open items (after pre-deploy QA r5, 17 Dec 2026: clean 0/0/4)
Report: `qa/2026-12-17-key-route-r5.md`. Fix before wiring the first add-in:
- m-w (must fix at wiring): release-check misses a target-typed `new() { ... }` LicenseOptions; a second options object with Mode = Key can pass a build that runs Entitlement (trial-only lock-out).
- m-u: a check refused at the per-key cap still writes 1 D1 row (keyip counter written first); README "Over any limit: 0" is wrong; RL_IP does not help against many IPs.
- m-v: unknown-key cap does not hold for 200 parallel requests or 1,000 IPv6 addresses in one /64 (D1 reads only).
- m-x: README sweep row counts rows, not writes (worst case ~21,600 writes/day).
- Nits: `using` alias with spaces; `o.Mode` set later; Activator.CreateInstance; in-memory limiter clears all counters when full.
Wiring gates (not defects): board vote; Autodesk answer; /buy/ pages; privacy + EULA rewrite (key check goes to Brightstep); prod-1 key pair, KEY_ENC_SECRET, SES for brightsteptech.com (platform); Stripe products + webhook secret (finance-legal); Cloudflare paid plan or RL_IP binding (money if paid: owner queue); Licensing.props compiles KeyLicensing.cs; Windows host test per listed year.
