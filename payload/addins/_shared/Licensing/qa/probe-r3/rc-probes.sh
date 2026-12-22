#!/usr/bin/env bash
# QA r3 release-check probes. Copies the Licensing folder to /tmp with a random valid prod-1 point, then runs
# release-check.sh on fixture add-in sources. Run: bash rc-probes.sh
set -u; R=/tmp/ks-qa3/rc; S=/Users/eralpb/plugins/companies/autodesk/addins/_shared
rm -rf "$R"; mkdir -p $R/addins/_shared/Licensing $R/addins/schedules-excel/src
cp -R $S/Licensing/src $S/Licensing/release-check.sh $R/addins/_shared/Licensing/; cp $S/products.json $R/addins/_shared/
rm -rf $R/addins/_shared/Licensing/src/bin $R/addins/_shared/Licensing/src/obj
PK=$(node -e 'const c=require("crypto");const {publicKey}=c.generateKeyPairSync("ec",{namedCurve:"P-256"});const j=publicKey.export({format:"jwk"});console.log(Buffer.concat([Buffer.from([4]),Buffer.from(j.x,"base64url"),Buffer.from(j.y,"base64url")]).toString("base64"))')
sed -i '' "s|REPLACE_WITH_PROD_1_PUBLIC_KEY_BEFORE_RELEASE|$PK|" $R/addins/_shared/Licensing/src/KeyLicensing.cs
good='new LicenseOptions { Mode = LicenseMode.Key, Product = "SchedulesToExcel", ProductCode = "schedules-to-excel", BuyUrl = "https://brightsteptech.com/apps/schedules-to-excel/buy/", SigningSalt = "s", HostName = "Revit" };'
mk(){ find $R/addins/schedules-excel/src -type f -delete; printf '%s\n' "namespace X { class A { void M() { $1 } } }" > $R/addins/schedules-excel/src/A.cs; }
rc(){ bash $R/addins/_shared/Licensing/release-check.sh $R/addins/schedules-excel schedules-to-excel "$@" 2>&1 | tr '\n' ' '; echo; }
echo "== baseline good source"; mk "var o = $good"; rc
echo "== P1 DLL from stale source (ProductCode schedules-excel, no Mode, no buy URL)"
python3 -c "
s=['https://brightsteptech.com/api/license','$PK','schedules-excel','SchedulesToExcel'];open('$R/stale.dll','wb').write(b'MZ'+b'\0'*64+b''.join(x.encode('utf-16-le')+b'\0\0' for x in s))"; rc $R/stale.dll
echo "== P2 Mode=Key only on an unused options object"; mk "var unused = new LicenseOptions { Mode = LicenseMode.Key }; var o = new LicenseOptions { Product = \"SchedulesToExcel\", ProductCode = \"schedules-to-excel\", BuyUrl = \"https://brightsteptech.com/apps/schedules-to-excel/buy/\" };"; rc
echo "== P3 target-typed new HttpKeyClient(staging)"; mk "var o = $good HttpKeyClient c = new(\"https://license-staging.example.workers.dev\"); var k = new KeyLicenseCheck(() => \"u\", c, null, null, o);"; rc
echo "== P4 house pattern ProductCode = Product.Code"; mk "var o = new LicenseOptions { Mode = LicenseMode.Key, Product = \"SchedulesToExcel\", ProductCode = Product.Code, BuyUrl = Product.BuyUrl };"; rc
echo "== P5 reflection sets Endpoint"; mk "var o = $good typeof(LicenseOptions).GetField(\"End\"+\"point\").SetValue(o, \"https://evil.example\");"; rc
echo "== P6 unrelated URL containing /buy"; mk "var o = $good var u = \"https://www.autodesk.com/buying\";"; rc
echo "== P7 o.Mode = (LicenseMode)0 after the initializer"; mk "var o = $good o.Mode = (LicenseMode)0;"; rc
