// QA r5 probes (copy of the server only).
import { test } from "node:test";
import assert from "node:assert/strict";
import { activateReq, buy, countingDb, event, makeCtx, machineHash, userHash, webhook, T0, type Ctx } from "./helpers.ts";
import { SqlStore } from "../src/sql-store.ts";
import { openSqlite } from "../src/node-sqlite.ts";
import { generateKey, normaliseKey } from "../src/key.ts";
import { DEFAULT_RATE_LIMITS } from "../src/handler.ts";
import { LayeredIpLimiter, MemoryLimiter } from "../src/ratelimit.ts";

async function sqlCtx(over: any = {}) {
  const db = countingDb(openSqlite(":memory:").db);
  const c = await makeCtx("sql", { rateLimits: DEFAULT_RATE_LIMITS, ...over }, new SqlStore(db));
  return { c, db };
}
async function check(c: Ctx, key: string, user = "U1", product = "schedules-to-excel") {
  return activateReq(c, { key: normaliseKey(key) ?? key, product, user_hash: await userHash(user, product), machine_hash: await machineHash("PC1"), addin_version: "1.0.0" });
}
const ipOf = (c: Ctx) => (c as any);

test("P1 unknown-key cap under concurrency (one IP, 200 parallel requests)", async () => {
  const { c, db } = await sqlCtx();
  const rs = await Promise.all(Array.from({ length: 200 }, () => check(c, generateKey().normalised)));
  const ok = rs.filter((r) => r.status === 200).length;
  console.log(`P1 parallel unknown keys answered 200: ${ok} of 200 (cap 50); writes ${db.writes}`);
});

test("P2 unknown-key cap vs IPv6 rotation inside one /64", async () => {
  // clientIp in makeCtx is () => ip.value; find it through a request header instead: rebuild with our own clientIp
  let cur = "2001:db8:1:2::1";
  const { c, db } = await sqlCtx({ clientIp: () => cur });
  let ok = 0;
  for (let i = 0; i < 1000; i++) { cur = `2001:db8:1:2::${(i + 1).toString(16)}`; if ((await check(c, generateKey().normalised)).status === 200) ok++; }
  console.log(`P2 1000 unknown keys from 1000 addresses of one /64: ${ok} answered 200; D1 statements ${db.statements}, writes ${db.writes}`);
});

test("P3 memory limiter full -> clear() resets the main IP's counters", async () => {
  const mem = new MemoryLimiter(1000);
  const w = 0;
  for (let i = 0; i < 50; i++) mem.add("unk:attacker", w);
  const before = mem.peek("unk:attacker", w);
  for (let i = 0; i < 1000; i++) mem.add(`ip:filler${i}`, w);
  console.log(`P3 unk:attacker before ${before}, after 1000 fillers in the same window ${mem.peek("unk:attacker", w)} (maxEntries 1000; default 100000)`);
});

test("P4 D1 rows: known key from many IPs to the per-key cap; sweep writes per failing row", async () => {
  let cur = "198.51.100.1";
  const { c, db } = await sqlCtx({ clientIp: () => cur });
  const { key } = await buy(c, { seats: 1 });
  const w0 = db.writes;
  let ok = 0;
  for (let i = 0; i < 260; i++) { cur = `198.51.100.${(i % 250) + 1}`; if ((await check(c, key)).status === 200) ok++; }
  console.log(`P4a one key, 260 checks over 250 IPs in one window: ${ok} allowed, rows written ${db.writes - w0} (${((db.writes - w0) / ok).toFixed(2)} per allowed)`);
});

test("P5 sweep: rows written per failing row per attempt", async () => {
  const { c, db } = await sqlCtx();
  const orig = c.mailer.send.bind(c.mailer);
  c.mailer.send = async (m: any) => { if (m.to.startsWith("bad")) throw new Error("SES 400"); return orig(m); };
  for (let i = 0; i < 30; i++) {
    c.stripe.subs.set(`sub_${i}`, { id: `sub_${i}`, customer: `cus_${i}`, status: "active", product: "keynote-manager", plan: "year", seats: 1, latest_invoice: `in_${i}` });
    await webhook(c, event("checkout.session.completed", { id: `cs_${i}`, mode: "subscription", payment_status: "paid", subscription: `sub_${i}`, customer: `cus_${i}`, customer_details: { email: `bad${i}@x.test` } }));
  }
  await c.handle.idle();
  c.clock.now += 300;
  const w0 = db.writes;
  await c.handle.sweep(); await c.handle.idle();
  console.log(`P5 one sweep with 30 due failing rows (cap 25): rows written ${db.writes - w0}`);
  // run a full day
  const w1 = db.writes;
  for (let t = 0; t < 288; t++) { c.clock.now += 300; await c.handle.sweep(); await c.handle.idle(); }
  console.log(`P5 next 24 h, 30 failing rows: rows written ${db.writes - w1}`);
});
