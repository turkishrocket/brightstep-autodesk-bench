import { test } from "node:test";
const S = "/Users/eralpb/plugins/companies/autodesk/license-server";
const H = await import(S + "/test/helpers.ts");
const { DEFAULT_RATE_LIMITS } = await import(S + "/src/handler.ts");
const { SesMailer } = await import(S + "/src/ses.ts");
const { renderKeyEmail } = await import(S + "/src/mailer.ts");
const { PRODUCTS } = await import(S + "/src/products.ts");
const { makeCtx, buy, activateReq, userHash, machineHash, webhook, event, T0, TEMPLATE } = H;

test("R1 office 30 users one IP, 30-seat key, 9am burst, default limits", async () => {
  for (const kind of ["memory", "sql"] as const) {
    const c = await makeCtx(kind, { rateLimits: DEFAULT_RATE_LIMITS });
    const { key } = await buy(c, { seats: 30 });
    const res: Record<string, number> = {};
    for (let i = 0; i < 30; i++) {
      c.clock.now = T0 + 3600 + i * 10; // 30 launches within 5 minutes
      const r = await activateReq(c, { key, product: "schedules-excel", user_hash: await userHash("u" + i), machine_hash: await machineHash("PC" + i), addin_version: "1.0.0" });
      const s = r.status === 200 ? (await r.json()).status : String(r.status);
      res[s] = (res[s] ?? 0) + 1;
    }
    console.log("R1", kind, JSON.stringify(res));
    // same office, 5 add-ins: 30 users x 5 products
    const c2 = await makeCtx(kind, { rateLimits: DEFAULT_RATE_LIMITS });
    const keys: string[] = [];
    for (const p of ["schedules-excel", "keynotes", "room-finishes", "excel-table", "drawing-register"]) keys.push((await buy(c2, { seats: 30, product: p })).key);
    const r2: Record<string, number> = {};
    let n = 0;
    for (let i = 0; i < 30; i++) for (const [j, p] of ["schedules-excel", "keynotes", "room-finishes", "excel-table", "drawing-register"].entries()) {
      c2.clock.now = T0 + 3600 + (n++);
      const r = await activateReq(c2, { key: keys[j], product: p, user_hash: await userHash("u" + i, p), machine_hash: await machineHash("PC" + i), addin_version: "1.0.0" });
      const s = r.status === 200 ? (await r.json()).status : String(r.status);
      r2[s] = (r2[s] ?? 0) + 1;
    }
    console.log("R1b 30x5", kind, JSON.stringify(r2));
  }
});

test("R2 refund arrives before the checkout is processed (license not created yet)", async () => {
  const c = await makeCtx("memory");
  c.stripe.subs.set("sub_X", { id: "sub_X", customer: "cus_X", status: "active", product: "schedules-excel", plan: "month", seats: 1, latest_invoice: "in_X1" });
  c.stripe.piToInvoices.set("pi_X", [{ invoice: "in_X1", subscription: "sub_X" }]);
  const r = await webhook(c, event("charge.refunded", { id: "ch_X", refunded: true, payment_intent: "pi_X" }));
  console.log("R2 refund first:", r.status, c.logs.slice(-1), "canceled:", c.stripe.canceled);
  const r2 = await webhook(c, event("checkout.session.completed", { id: "cs_X", mode: "subscription", payment_status: "paid", subscription: "sub_X", customer: "cus_X", customer_details: { email: "b@x.test" } }));
  const key = c.mailer.sent[0]?.text.match(/BRST(-[0-9A-Z]{5}){4}/)?.[0];
  const a = await activateReq(c, { key, product: "schedules-excel", user_hash: await userHash("u"), machine_hash: await machineHash("m"), addin_version: "1" });
  console.log("R2 then checkout:", r2.status, "key mailed:", !!key, "activate:", (await a.json()).status, "sub status:", c.stripe.subs.get("sub_X")!.status);
});

test("R3 refund of latest invoice while a newer seat-proration invoice is latest", async () => {
  const c = await makeCtx("memory");
  const { key, sub } = await buy(c, { seats: 2, plan: "year" });
  c.stripe.subs.get(sub)!.latest_invoice = "in_proration_2";
  c.stripe.piToInvoices.set("pi_main", [{ invoice: `in_${sub}_1`, subscription: sub }]);
  const r = await webhook(c, event("charge.refunded", { id: "ch_main", refunded: true, payment_intent: "pi_main" }));
  const a = await activateReq(c, { key, product: "schedules-excel", user_hash: await userHash("u"), machine_hash: await machineHash("m"), addin_version: "1" });
  console.log("R3:", r.status, (await a.json()).status, "canceled:", c.stripe.canceled, c.logs.filter((l) => /REVIEW|revoked|review/.test(l)));
});

test("R4 double cancel: refund and lost dispute on the same charge; cancel 404s once", async () => {
  const c = await makeCtx("memory");
  const { key, sub } = await buy(c, { seats: 1, plan: "month" });
  c.stripe.piToInvoices.set("pi_1", [{ invoice: `in_${sub}_1`, subscription: sub }]);
  const [a, b] = await Promise.all([
    webhook(c, event("charge.refunded", { id: "ch_1", refunded: true, payment_intent: "pi_1" })),
    webhook(c, event("charge.dispute.closed", { id: "dp_1", status: "lost", charge: "ch_1", payment_intent: "pi_1" })),
  ]);
  console.log("R4 concurrent:", a.status, b.status, "cancel calls:", c.stripe.canceled.length);
  const r = await webhook(c, event("customer.subscription.deleted", { id: sub, status: "canceled" }, T0 + 5));
  const r2 = await webhook(c, event("invoice.paid", { id: "in_late", subscription: sub }, T0 + 6));
  const x = await activateReq(c, { key, product: "schedules-excel", user_hash: await userHash("u"), machine_hash: await machineHash("m"), addin_version: "1" });
  console.log("R4 after deleted+invoice.paid:", r.status, r2.status, (await x.json()).status);
});

test("R5 Stripe API down during invoice.paid and refund", async () => {
  const c = await makeCtx("memory");
  const { sub } = await buy(c, { seats: 1 });
  const orig = c.stripe.getSubscription.bind(c.stripe);
  c.stripe.getSubscription = async () => { throw new Error("stripe GET /v1/subscriptions -> 503"); };
  const ev = event("invoice.paid", { id: "in_2", subscription: sub }, T0 + 10);
  const r1 = await webhook(c, ev);
  c.stripe.getSubscription = orig;
  const r2 = await webhook(c, ev);
  console.log("R5 invoice.paid 503 then retry:", r1.status, r2.status, c.logs.filter((l) => l.includes("FAILED")));
});

test("R6 subscription.updated older than invoice.paid fresh read; same-second tie active->expired->active", async () => {
  const c = await makeCtx("memory");
  const { key, sub } = await buy(c, { seats: 1 });
  // past_due -> card fixed: invoice.paid (fresh: active) at T0+100, then a delayed updated(status=past_due) created T0+50
  c.stripe.subs.get(sub)!.status = "active";
  await webhook(c, event("invoice.paid", { id: "in_3", subscription: sub }, T0 + 100));
  await webhook(c, event("customer.subscription.updated", { id: sub, customer: "c", status: "unpaid", items: { data: [{ quantity: 1, price: { metadata: { product: "schedules-excel", plan: "year" } } }] } }, T0 + 50));
  const a = await activateReq(c, { key, product: "schedules-excel", user_hash: await userHash("u"), machine_hash: await machineHash("m"), addin_version: "1" });
  console.log("R6 late older unpaid after fresh active:", (await a.json()).status);
  // unpaid (expired) then card fixed: Stripe sends updated(active) in the SAME second as the unpaid event
  await webhook(c, event("customer.subscription.updated", { id: sub, customer: "c", status: "unpaid", items: { data: [{ quantity: 1, price: { metadata: { product: "schedules-excel", plan: "year" } } }] } }, T0 + 200));
  await webhook(c, event("customer.subscription.updated", { id: sub, customer: "c", status: "active", items: { data: [{ quantity: 1, price: { metadata: { product: "schedules-excel", plan: "year" } } }] } }, T0 + 200));
  const b = await activateReq(c, { key, product: "schedules-excel", user_hash: await userHash("u"), machine_hash: await machineHash("m"), addin_version: "1" });
  console.log("R6 unpaid->active same second, no invoice.paid:", (await b.json()).status);
});

test("R7 SES error body that names the recipient (sandbox / unverified identity)", async () => {
  const logs: string[] = [];
  const m = new SesMailer({ region: "eu-west-1", from: "Brightstep Tech <contact@brightsteptech.com>", creds: { accessKeyId: "AKIAQAQAQAQAQAQAQAQA", secretAccessKey: "s3cr3t" },
    fetch: (async () => new Response(JSON.stringify({ message: "Email address is not verified. The following identities failed the check in region EU-WEST-1: buyer.name@firm.example" }), { status: 400 })) as any });
  try { await m.send({ to: "buyer.name@firm.example", subject: "s", text: "BRST-AAAAA-BBBBB-CCCCC-DDDDD" }); } catch (e) { logs.push((e as Error).message); }
  console.log("R7 error message:", logs[0], "| contains address:", logs[0].includes("buyer.name@firm.example"), "| contains secret:", logs[0].includes("s3cr3t"));
  // end to end: what the webhook handler logs
  const c = await makeCtx("memory", { mailer: m });
  c.stripe.subs.set("sub_Y", { id: "sub_Y", customer: "cus_Y", status: "active", product: "schedules-excel", plan: "month", seats: 1, latest_invoice: "in_Y1" });
  await webhook(c, event("checkout.session.completed", { id: "cs_Y", mode: "subscription", payment_status: "paid", subscription: "sub_Y", customer: "cus_Y", customer_details: { email: "buyer.name@firm.example" } }));
  console.log("R7 worker log has address:", c.logs.some((l) => l.includes("buyer.name@firm.example")), c.logs.slice(-1));
});

test("R8 key e-mail buy_url per product vs live site slugs", () => {
  for (const code of Object.keys(PRODUCTS)) {
    const m = renderKeyEmail(TEMPLATE, { product: code, key: "BRST-AAAAA-BBBBB-CCCCC-DDDDD", seats: 1, plan: "month", portalUrl: "p" });
    console.log("R8", code, m.text.trim().split("\n").pop());
  }
});
