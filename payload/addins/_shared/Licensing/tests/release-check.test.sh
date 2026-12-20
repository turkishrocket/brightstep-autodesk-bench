#!/usr/bin/env bash
# Tests for ../release-check.sh. Each case builds its own tree (addins/_shared/{products.json,Licensing/...} and
# addins/schedules-excel/src/Product.cs) in a temp dir, with NO tests/vectors file (the script must not need one).
set -uo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
LIC="$HERE/.."
TEST_KEY="$(python3 -I -c 'import json,sys;print(json.load(open(sys.argv[1]))["public_key_raw_b64"])' "$HERE/vectors/lease-test-1.json")"
PROD_KEY="$(python3 -I -c 'import base64,os;print(base64.b64encode(b"\x04"+os.urandom(64)).decode())')"
TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT
pass=0; fail=0
E=https://brightsteptech.com/api/license
B=https://brightsteptech.com/apps/schedules-to-excel/buy/
GOOD_OPTS="Mode = LicenseMode.Key, Product = \"SchedulesToExcel\", ProductCode = \"schedules-to-excel\", BuyUrl = \"$B\", SigningSalt = \"s\""

# tree <name> <prod key> <options initializer> [extra Product.cs line] [DefaultEndpoint literal]
tree() {
  local t="$TMP/$1"; mkdir -p "$t/addins/_shared/Licensing/src" "$t/addins/schedules-excel/src/bin"
  cp "$LIC/../products.json" "$t/addins/_shared/"
  cp "$LIC/release-check.sh" "$t/addins/_shared/Licensing/"
  cp "$LIC/src/Licensing.cs" "$t/addins/_shared/Licensing/src/"
  python3 -I - "$LIC/src/KeyLicensing.cs" "$t/addins/_shared/Licensing/src/KeyLicensing.cs" "$2" "${5:-$E}" <<'PY'
import sys
s = open(sys.argv[1]).read()
s = s.replace('"REPLACE_WITH_PROD_1_PUBLIC_KEY_BEFORE_RELEASE"', '"%s"' % sys.argv[3])
s = s.replace('DefaultEndpoint = "https://brightsteptech.com/api/license"', 'DefaultEndpoint = "%s"' % sys.argv[4])
open(sys.argv[2], "w").write(s)
PY
  printf 'using Brightstep.Licensing;\nstatic class Product\n{\n    %s\n    public static LicenseOptions Options() => new LicenseOptions { %s };\n    public static ILicenseCheck Check() => LicenseChecks.Create(() => "u", Options(), FileRecordStore.ForProduct("SchedulesToExcel"));\n}\n' "${4:-}" "$3" > "$t/addins/schedules-excel/src/Product.cs"
  printf 'class Old { const string E = "http://127.0.0.1:9/api/license"; }\n' > "$t/addins/schedules-excel/src/bin/Old.cs"  # bin/ is skipped
  echo "$t"
}
# dll <name> <string>...: strings as UTF-16LE user strings, like a .NET #US heap
dll() {
  local f="$TMP/$1.dll"; shift
  python3 -I - "$f" "$@" <<'PY'
import sys
out = bytearray(b"MZ\x90\x00" + b"\x00" * 60)
for s in sys.argv[2:]: out += b"\x01" + s.encode("utf-16-le") + b"\x00\x00"
open(sys.argv[1], "wb").write(out)
PY
  echo "$f"
}
expect() { # expect <exit code> <label> <tree> <args...>; WHY = text the output must contain (the reason)
  local want="$1" label="$2" t="$3"; shift 3
  local out; out="$("$t/addins/_shared/Licensing/release-check.sh" "$@" 2>&1)"; local got=$?
  if [ "$got" = "$want" ] && [[ "$out" == *"${WHY:-}"* ]] && { [ -z "${NOWHY:-}" ] || [[ "$out" != *"$NOWHY"* ]]; }; then pass=$((pass+1)); echo "ok   $label: $(echo "$out" | grep -F -- "${WHY:-}" | head -1)"
  else fail=$((fail+1)); echo "FAIL $label (exit $got, want $want, reason '${WHY:-}'): $out"; fi
  WHY=""; NOWHY=""
}
# src <name> <file content>: the good tree, with Product.cs replaced by the given source (for wiring shapes)
src() { local t; t="$(tree "$1" "$PROD_KEY" "$GOOD_OPTS")"; printf '%s\n' "$2" > "$t/addins/schedules-excel/src/Product.cs"; echo "$t"; }
G() { local t; t="$(tree "$1" "$PROD_KEY" "$GOOD_OPTS")"; echo "$t"; }
GDLL="$(dll gooddll "$PROD_KEY" "$E" "$B" schedules-to-excel SchedulesToExcel Licensed.)"   # what a good build ships
AD=addins/schedules-excel

t=$(G good);  WHY="RELEASE-CHECK PASS"; expect 0 "good source" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(G good2); WHY="RELEASE-CHECK PASS"; expect 0 "good source + two good dlls (one per Revit year)" "$t" "$t/$AD" schedules-to-excel "$GDLL" "$(dll gd2 "$PROD_KEY" "$E" "$B" schedules-to-excel)"
t=$(G u1);    WHY="usage:"; expect 2 "QA B: slug argument missing" "$t" "$t/$AD"
t=$(G u3);    WHY="usage:"; expect 2 "M9: no dll given (a release run needs the shipped dll)" "$t" "$t/$AD" schedules-to-excel
t=$(G u2);    WHY="not found"; expect 2 "dll path missing" "$t" "$t/$AD" schedules-to-excel "$TMP/none.dll"
t=$(G s1);    WHY="is not in products.json"; expect 1 "slug not in products.json (old server code)" "$t" "$t/$AD" schedules-excel "$GDLL"
t=$(G s2);    WHY="is not addins/keynotes"; expect 1 "slug of another add-in for this dir" "$t" "$t/$AD" keynote-manager "$GDLL"
t=$(tree b1 "$PROD_KEY" "${GOOD_OPTS/schedules-to-excel\/buy/keynote-manager/buy}")
              WHY="BuyUrl 'https://brightsteptech.com/apps/keynote-manager/buy/'"; expect 1 "QA B: BuyUrl of another add-in" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree b2 "$PROD_KEY" "${GOOD_OPTS/https:\/\/brightsteptech.com\/apps/http://brightsteptech.com/apps}")
              WHY="BuyUrl 'http://"; expect 1 "BuyUrl http" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree b3 "$PROD_KEY" "${GOOD_OPTS/BuyUrl = \"$B\"/BuyUrl = Site + \"buy\/\"}" 'const string Site = "https://brightsteptech.com/apps/schedules-to-excel/";')
              WHY="BuyUrl = Site"; expect 1 "BuyUrl built from parts" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree c1 "$PROD_KEY" "${GOOD_OPTS/ProductCode = \"schedules-to-excel\"/ProductCode = \"schedules-excel\"}")
              WHY="ProductCode 'schedules-excel'"; expect 1 "ProductCode = old server code" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree c2 "$PROD_KEY" "${GOOD_OPTS/ProductCode = \"schedules-to-excel\"/ProductCode = Pre + \"excel\"}" 'const string Pre = "schedules-to-";')
              WHY="ProductCode = Pre"; expect 1 "ProductCode built from parts" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree c3 "$PROD_KEY" "${GOOD_OPTS/ProductCode = \"schedules-to-excel\", /}")
              WHY="never sets ProductCode"; expect 1 "ProductCode missing" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree e1 "$PROD_KEY" "${GOOD_OPTS/LicenseMode.Key/LicenseMode.Entitlement}")
              WHY="add-in source uses LicenseMode.Entitlement"; expect 1 "QA E: Mode left at Entitlement" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree e2 "$PROD_KEY" "${GOOD_OPTS/Mode = LicenseMode.Key, /}")
              WHY="does not set Mode = LicenseMode.Key"; expect 1 "Mode not set" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree a1 "$PROD_KEY" "$GOOD_OPTS, Endpoint = \"http://127.0.0.1:8787\"")
              WHY='Endpoint = "http://127.0.0.1:8787" is not the single literal'; expect 1 "QA A: loopback Endpoint in source" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(G a2);    WHY="loopback address"; expect 1 "QA A: loopback string in dll" "$t" "$t/$AD" schedules-to-excel "$(dll a2 "$PROD_KEY" "$E" "$B" http://127.0.0.1:8787)"
t=$(tree d1 "$PROD_KEY" "$GOOD_OPTS, Endpoint = Host + \"/api/license\"" 'const string Host = "https://staging.brightsteptech.com";')
              WHY="Endpoint = Host"; expect 1 "QA D: Endpoint built from parts with a staging host" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree d2 "$PROD_KEY" "$GOOD_OPTS, Endpoint = LicenseOptions.DefaultEndpoint")
              WHY="RELEASE-CHECK PASS"; expect 0 "Endpoint = LicenseOptions.DefaultEndpoint is fine" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree d3 "$PROD_KEY" "$GOOD_OPTS" "" "http://brightsteptech.com/api/license")
              WHY="DefaultEndpoint is not"; expect 1 "shared DefaultEndpoint http" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree k1 REPLACE_WITH_PROD_1_PUBLIC_KEY_BEFORE_RELEASE "$GOOD_OPTS"); NOWHY="dll"
              WHY="still the placeholder"; expect 1 "placeholder prod key" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree k2 "$TEST_KEY" "$GOOD_OPTS")
              WHY="Prod1PublicKey is the test-1 key"; expect 1 "QA C: test-1 key under prod-1, no vectors file in the tree" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree k3 "aGVsbG8=" "$GOOD_OPTS")
              WHY="is not a single literal of base64"; expect 1 "prod key not a point" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(G x1);    WHY="x1.dll: holds the prod-1 placeholder"; expect 1 "dll: placeholder"  "$t" "$t/$AD" schedules-to-excel "$(dll x1 REPLACE_WITH_PROD_1_PUBLIC_KEY_BEFORE_RELEASE "$E" "$B")"
t=$(G x2);    WHY="test-1"; expect 1 "dll: test-1 key"   "$t" "$t/$AD" schedules-to-excel "$(dll x2 "$TEST_KEY" "$E" "$B")"
t=$(G x3);    WHY="no prod-1 public key found"; expect 1 "dll: no prod key"  "$t" "$t/$AD" schedules-to-excel "$(dll x3 "$E" "$B")"
t=$(G x4);    WHY="buy URL 'https://brightsteptech.com/apps/keynote-manager/buy/'"; expect 1 "dll: other buy URL" "$t" "$t/$AD" schedules-to-excel "$(dll x4 "$PROD_KEY" "$E" https://brightsteptech.com/apps/keynote-manager/buy/)"
t=$(G x5);    WHY="staging.brightsteptech.com"; expect 1 "dll: /api/license on a staging host" "$t" "$t/$AD" schedules-to-excel "$(dll x5 "$PROD_KEY" https://staging.brightsteptech.com/api/license "$B")"
t=$(G x6);    WHY="license endpoint string '/api/license'"; expect 1 "dll: bare /api/license path (endpoint built from parts)" "$t" "$t/$AD" schedules-to-excel "$(dll x6 "$PROD_KEY" "$E" /api/license "$B")"
# ---- QA r3 probes (qa/probe-r3/rc-probes.sh P1-P7) and the r3 rules
t=$(G p1); WHY="does not hold the product code 'schedules-to-excel'"
           expect 1 "QA P1 (M9): dll built from stale source (old code, no buy URL)" "$t" "$t/$AD" schedules-to-excel "$(dll p1 "$E" "$PROD_KEY" schedules-excel SchedulesToExcel)"
t=$(G p1b); WHY="holds 'schedules-excel', a code of another product or an old short code"
           expect 1 "M9: dll holds the old short code next to the new one" "$t" "$t/$AD" schedules-to-excel "$(dll p1b "$E" "$PROD_KEY" "$B" schedules-to-excel schedules-excel)"
t=$(G p1c); WHY="holds 'keynote-manager'"
           expect 1 "M9: dll holds another product's code" "$t" "$t/$AD" schedules-to-excel "$(dll p1c "$E" "$PROD_KEY" "$B" schedules-to-excel keynote-manager)"
t=$(G p1d); WHY="does not hold the buy URL"
           expect 1 "M9: dll without the buy URL" "$t" "$t/$AD" schedules-to-excel "$(dll p1d "$E" "$PROD_KEY" schedules-to-excel)"
t=$(G p1e); WHY="does not hold the prod-1 key of the source"
           expect 1 "M9: dll with another prod key than the source" "$t" "$t/$AD" schedules-to-excel "$(dll p1e "$E" "$(python3 -I -c 'import base64,os;print(base64.b64encode(b"\x04"+os.urandom(64)).decode())')" "$B" schedules-to-excel)"
t=$(G p1f); WHY="does not hold the product code"
           expect 1 "M9: second dll (other Revit year) stale" "$t" "$t/$AD" schedules-to-excel "$GDLL" "$(dll p1f "$E" "$PROD_KEY" "$B")"
t=$(tree p2 "$PROD_KEY" "Product = \"SchedulesToExcel\", ProductCode = \"schedules-to-excel\", BuyUrl = \"$B\"" 'static readonly LicenseOptions Unused = new LicenseOptions { Mode = LicenseMode.Key };')
WHY="a LicenseOptions initializer does not set Mode = LicenseMode.Key"
           expect 1 "QA P2 (m-i): Mode = Key only on an unused options object" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree p2b "$PROD_KEY" "$GOOD_OPTS" 'static LicenseOptions Other() { LicenseOptions o = new() { Product = "X" }; return o; }')
WHY="a LicenseOptions initializer does not set Mode"; expect 1 "m-i: target-typed new() options without Mode" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree p2c "$PROD_KEY" "$GOOD_OPTS" 'static LicenseOptions Other() => new LicenseOptions();')
WHY="created without an initializer"; expect 1 "m-i: new LicenseOptions() without initializer" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree p3 "$PROD_KEY" "$GOOD_OPTS" 'static void M() { HttpKeyClient c = new("https://license-staging.example.workers.dev"); }')
WHY="builds HttpKeyClient with its own endpoint"; expect 1 "QA P3 (m-i): target-typed HttpKeyClient c = new(staging)" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree p3b "$PROD_KEY" "$GOOD_OPTS" 'static readonly string Staging = "https://license-staging.example.workers.dev"; static IKeyClient C() => Make(Staging);')
WHY="in licensing wiring"; expect 1 "m-i: other URL literal anywhere in a licensing wiring file" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree p4 "$PROD_KEY" "Mode = LicenseMode.Key, Product = \"SchedulesToExcel\", ProductCode = Product.Code, BuyUrl = Product.BuyUrl" "public const string Code = \"schedules-to-excel\"; public const string BuyUrl = \"$B\"; public const string SupportUrl = \"https://brightsteptech.com/apps/schedules-to-excel/support/\";")
WHY="RELEASE-CHECK PASS"; expect 0 "QA P4 (m-n): house pattern ProductCode = Product.Code, BuyUrl = Product.BuyUrl" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree p4b "$PROD_KEY" "Mode = LicenseMode.Key, Product = \"SchedulesToExcel\", ProductCode = Product.Code, BuyUrl = Product.BuyUrl" "public const string Code = \"schedules-excel\"; public const string BuyUrl = \"$B\";")
WHY="ProductCode 'schedules-excel' is not 'schedules-to-excel'"; expect 1 "m-n: Product.Code resolves to the old code" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree p4c "$PROD_KEY" "Mode = LicenseMode.Key, Product = \"SchedulesToExcel\", ProductCode = Product.Code, BuyUrl = Product.BuyUrl" "public static string Code = \"schedules-to-excel\"; public const string BuyUrl = \"$B\";")
WHY="does not resolve to exactly one constant string literal"; expect 1 "m-n: Product.Code is a mutable field" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree p5 "$PROD_KEY" "$GOOD_OPTS" 'static void M(LicenseOptions o) { typeof(LicenseOptions).GetField("End" + "point").SetValue(o, "x"); }')
WHY="reflection on a licensing type"; expect 1 "QA P5 (m-i): reflection sets Endpoint" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(G p6); printf 'class Links { const string U = "https://www.autodesk.com/buying"; }\n' > "$t/$AD/src/Links.cs"
WHY="RELEASE-CHECK PASS"; expect 0 "QA P6 (m-n): unrelated /buy URL outside licensing wiring" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(G p6b); WHY="RELEASE-CHECK PASS"; expect 0 "m-n: dll with an unrelated /buy URL" "$t" "$t/$AD" schedules-to-excel "$(dll p6b "$E" "$PROD_KEY" "$B" schedules-to-excel https://www.autodesk.com/buying)"
t=$(tree p6c "$PROD_KEY" "$GOOD_OPTS" 'const string U = "https://www.autodesk.com/buying";')
WHY="in licensing wiring"; expect 1 "m-i: the same URL inside a licensing wiring file" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree p7 "$PROD_KEY" "$GOOD_OPTS" 'static void M(LicenseOptions o) { o.Mode = (LicenseMode)0; }')
WHY="cast to LicenseMode"; expect 1 "QA P7 (m-i): o.Mode = (LicenseMode)0 after the initializer" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree p7b "$PROD_KEY" "$GOOD_OPTS" 'static void M(LicenseOptions o) { o.Mode = 0; }')
WHY="Mode set to 0/default"; expect 1 "m-i: o.Mode = 0" "$t" "$t/$AD" schedules-to-excel "$GDLL"

# ---- QA r4 (qa/probe-r4/rc-probes2.sh R4-R6) and the r4 rules
OPTS_B="ProductCode = \"schedules-to-excel\", BuyUrl = \"$B\", Product = \"SchedulesToExcel\", SigningSalt = \"s\""
t=$(src r4 "using Brightstep.Licensing;
static class Product { static ILicenseCheck C() => new EntitlementLicenseCheck(() => \"u\", new AutodeskEntitlementClient(), FileRecordStore.ForProduct(\"S\"), new SystemClock(),
  new LicenseOptions { Mode = LicenseMode.Key, $OPTS_B }); }")
WHY="names EntitlementLicenseCheck"; expect 1 "QA R4 (M10): Key options passed to new EntitlementLicenseCheck" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(src r5 "using B = Brightstep.Licensing;
static class Product { static B.ILicenseCheck C() => B.LicenseChecks.Create(() => \"u\", new B.LicenseOptions { Mode = B.LicenseMode.Key, $OPTS_B }, B.FileRecordStore.ForProduct(\"S\")); }")
WHY="RELEASE-CHECK PASS"; expect 0 "QA R5 (m-q): correct wiring through 'using B = Brightstep.Licensing'" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(src r6 "using Brightstep.Licensing;
static class Product {
  static readonly LicenseOptions KeyOptions = new LicenseOptions { Mode = LicenseMode.Key, $OPTS_B };
  static ILicenseCheck C() => LicenseChecks.Create(() => \"u\", new Brightstep.Licensing.LicenseOptions { $OPTS_B }, FileRecordStore.ForProduct(\"S\")); }")
WHY="a LicenseOptions initializer does not set Mode = LicenseMode.Key"; expect 1 "QA R6 (M10): real check on qualified new Brightstep.Licensing.LicenseOptions without Mode, unused Key options" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(src r6b "static class Product { static object C() => new global::Brightstep.Licensing.EntitlementLicenseCheck(null, null, null, null, new global::Brightstep.Licensing.LicenseOptions { Mode = global::Brightstep.Licensing.LicenseMode.Key, $OPTS_B }); static object D() => Brightstep.Licensing.LicenseChecks.Create(null, null, null); }")
WHY="names EntitlementLicenseCheck"; expect 1 "M10: global::-qualified EntitlementLicenseCheck" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(src r6c "using E = Brightstep.Licensing.EntitlementLicenseCheck;
using Brightstep.Licensing;
static class Product { static object C() => new E(null, null, null, null, new LicenseOptions { Mode = LicenseMode.Key, $OPTS_B }); static object D() => LicenseChecks.Create(null, null, null); }")
WHY="names EntitlementLicenseCheck"; expect 1 "M10: type alias 'using E = ...EntitlementLicenseCheck'" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree r6d "$PROD_KEY" "$GOOD_OPTS" 'static string N() => nameof(AutodeskEntitlementClient);')
WHY="names AutodeskEntitlementClient"; expect 1 "M10: nameof(AutodeskEntitlementClient)" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree r6e "$PROD_KEY" "$GOOD_OPTS" 'static System.Type T() => System.Type.GetType("Brightstep.Licensing.EntitlementLicenseCheck");')
WHY="names EntitlementLicenseCheck"; expect 1 "M10: type name in a string" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(src r6f "using Brightstep.Licensing;
static class Product { static LicenseOptions O() => new LicenseOptions { Mode = LicenseMode.Key, $OPTS_B }; }")
WHY="never builds the check with LicenseChecks.Create"; expect 1 "M10: no LicenseChecks.Create" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree r6g "$PROD_KEY" "$GOOD_OPTS" 'static object K() => new KeyLicenseCheck(null, null, null, null, Options());')
WHY="builds KeyLicenseCheck directly"; expect 1 "M10: new KeyLicenseCheck directly" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree mp "$PROD_KEY" "Mode = LicenseMode.Key, Product = \"SchedulesToExcel\", ProductCode = Product.Code, BuyUrl = Product.BuyUrl" "public static string Code => \"schedules-to-excel\"; public static string BuyUrl => \"$B\";")
WHY="RELEASE-CHECK PASS"; expect 0 "m-p: expression-bodied Code => and BuyUrl => literals" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(tree mp2 "$PROD_KEY" "Mode = LicenseMode.Key, Product = \"SchedulesToExcel\", ProductCode = \"schedules-to-excel\", BuyUrl = Product.BuyUrl" "public static string StoreUrl = \"\"; public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? \"$B\" : StoreUrl;")
WHY="BuyUrl = Product.BuyUrl does not resolve to exactly one constant string literal"; expect 1 "m-p: today's BuyUrl => expression (not a literal), right reason" "$t" "$t/$AD" schedules-to-excel "$GDLL"
t=$(G mt);  WHY="NOTE: skipped SchedulesToExcel.Core.dll"; expect 0 "m-t: *.Core.dll argument skipped with a note" "$t" "$t/$AD" schedules-to-excel "$GDLL" "$(dll SchedulesToExcel.Core "$E")"
t=$(G mt2); WHY="no host DLL given"; expect 2 "m-t: only a *.Core.dll given" "$t" "$t/$AD" schedules-to-excel "$(dll Only.Core "$E")"

for real in "$LIC"/src/bin/Release/*/Brightstep.Licensing.dll; do
  [ -f "$real" ] || continue
  t=$(G "r$RANDOM"); WHY="RELEASE-CHECK FAIL"; expect 1 "real built library dll today ($(basename "$(dirname "$real")"))" "$t" "$t/$AD" schedules-to-excel "$real"
done
expect 1 "the repo itself today (placeholder; schedules-excel not wired)" "$(cd "$LIC/../../.." && pwd)" "$LIC/../../schedules-excel" schedules-to-excel "$GDLL"

echo "release-check tests: $pass passed, $fail failed"
[ "$fail" = 0 ]
