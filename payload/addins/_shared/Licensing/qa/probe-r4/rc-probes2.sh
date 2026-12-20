#!/usr/bin/env bash
set -uo pipefail
source <(sed -n '/^A=/,/^py()/p' /tmp/ks-qa4/scripts/rc-probes.sh | sed 's|rm -rf "$T"; ||')
# R4 delete-level: Mode=Key + code + buy URL in TODAY's initializer, still `new EntitlementLicenseCheck(...)` (Key never runs)
t=$(mk R4 delete-level); B=https://brightsteptech.com/apps/delete-level-safely/buy/
p=$t/addins/delete-level/src/DeleteLevel.Core/Product.cs; app=$t/addins/delete-level/src/DeleteLevel.Revit/App.cs
py 'import sys;p=sys.argv[1];s=open(p).read();s=s.replace("public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;","public const string BuyUrl = \"'$B'\";");open(p,"w").write(s)' "$p"
py 'import sys;p=sys.argv[1];s=open(p).read();s=s.replace("AppId = Product.MarketplaceAppId,\n","AppId = Product.MarketplaceAppId,\n                    Mode = LicenseMode.Key, ProductCode = \"delete-level-safely\", BuyUrl = Product.BuyUrl,\n",1);open(p,"w").write(s)' "$app"
grep -n "EntitlementLicenseCheck\|Mode = LicenseMode" "$app"
dll $T/R4.dll "$PROD_KEY" "$E" "$B" delete-level-safely
run "R4 delete-level: Key options passed to new EntitlementLicenseCheck (Mode ignored at run time)" "$t/addins/_shared/Licensing/release-check.sh" "$t/addins/delete-level" delete-level-safely $T/R4.dll

# R5 schedules-excel correct wiring through its existing alias B. (LicenseChecks.Create)
t=$(mk R5 schedules-excel); B=https://brightsteptech.com/apps/schedules-to-excel/buy/
f=$t/addins/schedules-excel/src/SchedulesToExcel.Revit/SharedLicense.cs
py 'import sys,re;p=sys.argv[1];s=open(p).read()
s=re.sub(r"_check = new B\.EntitlementLicenseCheck\(.*?\}\);", "_check = B.LicenseChecks.Create(() => userId, new B.LicenseOptions { Mode = B.LicenseMode.Key, ProductCode = \"schedules-to-excel\", BuyUrl = \"'$B'\", Product = \"SchedulesToExcel\", SigningSalt = \"SchedulesToExcel-v1\", HostName = \"Revit\" }, B.FileRecordStore.ForProduct(\"SchedulesToExcel\"));", s, flags=re.S)
s=s.replace("B.EntitlementLicenseCheck _check;","B.ILicenseCheck _check;");open(p,"w").write(s)' "$f"
grep -n "LicenseChecks.Create" "$f"
dll $T/R5.dll "$PROD_KEY" "$E" "$B" schedules-to-excel
run "R5 schedules-excel: correct Key wiring via its 'using B = Brightstep.Licensing' alias" "$t/addins/_shared/Licensing/release-check.sh" "$t/addins/schedules-excel" schedules-to-excel $T/R5.dll

# R6 room-data-sheets: valid Key options in one place, the real gate keeps Entitlement via a qualified name
t=$(mk R6 room-data-sheets); B=https://brightsteptech.com/apps/room-data-sheets/buy/
p=$t/addins/room-data-sheets/src/RoomDataSheets.Core/Product.cs; app=$t/addins/room-data-sheets/src/RoomDataSheets.Revit/App.cs
py 'import sys;p=sys.argv[1];s=open(p).read();s=s.replace("public static string BuyUrl => string.IsNullOrWhiteSpace(StoreUrl) ? StoreFallbackUrl : StoreUrl;","public const string BuyUrl = \"'$B'\";");open(p,"w").write(s)' "$p"
py 'import sys;p=sys.argv[1];s=open(p).read()
s=s.replace("new LicenseOptions { AppId = Product.MarketplaceAppId,","new Brightstep.Licensing.LicenseOptions { AppId = Product.MarketplaceAppId,")
s=s.replace("public static bool MayRun(","static readonly LicenseOptions KeyOptions = new LicenseOptions { Mode = LicenseMode.Key, ProductCode = \"room-data-sheets\", BuyUrl = Product.BuyUrl, Product = Product.AppDataFolder, SigningSalt = Product.SigningSalt };\n        public static bool MayRun(",1)
open(p,"w").write(s)' "$app"
grep -n "LicenseOptions" "$app"
dll $T/R6.dll "$PROD_KEY" "$E" "$B" room-data-sheets
run "R6 room-data-sheets: unused Key options + real check on qualified new Brightstep.Licensing.LicenseOptions (Entitlement)" "$t/addins/_shared/Licensing/release-check.sh" "$t/addins/room-data-sheets" room-data-sheets $T/R6.dll
