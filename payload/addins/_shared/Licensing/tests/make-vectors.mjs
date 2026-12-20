// Writes vectors/lease-test-1.json with a fresh test-1 key pair (WebCrypto, as the Cloudflare server uses).
// Run once: node make-vectors.mjs. The test-1 private key is a TEST key: never a release secret.
import { writeFileSync, readFileSync, existsSync } from "node:fs";
import { createHash } from "node:crypto";
const A = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
// Check symbol weights (2i - 1), i = 1..19 (FORMAT change of 17 Dec 21:45).
const check = (b19) => A[[...b19].reduce((s, c, i) => s + (2 * (i + 1) - 1) * A.indexOf(c), 0) % 32];
const sha = (s) => createHash("sha256").update(s, "utf8").digest("hex");
const b64u = (b) => Buffer.from(b).toString("base64url");
const pem = (label, der) => `-----BEGIN ${label}-----\n${Buffer.from(der).toString("base64").match(/.{1,64}/g).join("\n")}\n-----END ${label}-----\n`;

// The test-1 key pair is shared with license-server (its vectors are signed with it): keep it once made.
// A new pair only with --new-key-pair (then the server must regenerate its vectors too).
const FILE = new URL("./vectors/lease-test-1.json", import.meta.url);
const old = existsSync(FILE) && !process.argv.includes("--new-key-pair") ? JSON.parse(readFileSync(FILE, "utf8")) : null;
const unpem = (p) => Buffer.from(p.replace(/-----[^-]+-----/g, "").replace(/\s+/g, ""), "base64");
const kp = old
  ? { privateKey: await crypto.subtle.importKey("pkcs8", unpem(old.private_key_pkcs8_pem), { name: "ECDSA", namedCurve: "P-256" }, true, ["sign"]),
      publicKey: await crypto.subtle.importKey("raw", Buffer.from(old.public_key_raw_b64, "base64"), { name: "ECDSA", namedCurve: "P-256" }, true, ["verify"]) }
  : await crypto.subtle.generateKey({ name: "ECDSA", namedCurve: "P-256" }, true, ["sign", "verify"]);
const raw = new Uint8Array(await crypto.subtle.exportKey("raw", kp.publicKey));
const spki = await crypto.subtle.exportKey("spki", kp.publicKey);
const pkcs8 = await crypto.subtle.exportKey("pkcs8", kp.privateKey);

const ctx = { product: "schedules-excel", host_user_id: "TESTUSER42", machine_name: "PC1", os_user: "drafter" };
ctx.user_hash = sha(`${ctx.host_user_id}|${ctx.product}`);
ctx.machine_hash = sha(`${ctx.machine_name}|${ctx.os_user}`);
const iat = Date.UTC(2026, 11, 17) / 1000;
const payload = { v: 1, kid: "test-1", lid: "lic_test_0001", product: ctx.product, user_hash: ctx.user_hash,
  machine_hash: ctx.machine_hash, plan: "year", iat, exp: iat + 604800 };
const pbytes = new TextEncoder().encode(JSON.stringify(payload));
const sig = new Uint8Array(await crypto.subtle.sign({ name: "ECDSA", hash: "SHA-256" }, kp.privateKey, pbytes)); // P1363
const lease = `${b64u(pbytes)}.${b64u(sig)}`;

const bodies = ["7K3QX9ZM2PDV4TR8HWC", "0123456789ABCDEFGHJ", "ZZZZZZZZZZZZZZZZZZZ"];
const norm = bodies.map((b) => b + check(b));
const fmt = (n) => "BRST-" + n.match(/.{5}/g).join("-");
const valid = [
  { input: fmt(norm[0]), normalised: norm[0] },
  { input: "  brst " + fmt(norm[1]).slice(5).toLowerCase().replace(/0/g, "o").replace(/1/g, "l").replace(/-/g, " ") + " ", normalised: norm[1] },
  { input: norm[2], normalised: norm[2] },
];
const badCheck = norm[0].slice(0, 19) + A[(A.indexOf(norm[0][19]) + 1) % 32];
const invalid = [
  { input: fmt(badCheck), why: "check symbol wrong" },
  { input: fmt(norm[0]).slice(0, -1), why: "19 symbols" },
  { input: "BRST-" + "U".repeat(5) + fmt(norm[0]).slice(10), why: "U is not a Crockford symbol" },
];
const out = {
  check_weights: "2i-1",
  note: "test-1 vectors for the license lease FORMAT (research/specs/license-lease-FORMAT.md). TEST KEY ONLY.",
  kid: "test-1",
  public_key_raw_b64: Buffer.from(raw).toString("base64"),
  public_key_spki_pem: pem("PUBLIC KEY", spki),
  private_key_pkcs8_pem: pem("PRIVATE KEY", pkcs8),
  context: ctx,
  lease, lease_payload: payload,
  accept_at_unix: [iat - 86400, iat, iat + 604799],
  reject_at_unix: [iat - 86401, iat + 604800, iat + 604801],
  valid_keys: valid, invalid_keys: invalid,
};
writeFileSync(FILE, JSON.stringify(out, null, 2) + "\n");
console.log("ok", lease.length, valid.map((v) => v.input));
