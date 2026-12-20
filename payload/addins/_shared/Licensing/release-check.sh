#!/usr/bin/env bash
# Release gate for Key-mode licensing (license-key-SPEC.md s.5; strict since QA r2 M8).
#   release-check.sh <add-in dir: addins/<addin>> <product code = site slug> <built host dll> [more dlls ...]
# (strict since QA r3 M9/m-i/m-n: a release run needs the DLLs that ship; at least one is required)
# Reads ../products.json (the one source of product codes) and src/*.cs of this Licensing folder (Prod1PublicKey,
# DefaultEndpoint). Fails (exit 1) unless ALL hold:
#   - the slug is a code in products.json and the add-in dir is addins/<that entry's addin>
#   - add-in source: EVERY LicenseOptions creation has an initializer with Mode = LicenseMode.Key; no other LicenseMode
#     value, cast, 0 or default; ProductCode = "<slug>" and BuyUrl = "<entry buy_url>", each a literal or a const /
#     static readonly / => / { get; } = constant that resolves to exactly one literal; any Endpoint assignment is the
#     literal https://brightsteptech.com/api/license or LicenseOptions.DefaultEndpoint; HttpKeyClient never built with
#     an argument (any form, also target-typed new(...)); no reflection on the licensing types; in licensing wiring
#     files (any file naming LicenseOptions, KeyLicenseCheck, HttpKeyClient, IKeyClient or LicenseChecks) no URL
#     literal other than the endpoint and https://brightsteptech.com/apps/<slug>/...
#   - each dll: holds "<slug>" and the exact buy_url as strings, no other products.json code or old add-in folder code
#   - (r4) the add-in source never names EntitlementLicenseCheck / AutodeskEntitlementClient (aliases and qualified
#     names resolved first) and builds the check with LicenseChecks.Create; `Name => "literal"` members count as
#     constants; *.Core.dll arguments are skipped with a note (host DLLs only)
#   - shared source: DefaultEndpoint is that single literal; Prod1PublicKey is a 65-byte 04||X||Y point, not the
#     placeholder, not the test-1 key (fingerprint embedded below: no file needed)
#   - every string (source literals and dll strings): nothing with /api/license other than the endpoint, no loopback
#     host, no other brightsteptech.com host, no http:// brightsteptech URL, no /buy URL other than the entry's,
#     no test-1 key in any encoding, no placeholder; each dll must hold a prod-1 point
# Exit 2 = usage. Source dirs skip bin/ obj/ tests/ test/ qa/ node_modules/.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
if [ $# -lt 3 ] || [ -z "${2:-}" ]; then
  echo "usage: release-check.sh <add-in dir> <product code (site slug, see addins/_shared/products.json)> <built host dll> [more dlls ...]" >&2; exit 2
fi
[ -d "$1" ] || { echo "release-check: add-in dir $1 not found" >&2; exit 2; }
for f in "${@:3}"; do [ -f "$f" ] || { echo "release-check: dll $f not found" >&2; exit 2; }; done
exec python3 -I - "$HERE" "$@" <<'PY'
import base64, hashlib, json, os, re, sys
here, addin_dir, slug, dlls = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4:]
# Host DLLs only (the assembly that imports Licensing.props). *.Core.dll is host-free and holds no licensing.
for d in [d for d in dlls if os.path.basename(d).lower().endswith(".core.dll")]:
    print(f"NOTE: skipped {os.path.basename(d)}: not a host DLL (pass the Revit/AutoCAD/Inventor layer DLL only)")
dlls = [d for d in dlls if not os.path.basename(d).lower().endswith(".core.dll")]
if not dlls:
    print("usage: release-check.sh <add-in dir> <code> <built host dll> [more host dlls ...]: no host DLL given", file=sys.stderr); sys.exit(2)
ENDPOINT = "https://brightsteptech.com/api/license"
# test-1 public key (tests/vectors/lease-test-1.json): SHA-256 of the 65 raw bytes, and its X coordinate.
TEST1_SHA256 = "04134c4bf78d2187910a2994ead1bf6d971e49be91f1aed088de982a579ca553"
TEST1_X_HEX = "44734612d53e5e49e334b560c10070cc7bf57340e9e5ff58d5f51631a51d6a45"
fails = []
def fail(m): fails.append(m)

# ---- products.json
pj = os.path.join(here, "..", "products.json")
try: products = json.load(open(pj))["products"]
except Exception as e: print(f"RELEASE-CHECK FAIL: cannot read {pj}: {e}"); sys.exit(1)
entry = next((p for p in products if p.get("code") == slug), None)
if entry is None:
    print(f"RELEASE-CHECK FAIL: product code {slug!r} is not in products.json"); sys.exit(1)
real = os.path.realpath(addin_dir).replace(os.sep, "/")
m = re.search(r"/addins/([^/]+)(/|$)", real + "/")
if not m or m.group(1) != entry["addin"]:
    fail(f"add-in dir {addin_dir} is not addins/{entry['addin']} (the add-in products.json names for {slug})")
if entry.get("buy_url") != f"https://brightsteptech.com/apps/{slug}/buy/":
    fail(f"products.json buy_url for {slug} is {entry.get('buy_url')!r}")

# ---- source
SKIP = {"bin", "obj", "tests", "test", "qa", "node_modules"}
def read_cs(root):
    out = []
    for r, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in SKIP]
        out += [open(os.path.join(r, f), encoding="utf-8", errors="replace").read() for f in files if f.endswith(".cs")]
    return out
def strip_comments(t):
    """Drops // and /* */ comments, keeping string and char literals intact."""
    out, i, n = [], 0, len(t)
    while i < n:
        c = t[i]
        if t.startswith("//", i):
            j = t.find("\n", i); i = n if j < 0 else j
        elif t.startswith("/*", i):
            j = t.find("*/", i + 2); i = n if j < 0 else j + 2
        elif c == '"' or t.startswith('@"', i) or t.startswith('$"', i) or t.startswith('$@"', i) or t.startswith('@$"', i):
            pre = 0 if c == '"' else (1 if t[i + 1] == '"' else 2)
            verbatim = "@" in t[i:i + pre]
            j = i + pre + 1
            while j < n:
                if verbatim and t[j] == '"' and t.startswith('""', j): j += 2; continue
                if not verbatim and t[j] == "\\": j += 2; continue
                if t[j] == '"' or (not verbatim and t[j] == "\n"): break
                j += 1
            out.append(t[i:j + 1]); i = j + 1
        elif c == "'":
            j = i + 1
            while j < n and t[j] != "'" and t[j] != "\n": j += 2 if t[j] == "\\" else 1
            out.append(t[i:j + 1]); i = j + 1
        else:
            out.append(c); i += 1
    return "".join(out)
LIT = r'"(?:[^"\\\n]|\\.)*"'
def literals(t): return [x[1:-1] for x in re.findall(r'(?<![@$])' + LIT, t)]
def assigns(t, name):  # right-hand sides of `name = ...` up to , ; } or newline outside string literals
    return [x.strip() for x in re.findall(r'\b' + name + r'\s*=(?![=>])\s*((?:' + LIT + r'|[^,;}\n"])+)', t)]
def single_literal(rhs):
    return rhs[1:-1] if re.fullmatch(LIT, rhs) else None

BANNED = ("EntitlementLicenseCheck", "AutodeskEntitlementClient")
alias_targets = []
def normalise(t):
    """Resolve `using X = ...` aliases and drop Brightstep.Licensing./global:: qualifiers, so every rule below sees
    plain type names (QA r4 m-q, R5, R6)."""
    aliases = re.findall(r"\busing\s+(\w+)\s*=\s*(?:global::)?([\w.]+)\s*;", t)
    t = re.sub(r"\busing\s+\w+\s*=\s*(?:global::)?[\w.]+\s*;", "", t)
    t = re.sub(r"\bglobal::", "", t)
    t = re.sub(r"\bBrightstep\s*\.\s*Licensing\s*\.\s*(?=[A-Za-z_])", "", t)
    for alias, target in aliases:
        alias_targets.append(target)
        if target == "Brightstep.Licensing":
            t = re.sub(r"\b" + alias + r"\s*\.\s*(?=[A-Za-z_])", "", t)
        elif target.startswith("Brightstep.Licensing."):
            t = re.sub(r"\b" + alias + r"\b", target.split(".")[-1], t)
    return t

addin_src = [normalise(strip_comments(t)) for t in read_cs(addin_dir)]
shared_src = [strip_comments(t) for t in read_cs(os.path.join(here, "src"))]
A, S = "\n".join(addin_src), "\n".join(shared_src)
strings = literals(A) + literals(S)

LIT_RX = re.compile(LIT)
def block_end(t, i):  # index of the "}" matching the "{" at t[i], skipping string literals
    depth, j, n = 0, i, len(t)
    while j < n:
        m = LIT_RX.match(t, j) if t[j] == '"' else None
        if m: j = m.end(); continue
        if t[j] == "{": depth += 1
        elif t[j] == "}":
            depth -= 1
            if depth == 0: return j
        j += 1
    return n

# M10: Key mode runs only through LicenseChecks.Create; the Entitlement types must not appear in any form.
for n in BANNED:
    if re.search(r"\b" + n + r"\b", A) or any(x.split(".")[-1] == n for x in alias_targets):
        fail(f"add-in source names {n} (qualified, aliased, nameof, typeof or in a string): Key mode must be built with LicenseChecks.Create")
if not re.search(r"\bLicenseChecks\s*\.\s*Create\s*\(", A): fail("add-in source never builds the check with LicenseChecks.Create")
if re.search(r"new\s+KeyLicenseCheck\s*\(|\bKeyLicenseCheck\s+\w+\s*=\s*new\s*\(", A):
    fail("add-in source builds KeyLicenseCheck directly: use LicenseChecks.Create")

# Mode: every LicenseOptions creation must carry Mode = LicenseMode.Key in its own initializer.
CREATE = re.compile(r"new\s+LicenseOptions\s*(?:\(\s*\))?\s*(\{|;|\)|,)|\bLicenseOptions\s+\w+\s*=\s*new\s*\(\s*\)\s*(\{|;)")
creations = 0
for m in CREATE.finditer(A):
    creations += 1
    brace = m.group(1) or m.group(2)
    if brace != "{": fail("a LicenseOptions is created without an initializer setting Mode = LicenseMode.Key"); continue
    i = m.end() - 1
    body = A[i:block_end(A, i) + 1]
    if not re.search(r"\bMode\s*=\s*LicenseMode\.Key\b", body):
        fail("a LicenseOptions initializer does not set Mode = LicenseMode.Key: " + re.sub(r"\s+", " ", body)[:120])
if creations == 0: fail("add-in source never creates LicenseOptions")
for rhs in assigns(A, "Mode"):
    if "LicenseMode" in rhs and rhs != "LicenseMode.Key": fail(f"Mode = {rhs}: only LicenseMode.Key is allowed")
if re.search(r"\(\s*LicenseMode\s*\)", A): fail("a cast to LicenseMode in the add-in source")
if re.search(r"\.Mode\s*=\s*(0|default)\b", A): fail("Mode set to 0/default (= Entitlement) in the add-in source")
if re.search(r"LicenseMode\.Entitlement\b", A): fail("add-in source uses LicenseMode.Entitlement")

def resolve(rhs):
    """A literal, or a name that resolves to exactly one constant-like string literal in the add-in source."""
    v = single_literal(rhs)
    if v is not None: return v, None
    if not re.fullmatch(r"[A-Za-z_]\w*(\.[A-Za-z_]\w*)*", rhs): return None, f"{rhs} is not a single string literal or constant"
    name = rhs.split(".")[-1]
    defs = re.findall(r"\b(?:const\s+string|static\s+readonly\s+string)\s+" + name + r"\s*=\s*(" + LIT + r")\s*;", A)
    defs += re.findall(r"\bstring\s+" + name + r"\s*=>\s*(" + LIT + r")\s*;", A)
    defs += re.findall(r"\bstring\s+" + name + r"\s*\{\s*get;\s*\}\s*=\s*(" + LIT + r")\s*;", A)
    others = re.findall(r"\bstring\s+" + name + r"\s*(?:=>|=|\{)", A)
    if len(defs) != 1 or len(others) != 1:
        return None, f"{rhs} does not resolve to exactly one constant string literal"
    return defs[0][1:-1], None

pcs = assigns(A, "ProductCode")
if not pcs: fail("add-in source never sets ProductCode")
for rhs in pcs:
    v, why = resolve(rhs)
    if v is None: fail(f"ProductCode = {why}")
    elif v != slug: fail(f"ProductCode {v!r} is not {slug!r}")
bus = assigns(A, "BuyUrl")
if not bus: fail("add-in source never sets BuyUrl")
for rhs in bus:
    v, why = resolve(rhs)
    if v is None: fail(f"BuyUrl = {why}")
    elif v != entry["buy_url"]: fail(f"BuyUrl {v!r} is not {entry['buy_url']!r}")
for rhs in assigns(A, "Endpoint"):
    if rhs not in (f'"{ENDPOINT}"', "LicenseOptions.DefaultEndpoint"):
        fail(f"Endpoint = {rhs} is not the single literal {ENDPOINT}")
if re.search(r"new\s+HttpKeyClient\s*\(\s*[^)\s]", A) or re.search(r"\bHttpKeyClient\s+\w+\s*=\s*new\s*\(\s*[^)\s]", A):
    fail("add-in source builds HttpKeyClient with its own endpoint")
if re.search(r"typeof\s*\(\s*(LicenseOptions|KeyLicenseCheck|HttpKeyClient|LeaseVerifier|LicenseChecks)\s*\)", A):
    fail("reflection on a licensing type in the add-in source")
OWN = f"https://brightsteptech.com/apps/{slug}/"
for t in addin_src:
    if not re.search(r"\b(LicenseOptions|KeyLicenseCheck|HttpKeyClient|IKeyClient|LicenseChecks)\b", t): continue
    for lit in literals(t):
        for u in re.findall(r"(?i)\b[a-z][a-z0-9+.-]*://[^\s\"]*", lit):
            if u != ENDPOINT and not u.startswith(OWN):
                fail(f"URL {u!r} in licensing wiring (only {ENDPOINT} and {OWN}... are allowed there)")
kpath = os.path.join(here, "src", "KeyLicensing.cs")
K = strip_comments(open(kpath, encoding="utf-8").read()) if os.path.exists(kpath) else ""
if not K: fail("src/KeyLicensing.cs not found next to release-check.sh")
des = [x.strip() for x in assigns(K, "DefaultEndpoint")]
if des != [f'"{ENDPOINT}"']: fail(f"LicenseOptions.DefaultEndpoint is not the single literal {ENDPOINT} (found {des})")

def point(s):
    try: raw = base64.b64decode(s, validate=True)
    except Exception: return None
    return raw if len(raw) == 65 and raw[0] == 4 else None
def is_test1(raw): return hashlib.sha256(raw).hexdigest() == TEST1_SHA256
pks = assigns(K, "Prod1PublicKey")
prod_key_src = None
if len(pks) != 1: fail(f"expected one Prod1PublicKey constant in the shared source, found {len(pks)}")
for rhs in pks:
    v = single_literal(rhs.strip())
    raw = point(v) if v is not None else None
    if v is not None and v.startswith("REPLACE_WITH_PROD_1"): fail("prod-1 public key is still the placeholder (LeaseVerifier.Prod1PublicKey)")
    elif raw is None: fail("Prod1PublicKey is not a single literal of base64 65-byte 04||X||Y")
    elif is_test1(raw): fail("Prod1PublicKey is the test-1 key")
    else: prod_key_src = v

# ---- dll strings
dll_bytes = {}
for d in dlls:
    b = open(d, "rb").read(); dll_bytes[d] = b
    ds = [m.group(0).decode("utf-16-le") for m in re.finditer(rb"(?:[\x20-\x7e]\x00){4,}", b)]
    ds += [m.group(0).decode("ascii") for m in re.finditer(rb"[\x20-\x7e]{4,}", b)]
    if not any(point(s) and not is_test1(point(s)) for s in ds): fail(f"{os.path.basename(d)}: no prod-1 public key found")
    if bytes.fromhex(TEST1_X_HEX) in b: fail(f"{os.path.basename(d)}: holds the test-1 key bytes")
    if any(x.startswith("REPLACE_WITH_PROD_1") for x in ds): fail(f"{os.path.basename(d)}: holds the prod-1 placeholder")
    dset = set(ds)
    name = os.path.basename(d)
    if slug not in dset: fail(f"{name}: does not hold the product code {slug!r} (built from other source?)")
    if prod_key_src and prod_key_src not in dset: fail(f"{name}: does not hold the prod-1 key of the source (stale build?)")
    if entry["buy_url"] not in dset: fail(f"{name}: does not hold the buy URL {entry['buy_url']!r}")
    for p in products:
        for other in {p["code"], p.get("addin", "")} - {slug, ""}:
            if other in dset: fail(f"{name}: holds {other!r}, a code of another product or an old short code")
    strings += ds

# ---- every string
LOOP = re.compile(r"(?i)(localhost|127\.\d+\.\d+\.\d+|\[::1\]|0\.0\.0\.0)")
for s in set(strings):
    if "/api/license" in s and s.rstrip("/") != ENDPOINT: fail(f"license endpoint string {s!r} is not {ENDPOINT}")
    if LOOP.search(s) and re.search(r"(?i)https?://|:\d{2,5}\b", s): fail(f"loopback address in a release build: {s!r}")
    for host in re.findall(r"(?i)https?://([^/\s\"':]+)", s):
        h = host.lower()
        if h.endswith(".brightsteptech.com"): fail(f"other brightsteptech.com host {host!r} in {s!r}")
    if re.search(r"(?i)http://([^/\s]*\.)?brightsteptech\.com", s): fail(f"http (not https) brightsteptech URL: {s!r}")
    if re.match(r"(?i)https?://([^/]*\.)?brightsteptech\.com/", s) and re.search(r"/buy(/|$)", s) and s != entry["buy_url"]:
        fail(f"buy URL {s!r} is not {entry['buy_url']!r}")
    raw = point(s)
    if raw is not None and is_test1(raw): fail("the test-1 public key is in this build")
    if TEST1_X_HEX in s.lower(): fail("the test-1 key (hex X) is in this build")

for f in dict.fromkeys(fails): print("RELEASE-CHECK FAIL:", f)
if fails: sys.exit(1)
print(f"RELEASE-CHECK PASS: {slug} ({entry['addin']}), endpoint {ENDPOINT}, buy {entry['buy_url']}, {len(dlls)} dll(s)")
PY
