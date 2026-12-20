#!/usr/bin/env bash
# Builds Fire Alarm Battery Calculation and Voltage Drop for AutoCAD 2025-2027, runs the unit tests, and lays out dist/FireAlarmCalcs.bundle.
# Usage: ./build.sh            (all years)    YEARS="2026 2027" ./build.sh    SKIP_TESTS=1 ./build.sh
#        RELEASE=1 ./build.sh  (also fails while MarketplaceAppId is empty)
# FROM_BIN=/tmp/x/ci-out/bin/FireAlarmCalcs.AutoCAD SKIP_TESTS=1 ./build.sh  (package the Windows CI DLLs, no local compile)
set -euo pipefail
cd "$(dirname "$0")"
HERE="$PWD"
VERSION="${VERSION:-1.0.0}"
if [[ -n "${FROM_CI:-}" && -z "${FROM_BIN:-}" ]]; then FROM_BIN="$FROM_CI/FireAlarmCalcs.AutoCAD"; fi
YEARS="${YEARS:-2025 2026 2027}"

# Name, ids and links have one source: src/FireAlarmCalcs.Core/Product.cs (also shown inside the add-in).
PRODUCT_CS=src/FireAlarmCalcs.Core/Product.cs
const() { sed -n "s/^ *public const string $1 = \"\(.*\)\";.*/\1/p" "$PRODUCT_CS"; }
NAME="$(const Name)"; APP_ID="$(const Id)"
SUPPORT_EMAIL="$(const SupportEmail)"; SUPPORT_URL="$(const SupportUrl)"
PRIVACY_URL="$(const PrivacyUrl)"; EULA_URL="$(const EulaUrl)"
for v in NAME APP_ID SUPPORT_EMAIL SUPPORT_URL PRIVACY_URL EULA_URL; do
  [[ -n "${!v}" ]] || { echo "build.sh: $v not found in $PRODUCT_CS" >&2; exit 1; }
done
if grep -n 'example\.' "$PRODUCT_CS"; then echo "build.sh: placeholder contact in $PRODUCT_CS" >&2; exit 1; fi
if [[ "${RELEASE:-0}" == "1" && -z "$(const MarketplaceAppId)" ]]; then
  echo "build.sh: RELEASE=1 needs MarketplaceAppId in $PRODUCT_CS (empty = trial only)" >&2; exit 1
fi
subst() { sed -e "s|@@NAME@@|$NAME|g" -e "s|@@SUPPORT_EMAIL@@|$SUPPORT_EMAIL|g" -e "s|@@SUPPORT_URL@@|$SUPPORT_URL|g" \
  -e "s|@@PRIVACY_URL@@|$PRIVACY_URL|g" -e "s|@@EULA_URL@@|$EULA_URL|g" -e "s|@@VERSION@@|$VERSION|g" "$1"; }

DOTNET="${DOTNET:-}"
if [[ -z "$DOTNET" ]]; then
  if [[ -x "$HOME/.dotnet/dotnet" ]]; then DOTNET="$HOME/.dotnet/dotnet"; else DOTNET="$(command -v dotnet)"; fi
fi
TEST_DOTNET="${TEST_DOTNET:-$(command -v dotnet || echo "$DOTNET")}"   # tests target net8.0

if [[ "${SKIP_TESTS:-0}" != "1" ]]; then
  "$TEST_DOTNET" test tests/FireAlarmCalcs.Core.Tests -c Release --nologo -v q
  "$TEST_DOTNET" test ../_shared/Licensing/tests -c Release --nologo -v q
fi

declare -A SERIES=( [2025]=R25.0 [2026]=R25.1 [2027]=R26.0 )
BUNDLE="$HERE/dist/FireAlarmCalcs.bundle"
rm -rf "$BUNDLE"
mkdir -p "$BUNDLE/Contents/Help" "$BUNDLE/Contents/Resources"
subst bundle/Help/FireAlarmCalcs.html > "$BUNDLE/Contents/Help/FireAlarmCalcs.html"
# Ribbon: partial CUIX with a panel on the Plug-ins tab (Autodesk AutoCAD publisher guidelines; see PROGRESS.md).
python3 bundle/ribbon/make_cuix.py "$BUNDLE/Contents/Resources/$APP_ID.cuix" "$BUNDLE/Contents/Resources/$APP_ID.png" "$NAME"

COMPONENTS=""
S_MIN=""; S_MAX=""
for Y in $YEARS; do
  echo "== AutoCAD $Y"
  if [[ -n "${FROM_BIN:-}" ]]; then
    OUT="$FROM_BIN/$Y"   # DLLs built on the Windows CI runner (ci/run.sh -> ci-out/bin/FireAlarmCalcs.AutoCAD)
    [[ -d "$OUT" ]] || { echo "build.sh: no CI output in $OUT" >&2; exit 1; }
  else
    "$DOTNET" build src/FireAlarmCalcs.AutoCAD/FireAlarmCalcs.AutoCAD.csproj -c Release -p:AcadVersion="$Y" -p:Version="$VERSION" --nologo -v q
    OUT="src/FireAlarmCalcs.AutoCAD/bin/Release/$Y"
  fi
  DEST="$BUNDLE/Contents/$Y"
  mkdir -p "$DEST"
  cp "$OUT"/Brightstep.*.dll "$DEST/"
  S="${SERIES[$Y]}"
  [[ -z "$S_MIN" ]] && S_MIN="$S"
  S_MAX="$S"
  COMPONENTS+="  <Components Description=\"AutoCAD $Y\">\n"
  COMPONENTS+="    <RuntimeRequirements OS=\"Win64\" Platform=\"AutoCAD*\" SeriesMin=\"$S\" SeriesMax=\"$S\" />\n"
  COMPONENTS+="    <ComponentEntry AppName=\"$APP_ID\" Version=\"$VERSION\" ModuleName=\"./Contents/$Y/Brightstep.FireAlarm.AutoCAD.dll\" AppDescription=\"$NAME (AutoCAD $Y)\" AppType=\".Net\" LoadOnCommandInvocation=\"True\" LoadOnAutoCADStartup=\"False\">\n"
  COMPONENTS+="      <Commands GroupName=\"BRIGHTSTEP_FAC\">\n"
  for C in FACALCS FACALCSASSIGN FACALCSLENGTH FACALCSTABLES FACALCSEXCEL; do
    COMPONENTS+="        <Command Global=\"$C\" Local=\"$C\" />\n"
  done
  COMPONENTS+="      </Commands>\n    </ComponentEntry>\n  </Components>\n"
done
# The ribbon CUIX is one file for every year built. Its button runs FACALCS, which demand-loads the DLL.
COMPONENTS+="  <Components Description=\"Ribbon panel\">\n"
COMPONENTS+="    <RuntimeRequirements OS=\"Win64\" Platform=\"AutoCAD*\" SeriesMin=\"$S_MIN\" SeriesMax=\"$S_MAX\" />\n"
COMPONENTS+="    <ComponentEntry AppName=\"${APP_ID}Ribbon\" Version=\"$VERSION\" ModuleName=\"./Contents/Resources/$APP_ID.cuix\" AppDescription=\"$NAME panel on the Add-ins tab\" AppType=\"CuiX\" />\n"
COMPONENTS+="  </Components>\n"

subst bundle/PackageContents.xml.template > "$BUNDLE/pc.tmp"
python3 - "$BUNDLE/pc.tmp" "$BUNDLE/PackageContents.xml" "$COMPONENTS" <<'PY'
import sys, os
src, dst, comps = sys.argv[1:4]
t = open(src).read().replace('@@COMPONENTS@@', comps.encode().decode('unicode_escape'))
os.remove(src)
open(dst, 'w', newline='\r\n').write(t)
PY

# Sanity: XML parses, every ModuleName exists, each year has SeriesMin and SeriesMax (required from AutoCAD 2025),
# the ribbon CUIX is listed, Icon and HelpFile exist.
python3 - "$BUNDLE" <<'PY'
import sys, os, xml.etree.ElementTree as ET
b = sys.argv[1]
root = ET.parse(os.path.join(b, 'PackageContents.xml')).getroot()
n = 0
for comp in root.iter('Components'):
    rr = comp.find('RuntimeRequirements')
    assert rr is not None and rr.get('SeriesMin') and rr.get('SeriesMax'), comp.get('Description')
    for ce in comp.iter('ComponentEntry'):
        p = os.path.join(b, ce.get('ModuleName')); assert os.path.isfile(p), p
        n += 1
        if p.endswith('.cuix'): continue
        assert os.path.isfile(os.path.join(os.path.dirname(p), 'Brightstep.FireAlarm.Core.dll'))
        assert not os.path.exists(os.path.join(os.path.dirname(p), 'Brightstep.Licensing.dll')), 'shared licensing DLL must not ship'
assert any(ce.get('ModuleName', '').endswith('.cuix') for ce in root.iter('ComponentEntry')), 'ribbon CUIX missing'
for a in ('Icon', 'HelpFile'):
    assert os.path.isfile(os.path.join(b, root.get(a))), a
print('bundle OK:', n, 'components (incl. ribbon)')
PY
# Release guard: no placeholder contact and no unfilled template token may ship.
if grep -rIl -e 'example\.' -e '@@' "$BUNDLE" --include='*.xml' --include='*.html'; then
  echo "build.sh: placeholder left in the bundle (files above)" >&2; exit 1
fi
if unzip -p "$BUNDLE/Contents/Resources/$APP_ID.cuix" | grep -a -e 'example\.' -e '@@'; then
  echo "build.sh: placeholder left in the CUIX" >&2; exit 1
fi
(cd dist && rm -f FireAlarmCalcs.bundle.zip && zip -qr FireAlarmCalcs.bundle.zip FireAlarmCalcs.bundle)
# The zip holds every file PackageContents names (each ModuleName, Icon, HelpFile) and the CUIX inside it is intact.
python3 - "$HERE/dist/FireAlarmCalcs.bundle.zip" <<'PY2'
import sys, zipfile, io, xml.etree.ElementTree as ET
z = zipfile.ZipFile(sys.argv[1]); names = set(z.namelist()); pre = 'FireAlarmCalcs.bundle/'
root = ET.fromstring(z.read(pre + 'PackageContents.xml'))
want = [ce.get('ModuleName') for ce in root.iter('ComponentEntry')] + [root.get('Icon'), root.get('HelpFile')]
for m in want:
    assert pre + m.lstrip('./') in names, 'not in zip: ' + m
for m in want:
    if m.endswith('.cuix'):
        assert zipfile.ZipFile(io.BytesIO(z.read(pre + m.lstrip('./')))).testzip() is None, m
print('zip OK:', len(want), 'PackageContents files present')
PY2
echo "dist/FireAlarmCalcs.bundle and dist/FireAlarmCalcs.bundle.zip ready"
