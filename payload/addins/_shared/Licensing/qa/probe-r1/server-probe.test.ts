import { test } from "node:test";
import assert from "node:assert/strict";
const S = "/Users/eralpb/plugins/companies/autodesk/license-server/";
const H = await import(S + "test/helpers.ts");
const { normaliseKey } = await import(S + "src/key.ts");
const { verifyLease } = await import(S + "src/lease.ts");

async function act(c: any, key: string, user: string, machine = "PC1", product = "schedules-excel") {
  const r = await H.activateReq(c, { key, product, user_hash: await H.userHash(user, product), machine_hash: await H.machineHash(machine), addin_version: "1.0.0" });
  return { code: r.status, body: await r.json() };
}

test("P1 seat squat: key holder fills seats with junk user hashes, buyer locked out", async () => {
  const c = await H.makeCtx("sql");
  const { key } = await H.buy(c, { seats: 2 });
  for (const u of ["junk1", "junk2"]) assert.equal((await act(c, key, u)).body.status, "ok");
  const r = await act(c, key, "real-buyer");
  console.log("P1 buyer:", r.body.status);
});

test("P2 same-second order: subscription.deleted then invoice.paid with equal created", async () => {
  const c = await H.makeCtx("sql");
  const { key, sub } = await H.buy(c, { seats: 1 });
  const t = H.T0 + 1000;
  await H.webhook(c, H.event("customer.subscription.deleted", { id: sub, status: "canceled" }, t));
  console.log("P2 after deleted:", (await act(c, key, "u1")).body.status);
  await H.webhook(c, H.event("invoice.paid", { id: "in_x", subscription: sub }, t));
  console.log("P2 after invoice.paid same second:", (await act(c, key, "u1")).body.status);
});

test("P3 full refund of an old month while subscription still billing -> revoked; nothing cancels the subscription", async () => {
  const c = await H.makeCtx("sql");
  const { key, sub, cus } = await H.buy(c, { seats: 1, plan: "month" });
  c.stripe.piToSubs.set("pi_month1", [sub]);
  await H.webhook(c, H.event("charge.refunded", { id: "ch_1", refunded: true, payment_intent: "pi_month1", customer: cus }, H.T0 + 60 * 86400));
  console.log("P3 after refunding month 1:", (await act(c, key, "u1")).body.status);
  await H.webhook(c, H.event("invoice.paid", { id: "in_m4", subscription: sub }, H.T0 + 90 * 86400));
  console.log("P3 after next month paid:", (await act(c, key, "u1")).body.status);
});

test("P4 normalisation: server accepts unicode spaces/newlines the client strips? ", async () => {
  const k = "BRST-7K3QX-9ZM2P-DV4TR-8HWC";
  const c = await H.makeCtx("memory");
  const { key } = await H.buy(c, { seats: 1 });
  for (const [name, v] of [["nbsp", key.replace(/-/g, "\u00a0")], ["crlf", key.replace("-", "\r\n")], ["en-dash", key.replace(/-/g, "\u2013")], ["lower", key.toLowerCase()], ["no prefix", key.slice(5)]] as const)
    console.log("P4", name, "server normalise:", normaliseKey(v) !== null);
});

test("P5 sql injection strings in product/key are rejected as 400, never reach SQL", async () => {
  const c = await H.makeCtx("sql");
  const r1 = await H.activateReq(c, { key: "' OR 1=1 --", product: "x' OR '1'='1", user_hash: "a".repeat(64), machine_hash: "b".repeat(64), addin_version: "1" });
  const r2 = await H.activateReq(c, { key: "BRST-' OR 1=1--", product: "schedules-excel", user_hash: "a".repeat(64), machine_hash: "b".repeat(64), addin_version: "1" });
  console.log("P5", r1.status, r2.status, await r2.text());
});

test("P6 key alone: response carries no e-mail / customer / sub ids", async () => {
  const c = await H.makeCtx("sql");
  const { key } = await H.buy(c, { seats: 1, email: "secret-buyer@corp.test" });
  const r = await act(c, key, "attacker");
  const lease = r.body.lease as string;
  const payload = Buffer.from(lease.split(".")[0], "base64url").toString();
  console.log("P6 body keys:", Object.keys(r.body), "payload:", payload);
  assert.ok(!JSON.stringify(r.body).includes("secret-buyer") && !payload.includes("cus_") && !payload.includes("sub_"));
});

test("P7 per-key rate limit: an attacker with the key starves the real users (429)", async () => {
  const c = await H.makeCtx("sql", { rateLimits: { windowSec: 600, perIp: 60, perKey: 20 } });
  const { key } = await H.buy(c, { seats: 5 });
  for (let i = 0; i < 20; i++) { c.ip.value = "198.51.100." + i; await act(c, key, "attacker"); }
  c.ip.value = "203.0.113.50";
  console.log("P7 real user after 20 attacker calls:", (await act(c, key, "real")).code);
});

test("P8 replay: webhook with old t outside tolerance and duplicate id", async () => {
  const c = await H.makeCtx("sql");
  const ev = H.event("invoice.paid", { id: "in_y", subscription: "sub_none" });
  console.log("P8 t-301:", (await H.webhook(c, ev, { t: c.clock.now - 301 })).status, "t+301:", (await H.webhook(c, ev, { t: c.clock.now + 301 })).status);
});

test("P9 subscription states", async () => {
  const c = await H.makeCtx("sql");
  const { key, sub } = await H.buy(c, { seats: 1 });
  let t = H.T0;
  for (const st of ["past_due", "unpaid", "active", "incomplete_expired", "paused", "canceled", "active"]) {
    t += 10;
    await H.webhook(c, H.event("customer.subscription.updated", { id: sub, customer: "c", status: st, items: { data: [{ quantity: 1, price: { metadata: { product: "schedules-excel", plan: "year" } } }] } }, t));
    console.log("P9", st, "->", (await act(c, key, "u1")).body.status);
  }
});

test("P10 partial refunds adding up to full (last event refunded:true) -> revoked", async () => {
  const c = await H.makeCtx("sql");
  const { key, sub, cus } = await H.buy(c, { seats: 1 });
  c.stripe.piToSubs.set("pi_1", [sub]);
  await H.webhook(c, H.event("charge.refunded", { id: "ch_2", refunded: false, amount_refunded: 100, payment_intent: "pi_1", customer: cus }));
  console.log("P10 partial:", (await act(c, key, "u1")).body.status);
  await H.webhook(c, H.event("charge.refunded", { id: "ch_2", refunded: true, payment_intent: "pi_1", customer: cus }));
  console.log("P10 rest:", (await act(c, key, "u1")).body.status);
});

test("P11 dispute (chargeback) events", async () => {
  const c = await H.makeCtx("sql");
  const { key } = await H.buy(c, { seats: 1 });
  const r = await H.webhook(c, H.event("charge.dispute.created", { id: "dp_1", charge: "ch_x" }));
  console.log("P11 dispute status", r.status, c.logs.at(-1), "activate:", (await act(c, key, "u1")).body.status);
});
