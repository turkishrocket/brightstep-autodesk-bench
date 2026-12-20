// QA r3 probes (copies only; never part of the product). Run: cd license-server && node --test <this file>
import { test } from "node:test";
const S = "/Users/eralpb/plugins/companies/autodesk/license-server";
const H = await import(S + "/test/helpers.ts");
const { DEFAULT_RATE_LIMITS } = await import(S + "/src/handler.ts");
const { refundsKeepLicense } = await import(S + "/src/stripe.ts");
const { makeCtx, buy, activateReq, userHash, machineHash, webhook, event, T0 } = H;
const P = "schedules-to-excel";
async function act(c: any, key: string, u: string, m = "PC1", p = P) {
  const r = await activateReq(c, { key, product: p, user_hash: await userHash(u, p), machine_hash: await machineHash(m), addin_version: "1.0.0" });
  return r.status === 200 ? (await r.json()).status : `${r.status}${r.headers.get("retry-after") ? " ra=" + r.headers.get("retry-after") : ""}`;
}
const tally = (o: Record<string, number>, s: string) => { o[s.replace(/ ra=\d+/, "")] = (o[s.replace(/ ra=\d+/, "")] ?? 0) + 1; };

test("S1 leaked 1-seat key from 300 IPs in 10 min; then the real owner", async () => {
  const c = await makeCtx("sql", { rateLimits: DEFAULT_RATE_LIMITS });
  const { key } = await buy(c, { seats: 1 });
  c.clock.now = T0 + 6000; c.ip.value = "198.51.100.1";
  console.log("S1 owner first", await act(c, key, "owner"));
  const res: Record<string, number> = {};
  for (let i = 0; i < 300; i++) { c.ip.value = `10.9.${i >> 8}.${i & 255}`; c.clock.now = T0 + 6000 + i; tally(res, await act(c, key, "thief" + i)); }
  c.ip.value = "198.51.100.1";
  const owner = await act(c, key, "owner");
  console.log("S1", JSON.stringify(res), "owner after:", owner);
});

test("S2 100-seat key, 100 users one IP, 3 Revit launches each in 10 min; 150-user office x 5 add-ins one IP", async () => {
  const c = await makeCtx("sql", { rateLimits: DEFAULT_RATE_LIMITS });
  const { key } = await buy(c, { seats: 100 });
  const res: Record<string, number> = {};
  let n = 0;
  for (let k = 0; k < 3; k++) for (let i = 0; i < 100; i++) { c.clock.now = T0 + 6000 + (n++); tally(res, await act(c, key, "u" + i, "PC" + i)); }
  console.log("S2a 100x3", JSON.stringify(res));
  const c2 = await makeCtx("sql", { rateLimits: DEFAULT_RATE_LIMITS });
  const prods = ["schedules-to-excel", "keynote-manager", "room-finish-schedule-sync", "link-excel-tables-to-sheets", "drawing-register"];
  const keys: string[] = [];
  for (const p of prods) keys.push((await buy(c2, { seats: 150, product: p })).key);
  const r2: Record<string, number> = {};
  n = 0;
  for (let i = 0; i < 150; i++) for (const [j, p] of prods.entries()) { c2.clock.now = T0 + 6000 + Math.floor(n++ / 2); tally(r2, await act(c2, keys[j], "u" + i, "PC" + i, p)); }
  console.log("S2b 150 users x 5 add-ins, one IP, 375 s", JSON.stringify(r2));
});

test("S3 key mail accepted by SES, then markKeyMailed fails (D1 blip): buyer uses key 1, sweep mails key 2", async () => {
  const c: any = await makeCtx("memory");
  const orig = c.store.markKeyMailed.bind(c.store);
  let fail = 1;
  c.store.markKeyMailed = async (id: string, now: number) => { if (fail-- > 0) throw new Error("D1_ERROR: network"); return orig(id, now); };
  const { key, mail } = await buy(c, { seats: 2 });
  console.log("S3 mails after checkout", c.mailer.sent.length, "key1", key ? "present" : "none", mail ? "" : "");
  c.clock.now = T0 + 60;
  console.log("S3 buyer activates key 1:", await act(c, key, "buyer"));
  c.clock.now = T0 + 300;
  const n = await c.handle.sweep(); await c.handle.idle();
  console.log("S3 sweep sent", n, "mails total", c.mailer.sent.length);
  c.clock.now = T0 + 86400 * 3;
  console.log("S3 key 1 three days later:", await act(c, key, "buyer"));
});

test("S4 worker cut after SES accepted (send never returns): sweep after 120 s rotates the used key", async () => {
  const c: any = await makeCtx("memory");
  const origSend = c.mailer.send.bind(c.mailer);
  let hang = 1;
  c.mailer.send = async (m: any) => { await origSend(m); if (hang-- > 0) return new Promise(() => {}); };
  // do not wait for idle: the deferred send never finishes (Worker cut off)
  c.stripe.subs.set("sub_C", { id: "sub_C", customer: "cus_C", status: "active", product: P, plan: "year", seats: 1, latest_invoice: "in_C1" });
  await webhook(c, event("checkout.session.completed", { id: "cs_C", mode: "subscription", payment_status: "paid", subscription: "sub_C", customer: "cus_C", customer_details: { email: "b@example.test" } }), { noWait: true });
  await new Promise((r) => setTimeout(r, 50));
  const key1 = c.mailer.sent[0]?.text.match(/BRST(-[0-9A-Z]{5}){4}/)?.[0];
  c.clock.now = T0 + 30; console.log("S4 key1 activate:", await act(c, key1, "buyer"));
  c.clock.now = T0 + 125; const n = await c.handle.sweep(); await new Promise((r) => setTimeout(r, 50));
  console.log("S4 sweep sent", n, "mails", c.mailer.sent.length, "key1 after:", await act(c, key1, "buyer"));
});

test("S5 review mails carry no buyer data; keep_license on an EARLIER partial refund", async () => {
  const c = await makeCtx("memory");
  const { sub } = await buy(c, { seats: 1, email: "jane.doe@firm.example" });
  c.stripe.piToInvoices.set("pi_1", [{ invoice: `in_${sub}_1`, subscription: sub }]);
  c.clock.now = T0 + 100;
  await webhook(c, event("charge.refunded", { id: "ch_1", refunded: false, payment_intent: "pi_1" }));
  await webhook(c, event("charge.dispute.closed", { id: "dp_1", status: "lost", charge: "ch_9", payment_intent: null }));
  const admin = c.mailer.sent.filter((m: any) => m.to === "owner@example.test");
  console.log("S5 review mails", admin.length, "contain buyer email:", admin.some((m: any) => /jane|firm\.example|BRST-/.test(m.subject + m.text)));
  console.log("S5 keep_license: [partial goodwill keep_license=1, later full refund no metadata] ->", refundsKeepLicense([{ metadata: { keep_license: "1" } }, { metadata: {} }]));
});
