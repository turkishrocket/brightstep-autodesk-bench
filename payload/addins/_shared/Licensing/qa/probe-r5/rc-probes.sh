#!/usr/bin/env bash
# QA r5 release-check probes on COPIES of real add-in sources in /tmp/ks-qa5 (never the live tree).
set -uo pipefail
A=/Users/eralpb/plugins/companies/autodesk/addins
T=/tmp/ks-qa5/trees; mkdir -p "$T"
PROD_KEY="$(python3 -I -c 'import base64,os;print(base64.b64encode(b"\x04"+os.urandom(64)).decode())')"
E=https://brightsteptech.com/api/license
mk() { local t="$T/$1"; mkdir -p "$t/addins/_shared/Licensing/src"
  cp "$A/_shared/products.json" "$t/addins/_shared/"; cp "$A/_shared/Licensing/release-check.sh" "$t/addins/_shared/Licensing/"
  cp "$A/_shared/Licensing/src/Licensing.cs" "$t/addins/_shared/Licensing/src/"
  sed "s|\"REPLACE_WITH_PROD_1_PUBLIC_KEY_BEFORE_RELEASE\"|\"$PROD_KEY\"|" "$A/_shared/Licensing/src/KeyLicensing.cs" > "$t/addins/_shared/Licensing/src/KeyLicensing.cs"
  rsync -a --exclude bin --exclude obj --exclude dist --exclude qa "$A/$2/" "$t/addins/$2/"; echo "$t"; }
dll() { python3 -I - "$@" <<'PY'
import sys
out = bytearray(b"MZ\x90\x00" + b"\x00" * 60)
for s in sys.argv[2:]: out += b"\x01" + s.encode("utf-16-le") + b"\x00\x00"
open(sys.argv[1], "wb").write(out)
PY
}
run() { echo "== $1"; shift; bash "$@" 2>&1; echo "exit $?"; }
py() { python3 -I -c "$1" "${@:2}"; }
RC() { echo "$1/addins/_shared/Licensing/release-check.sh"; }

# ---------- schedules-excel (alias B)
B1=https://brightsteptech.com/apps/schedules-to-excel/buy/
SE_OK='_check = B.LicenseChecks.Create(() => userId, new B.LicenseOptions { Mode = B.LicenseMode.Key, ProductCode = "schedules-to-excel", BuyUrl = "'$B1'", Product = "SchedulesToExcel", SigningSalt = "SchedulesToExcel-v1", HostName = "Revit" }, B.FileRecordStore.ForProduct("SchedulesToExcel"));'
se() { local t; t=$(mk "$1" schedules-excel); local f=$t/addins/schedules-excel/src/SchedulesToExcel.Revit/SharedLicense.cs
  py 'import sys,re;p,rep=sys.argv[1],sys.argv[2];s=open(p).read()
s=re.sub(r"_check = new B\.EntitlementLicenseCheck\(.*?\}\);", lambda m: rep, s, flags=re.S)
s=s.replace("B.EntitlementLicenseCheck _check;","B.ILicenseCheck _check;");open(p,"w").write(s)' "$f" "$2"
  dll $T/$1.dll "$PROD_KEY" "$E" "$B1" schedules-to-excel; echo "$t"; }
t=$(se S1 "$SE_OK" | tail -1); run "S1 schedules-excel correct wiring via alias B (expect PASS)" $(RC $t) $t/addins/schedules-excel schedules-to-excel $T/S1.dll
# S2 alias written with spaces / line break (legal C#)
t=$(se S2 "$SE_OK" | tail -1); f=$t/addins/schedules-excel/src/SchedulesToExcel.Revit/SharedLicense.cs
py 'import sys,re;p=sys.argv[1];s=open(p).read();s=re.sub(r"using B = Brightstep\.Licensing;","using B = Brightstep . Licensing;",s);open(p,"w").write(s)' "$f"; grep -n "using B" $f
run "S2 same, alias 'using B = Brightstep . Licensing;' (legal; expect PASS)" $(RC $t) $t/addins/schedules-excel schedules-to-excel $T/S2.dll
# S3 Mode forgotten: options via target-typed new() as the Create argument, plus an unused Key options object
REP='_check = B.LicenseChecks.Create(() => userId, new() { ProductCode = "schedules-to-excel", BuyUrl = "'$B1'", Product = "SchedulesToExcel", SigningSalt = "SchedulesToExcel-v1", HostName = "Revit" }, B.FileRecordStore.ForProduct("SchedulesToExcel")); var unused = new B.LicenseOptions { Mode = B.LicenseMode.Key };'
t=$(se S3 "$REP" | tail -1); run "S3 target-typed new() without Mode in Create + unused Key options (expect FAIL)" $(RC $t) $t/addins/schedules-excel schedules-to-excel $T/S3.dll
# S4 Mode forgotten in target-typed new() alone (expect FAIL: never creates)
REP='_check = B.LicenseChecks.Create(() => userId, new() { ProductCode = "schedules-to-excel", BuyUrl = "'$B1'", Product = "SchedulesToExcel", SigningSalt = "SchedulesToExcel-v1", HostName = "Revit" }, B.FileRecordStore.ForProduct("SchedulesToExcel"));'
t=$(se S4 "$REP" | tail -1); run "S4 target-typed new() without Mode, only creation (expect FAIL)" $(RC $t) $t/addins/schedules-excel schedules-to-excel $T/S4.dll
# S5 Mode copied from a field after the initializer (default enum = Entitlement)
REP='var o = new B.LicenseOptions { Mode = B.LicenseMode.Key, ProductCode = "schedules-to-excel", BuyUrl = "'$B1'", Product = "SchedulesToExcel", SigningSalt = "SchedulesToExcel-v1", HostName = "Revit" }; o.Mode = Cfg.Mode; _check = B.LicenseChecks.Create(() => userId, o, B.FileRecordStore.ForProduct("SchedulesToExcel"));'
t=$(se S5 "$REP" | tail -1); run "S5 o.Mode = Cfg.Mode after the initializer (contrived; expect FAIL)" $(RC $t) $t/addins/schedules-excel schedules-to-excel $T/S5.dll
# S6 Mode text only inside a string literal of the initializer
REP='_check = B.LicenseChecks.Create(() => userId, new B.LicenseOptions { ProductCode = "schedules-to-excel", BuyUrl = "'$B1'", Product = "Mode = LicenseMode.Key", SigningSalt = "SchedulesToExcel-v1", HostName = "Revit" }, B.FileRecordStore.ForProduct("SchedulesToExcel"));'
t=$(se S6 "$REP" | tail -1); run "S6 'Mode = LicenseMode.Key' only inside a string literal (contrived; expect FAIL)" $(RC $t) $t/addins/schedules-excel schedules-to-excel $T/S6.dll
# S7 using static LicenseChecks (legal) -> Create(...)
REP='_check = Create(() => userId, new B.LicenseOptions { Mode = B.LicenseMode.Key, ProductCode = "schedules-to-excel", BuyUrl = "'$B1'", Product = "SchedulesToExcel", SigningSalt = "SchedulesToExcel-v1", HostName = "Revit" }, B.FileRecordStore.ForProduct("SchedulesToExcel"));'
t=$(se S7 "$REP" | tail -1); f=$t/addins/schedules-excel/src/SchedulesToExcel.Revit/SharedLicense.cs; sed -i '' '1s/^/using static Brightstep.Licensing.LicenseChecks;\n/' $f
run "S7 'using static ...LicenseChecks' then Create(...) (legal; safe false fail expected)" $(RC $t) $t/addins/schedules-excel schedules-to-excel $T/S7.dll
# S8 Activator.CreateInstance<LicenseOptions>() as the real options + Key options for ProductCode/BuyUrl
REP='var k = new B.LicenseOptions { Mode = B.LicenseMode.Key, ProductCode = "schedules-to-excel", BuyUrl = "'$B1'" }; _check = B.LicenseChecks.Create(() => userId, System.Activator.CreateInstance<B.LicenseOptions>(), B.FileRecordStore.ForProduct("SchedulesToExcel"));'
t=$(se S8 "$REP" | tail -1); run "S8 Activator.CreateInstance<LicenseOptions>() as the real options (contrived; expect FAIL)" $(RC $t) $t/addins/schedules-excel schedules-to-excel $T/S8.dll

# ---------- delete-level (README wiring with Product.Code const and BuyUrl => literal)
B2=https://brightsteptech.com/apps/delete-level-safely/buy/
t=$(mk D1 delete-level); p=$t/addins/delete-level/src/DeleteLevel.Core/Product.cs; app=$t/addins/delete-level/src/DeleteLevel.Revit/App.cs
py 'import sys;p=sys.argv[1];s=open(p).read();s=s.replace("public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;","public const string Code = \"delete-level-safely\";\n        public static string BuyUrl => \"'$B2'\";");open(p,"w").write(s)' "$p"
py 'import sys,re;p=sys.argv[1];s=open(p).read()
s=re.sub(r"_license \?\?= new EntitlementLicenseCheck\(.*?new LicenseOptions\s*\{", "_license ??= LicenseChecks.Create(() => RevitApp.IsLoggedIn ? app.LoginUserId : null, new LicenseOptions\n                {\n                    Mode = LicenseMode.Key, ProductCode = Product.Code, BuyUrl = Product.BuyUrl,", s, flags=re.S)
s=s.replace("SigningSalt = \"dls-2026-12\",\n                });","SigningSalt = \"dls-2026-12\",\n                }, FileRecordStore.ForProduct(\"DeleteLevelSafely\"));")
open(p,"w").write(s)' "$app"
sed -n '/_license ??=/,/));/p' "$app"; grep -c EntitlementLicenseCheck "$app"
dll $T/D1.dll "$PROD_KEY" "$E" "$B2" delete-level-safely
run "D1 delete-level wired per README, BuyUrl => literal (expect PASS)" $(RC $t) $t/addins/delete-level delete-level-safely $T/D1.dll
# D2 = R4 of r4: Key options into today's new EntitlementLicenseCheck
t=$(mk D2 delete-level); p=$t/addins/delete-level/src/DeleteLevel.Core/Product.cs; app=$t/addins/delete-level/src/DeleteLevel.Revit/App.cs
py 'import sys;p=sys.argv[1];s=open(p).read();s=s.replace("public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;","public const string BuyUrl = \"'$B2'\";");open(p,"w").write(s)' "$p"
py 'import sys;p=sys.argv[1];s=open(p).read();s=s.replace("AppId = Product.MarketplaceAppId,\n","AppId = Product.MarketplaceAppId,\n                    Mode = LicenseMode.Key, ProductCode = \"delete-level-safely\", BuyUrl = Product.BuyUrl,\n",1);open(p,"w").write(s)' "$app"
dll $T/D2.dll "$PROD_KEY" "$E" "$B2" delete-level-safely
run "D2 (r4 R4) Key options into new EntitlementLicenseCheck (expect FAIL)" $(RC $t) $t/addins/delete-level delete-level-safely $T/D2.dll

# ---------- room-data-sheets
B3=https://brightsteptech.com/apps/room-data-sheets/buy/
t=$(mk M1 room-data-sheets); app=$t/addins/room-data-sheets/src/RoomDataSheets.Revit/App.cs
py 'import sys,re;p=sys.argv[1];s=open(p).read()
s=re.sub(r"static ILicenseCheck NewCheck\(Func<string\?> userId\) => new EntitlementLicenseCheck\(.*?SigningSalt = Product.SigningSalt \}\);",
 "static ILicenseCheck NewCheck(Func<string?> userId) => LicenseChecks.Create(\n            userId,\n            new LicenseOptions { Mode = LicenseMode.Key, ProductCode = \"room-data-sheets\", BuyUrl = \"'$B3'\", Product = Product.AppDataFolder, TrialDays = 14, SigningSalt = Product.SigningSalt },\n            FileRecordStore.ForProduct(Product.AppDataFolder));", s, flags=re.S)
open(p,"w").write(s)' "$app"
sed -n '/NewCheck(Func/,/));/p' "$app"
dll $T/M1.dll "$PROD_KEY" "$E" "$B3" room-data-sheets
run "M1 room-data-sheets correct wiring, literals, Marketplace Product.BuyUrl (=> expr) left for the old link (expect PASS)" $(RC $t) $t/addins/room-data-sheets room-data-sheets $T/M1.dll
# M2 = r4 R6: qualified Brightstep.Licensing.LicenseOptions in today's Entitlement check + unused Key options
t=$(mk M2 room-data-sheets); app=$t/addins/room-data-sheets/src/RoomDataSheets.Revit/App.cs
py 'import sys;p=sys.argv[1];s=open(p).read()
s=s.replace("new LicenseOptions { AppId = Product.MarketplaceAppId,","new Brightstep.Licensing.LicenseOptions { AppId = Product.MarketplaceAppId,")
s=s.replace("public static bool MayRun(","static readonly LicenseOptions KeyOptions = new LicenseOptions { Mode = LicenseMode.Key, ProductCode = \"room-data-sheets\", BuyUrl = \"'$B3'\" };\n        public static bool MayRun(",1)
open(p,"w").write(s)' "$app"
dll $T/M2.dll "$PROD_KEY" "$E" "$B3" room-data-sheets
run "M2 (r4 R6) qualified options in Entitlement check + unused Key options (expect FAIL)" $(RC $t) $t/addins/room-data-sheets room-data-sheets $T/M2.dll
# M3 correct wiring but the options built in a property with target-typed new() (C# 9+, net8 targets) -> safe? 
t=$(mk M3 room-data-sheets); app=$t/addins/room-data-sheets/src/RoomDataSheets.Revit/App.cs
py 'import sys,re;p=sys.argv[1];s=open(p).read()
s=re.sub(r"static ILicenseCheck NewCheck\(Func<string\?> userId\) => new EntitlementLicenseCheck\(.*?SigningSalt = Product.SigningSalt \}\);",
 "static LicenseOptions Options { get; } = new() { ProductCode = \"room-data-sheets\", BuyUrl = \"'$B3'\", Product = Product.AppDataFolder, SigningSalt = Product.SigningSalt };\n        static readonly LicenseOptions Spare = new LicenseOptions { Mode = LicenseMode.Key };\n        static ILicenseCheck NewCheck(Func<string?> userId) => LicenseChecks.Create(userId, Options, FileRecordStore.ForProduct(Product.AppDataFolder));", s, flags=re.S)
open(p,"w").write(s)' "$app"
dll $T/M3.dll "$PROD_KEY" "$E" "$B3" room-data-sheets
run "M3 property 'LicenseOptions Options { get; } = new() {..}' without Mode + spare Key options (expect FAIL)" $(RC $t) $t/addins/room-data-sheets room-data-sheets $T/M3.dll
