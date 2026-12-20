#!/usr/bin/env bash
# QA r4 release-check probes on COPIES of real add-in sources (never the live tree).
set -uo pipefail
A=/Users/eralpb/plugins/companies/autodesk/addins
T=/tmp/ks-qa4/trees; rm -rf "$T"; mkdir -p "$T"
PROD_KEY="$(python3 -I -c 'import base64,os;print(base64.b64encode(b"\x04"+os.urandom(64)).decode())')"
E=https://brightsteptech.com/api/license
mk() { # mk <probe> <addin>: copy tree
  local t="$T/$1"; mkdir -p "$t/addins/_shared/Licensing/src"
  cp "$A/_shared/products.json" "$t/addins/_shared/"; cp "$A/_shared/Licensing/release-check.sh" "$t/addins/_shared/Licensing/"
  cp "$A/_shared/Licensing/src/Licensing.cs" "$t/addins/_shared/Licensing/src/"
  sed "s|\"REPLACE_WITH_PROD_1_PUBLIC_KEY_BEFORE_RELEASE\"|\"$PROD_KEY\"|" "$A/_shared/Licensing/src/KeyLicensing.cs" > "$t/addins/_shared/Licensing/src/KeyLicensing.cs"
  rsync -a --exclude bin --exclude obj --exclude dist --exclude qa "$A/$2/" "$t/addins/$2/"
  echo "$t"
}
dll() { python3 -I - "$@" <<'PY'
import sys
out = bytearray(b"MZ\x90\x00" + b"\x00" * 60)
for s in sys.argv[2:]: out += b"\x01" + s.encode("utf-16-le") + b"\x00\x00"
open(sys.argv[1], "wb").write(out)
PY
}
run() { echo "== $1"; shift; bash "$@" 2>&1; echo "exit $?"; }
py() { python3 -I -c "$1" "${@:2}"; }

# R1 schedules-excel: Key fields added to today's SharedLicense initializer, still new EntitlementLicenseCheck(...)
t=$(mk R1 schedules-excel); f=$t/addins/schedules-excel/src/SchedulesToExcel.Revit/SharedLicense.cs
B=https://brightsteptech.com/apps/schedules-to-excel/buy/
py 'import sys;p=sys.argv[1];s=open(p).read();s=s.replace("new B.LicenseOptions { AppId = AppId,","new B.LicenseOptions { Mode = B.LicenseMode.Key, ProductCode = \"schedules-to-excel\", BuyUrl = \"'$B'\", AppId = AppId,");open(p,"w").write(s)' "$f"
grep -n "LicenseOptions\|EntitlementLicenseCheck" "$f"
dll $T/R1.dll "$PROD_KEY" "$E" "$B" schedules-to-excel SchedulesToExcel
run "R1 schedules-excel: Mode=Key in options but still EntitlementLicenseCheck (never Key at run time)" "$t/addins/_shared/Licensing/release-check.sh" "$t/addins/schedules-excel" schedules-to-excel $T/R1.dll

# R2 delete-level wired per README: LicenseChecks.Create, Product.Code const, Product.BuyUrl as '=>' literal (README allows =>)
t=$(mk R2 delete-level); B=https://brightsteptech.com/apps/delete-level-safely/buy/
p=$t/addins/delete-level/src/DeleteLevel.Core/Product.cs; app=$t/addins/delete-level/src/DeleteLevel.Revit/App.cs
py 'import sys;p=sys.argv[1];s=open(p).read();s=s.replace("public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;","public const string Code = \"delete-level-safely\";\n        public static string BuyUrl => \"'$B'\";");open(p,"w").write(s)' "$p"
py 'import sys,re;p=sys.argv[1];s=open(p).read()
s=re.sub(r"_license \?\?= new EntitlementLicenseCheck\(.*?new LicenseOptions\s*\{", "_license ??= LicenseChecks.Create(() => RevitApp.IsLoggedIn ? app.LoginUserId : null, new LicenseOptions\n                {\n                    Mode = LicenseMode.Key, ProductCode = Product.Code, BuyUrl = Product.BuyUrl,", s, flags=re.S)
s=s.replace("SigningSalt = \"dls-2026-12\",\n                });","SigningSalt = \"dls-2026-12\",\n                }, FileRecordStore.ForProduct(\"DeleteLevelSafely\"));")
open(p,"w").write(s)' "$app"
grep -n "BuyUrl\|Code =" "$p"; sed -n '/_license ??=/,/});/p' "$app"
dll $T/R2.dll "$PROD_KEY" "$E" "$B" delete-level-safely
run "R2 delete-level wired per README with Product.BuyUrl => literal" "$t/addins/_shared/Licensing/release-check.sh" "$t/addins/delete-level" delete-level-safely $T/R2.dll
# R2b same, Product.BuyUrl as const (control)
py 'import sys;p=sys.argv[1];s=open(p).read();s=s.replace("public static string BuyUrl => ","public const string BuyUrl = ");open(p,"w").write(s)' "$p"
run "R2b same, Product.BuyUrl as const (control)" "$t/addins/_shared/Licensing/release-check.sh" "$t/addins/delete-level" delete-level-safely $T/R2.dll

# R3 room-data-sheets wired with literals in options, today's Product.BuyUrl (store fallback, for the Marketplace link) left as is
t=$(mk R3 room-data-sheets); B=https://brightsteptech.com/apps/room-data-sheets/buy/
app=$t/addins/room-data-sheets/src/RoomDataSheets.Revit/App.cs
sed -n 95,102p "$app"
py 'import sys;p=sys.argv[1];s=open(p).read();s=s.replace("new LicenseOptions { AppId = Product.MarketplaceAppId,","new LicenseOptions { Mode = LicenseMode.Key, ProductCode = \"room-data-sheets\", BuyUrl = \"'$B'\", AppId = Product.MarketplaceAppId,");open(p,"w").write(s)' "$app"
sed -n 95,102p "$app"
dll $T/R3.dll "$PROD_KEY" "$E" "$B" room-data-sheets
run "R3 room-data-sheets: literals in options, Product.BuyUrl (Marketplace fallback) untouched" "$t/addins/_shared/Licensing/release-check.sh" "$t/addins/room-data-sheets" room-data-sheets $T/R3.dll
