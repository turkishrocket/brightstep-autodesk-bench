// QA r4 probes (copy of the server; live source untouched).
import { test } from "node:test";
import assert from "node:assert/strict";
import { makeCtx, buy, activateReq, machineHash, userHash, T0, event, webhook } from "./helpers.ts";
import { createKeyBox } from "../src/keybox.ts";
import { SqlStore } from "../src/sql-store.ts";
import { openSqlite } from "../src/node-sqlite.ts";
import { MemoryMailer } from "../src/mailer.ts";
import { generateKey, keyHash } from "../src/key.ts";

const out: Record<string, unknown> = {};
const report = (k: string, v: unknown) => { out[k] = v; console.log(`PROBE ${k}: ${JSON.stringify(v)}`); };

test("K1 keybox: 10,000 seals, distinct IVs; AAD binds the license id; tamper fails", async () => {
  const kb = await createKeyBox("x".repeat(40));
  const ivs = new Set<string>();
  for (let i = 0; i < 10000; i++) ivs.add((await kb.seal("BRST-AAAAA-AAAAA-AAAAA-AAAAA", "lic_1")).split(".")[1]);
  let wrongLid = "opened";
  const s = await kb.seal("BRST-AAAAA-AAAAA-AAAAA-AAAAA", "lic_A");
  try { await kb.open(s, "lic_B"); } catch { wrongLid = "refused"; }
  const kb2 = await createKeyBox("y".repeat(40));
  let wrongSecret = "opened";
  try { await kb2.open(s, "lic_A"); } catch { wrongSecret = "refused"; }
  report("K1", { seals: 10000, distinctIvs: ivs.size, wrongLid, wrongSecret, format: s.split(".")[0] });
  assert.equal(ivs.size, 10000);
});

test("K2 sealed copy gone after mail; DB row never holds the plain key", async () => {
  const c = await makeCtx("sql");
  const b = await buy(c);
  const lic = await c.store.getLicenseBySubscription(b.sub);
  report("K2", { mailed: !!lic?.key_mailed_at, key_sealed: lic?.key_sealed, plainInRow: JSON.stringify(lic).includes(b.key), plainInLogs: c.logs.some((l) => l.includes(b.key)) });
  assert.equal(lic?.key_sealed, null);
});

test("K3 ciphertext moved to another license row: refused, review mail, no wrong key mailed", async () => {
  const db = openSqlite(":memory:").db; const store = new SqlStore(db);
  const mailer = new MemoryMailer();
  const c = await makeCtx("sql", { store, mailer });
  mailer.failNext = 2; // both first mails fail, both rows keep sealed keys
  const a = await buy(c, { sub: "sub_A", email: "a@example.test" });
  const b = await buy(c, { sub: "sub_B", email: "b@example.test" });
  const la = (await store.getLicenseBySubscription("sub_A"))!; const lb = (await store.getLicenseBySubscription("sub_B"))!;
  await store.updateLicense(lb.id, { key_sealed: la.key_sealed });
  c.clock.now += 300; mailer.sent.length = 0;
  await c.handle.sweep(); await c.handle.idle();
  report("K3", { mailsTo: mailer.sent.map((m) => `${m.to}: ${m.subject}`) });
  assert.ok(!mailer.sent.some((m) => m.to === "b@example.test"));
});

test("K4 KEY_ENC_SECRET rotated with one unmailed row: review mails per sweep over 1 hour", async () => {
  const db = openSqlite(":memory:").db; const store = new SqlStore(db);
  const mailer = new MemoryMailer();
  const c1 = await makeCtx("sql", { store, mailer });
  mailer.failNext = 1;
  await buy(c1, { sub: "sub_R" });
  const c2 = await makeCtx("sql", { store, mailer, keyBox: await createKeyBox("rotated-secret-0123456789abcdefghijk") });
  c2.clock.now = c1.clock.now; mailer.sent.length = 0;
  for (let i = 0; i < 12; i++) { c2.clock.now += 300; await c2.handle.sweep(); await c2.handle.idle(); }
  const reviews = mailer.sent.filter((m) => m.to === "owner@example.test").length;
  report("K4", { sweeps: 12, reviewMailsToOwner: reviews, buyerMails: mailer.sent.length - reviews });
});

test("K5 permanent mail failure (bad address): retries per sweep for a day, owner told?", async () => {
  const db = openSqlite(":memory:").db; const store = new SqlStore(db);
  const mailer = new MemoryMailer();
  const bad = { attempts: 0, sent: mailer.sent, async send(m: any) { if (m.to === "typo@bad") { bad.attempts++; throw new Error("MessageRejected (test)"); } mailer.sent.push(m); } };
  const c = await makeCtx("sql", { store, mailer: bad as any });
  await buy(c, { sub: "sub_T", email: "typo@bad" });
  for (let i = 0; i < 288; i++) { c.clock.now += 300; await c.handle.sweep(); await c.handle.idle(); }
  report("K5", { sendAttempts: bad.attempts, reviewMailsToOwner: mailer.sent.filter((m) => m.to === "owner@example.test").length });
});

test("K6 head of line: 50 old stuck rows (no sealed key) hide a new buyer from the sweep", async () => {
  const db = openSqlite(":memory:").db; const store = new SqlStore(db);
  const mailer = new MemoryMailer();
  const c = await makeCtx("sql", { store, mailer });
  for (let i = 0; i < 50; i++) {
    const k = generateKey();
    await store.insertLicense({ id: `lic_old${i}`, key_hash: await keyHash(k.normalised), product: "schedules-to-excel", plan: "year", seats: 1, status: "revoked", stripe_status: "canceled", stripe_customer_id: "cus", stripe_subscription_id: `sub_old${i}`, email: `o${i}@example.test`, created_at: T0 - 1000 + i, updated_at: T0, synced_at: T0, key_mailed_at: null, checkout_session_id: `cs_old${i}`, mail_claimed_at: null, key_sealed: null } as any);
  }
  mailer.failNext = 1;
  const b = await buy(c, { sub: "sub_new", email: "new@example.test" });
  for (let i = 0; i < 6; i++) { c.clock.now += 300; await c.handle.sweep(); await c.handle.idle(); }
  report("K6", { newBuyerKeyMailed: mailer.sent.some((m) => m.to === "new@example.test"), note: "50 revoked+unmailed rows (refunded before the mail went out)" });
});

test("K7 per-IP 5,000: database writes per request, unknown well-formed keys from one IP", async () => {
  const raw = openSqlite(":memory:"); let writes = 0;
  const w = (s: string) => { if (/^\s*(INSERT|UPDATE|DELETE)/i.test(s)) writes++; };
  const db = { run: async (s: string, p?: any[]) => { w(s); return raw.db.run(s, p); }, all: async (s: string, p?: any[]) => { w(s); return raw.db.all(s, p); } } as any;
  const c = await makeCtx("sql", { store: new SqlStore(db), rateLimits: { windowSec: 600, perIp: 5000, perKeyIp: 20, perKey: 200 } });
  const codes: Record<string, number> = {};
  writes = 0;
  for (let i = 0; i < 6000; i++) {
    const k = generateKey();
    const r = await activateReq(c, { key: k.display, product: "schedules-to-excel", user_hash: await userHash("u" + i), machine_hash: await machineHash("m" + i), addin_version: "1.0.0" });
    codes[r.status] = (codes[r.status] ?? 0) + 1;
  }
  const rows = (raw.raw.prepare("SELECT COUNT(*) n FROM rate_limits").get() as any).n;
  report("K7", { requests: 6000, httpCodes: codes, dbWrites: writes, writesPerRequest: +(writes / 6000).toFixed(2), rateLimitRows: rows });
});

test("K8 newest-refund: same-second refunds, and a failed newest refund carrying keep_license", async () => {
  const { refundsKeepLicense } = await import("../src/stripe.ts");
  const sameSecondFlagSecond = refundsKeepLicense([{ id: "re_full", created: 100, metadata: {} }, { id: "re_gw", created: 100, metadata: { keep_license: "1" } }] as any);
  const failedNewest = refundsKeepLicense([{ id: "re_x", created: 200, status: "failed", metadata: { keep_license: "1" } }, { id: "re_full", created: 100, status: "succeeded", metadata: {} }] as any);
  report("K8", { sameSecondListedNewestFirstNoFlag: sameSecondFlagSecond, failedNewestFlaggedKeeps: failedNewest });
});
