#!/usr/bin/env bash
# Builds Copy Monitor Check for Revit 2024-2027, runs the unit tests, lays out dist/CopyMonitorCheck.bundle.
# Usage: ./build.sh     YEARS="2026 2027" ./build.sh     SKIP_TESTS=1 ./build.sh
#        CORE_ONLY=1 ./build.sh  (unit tests only)
#        RELEASE=1 ./build.sh  (also fails while MarketplaceAppId in Product.cs is empty: a trial-only build)
#        FROM_CI=/tmp/<ci-out>/bin SKIP_TESTS=1 ./build.sh  (package the Windows CI binaries instead of building here;
#          FROM_CI holds CopyMonitorCheck.Revit/<year>/ (autodesk-ci ci-out/bin) or addins/copy-monitor-check/src/CopyMonitorCheck.Revit/bin/Release/<year>)
set -euo pipefail
cd "$(dirname "$0")"
HERE="$PWD"
VERSION="${VERSION:-1.0.0}"
YEARS="${YEARS:-2024 2025 2026 2027}"
# Name and links have one source: src/CopyMonitorCheck.Core/Product.cs (also shown inside the add-in).
const() { sed -n "s/^ *public const string $1 = \"\(.*\)\";.*/\1/p" src/CopyMonitorCheck.Core/Product.cs; }
NAME="$(const Name)"; FULL_NAME="$NAME for Revit"
SUPPORT_EMAIL="$(const SupportEmail)"; SUPPORT_URL="$(const SupportUrl)"
PRIVACY_URL="$(const PrivacyUrl)"; EULA_URL="$(const EulaUrl)"
for v in NAME SUPPORT_EMAIL SUPPORT_URL PRIVACY_URL EULA_URL; do
  [[ -n "${!v}" ]] || { echo "build.sh: $v not found in Product.cs" >&2; exit 1; }
  [[ "${!v}" != *example.* ]] || { echo "build.sh: $v is still a placeholder (${!v})" >&2; exit 1; }
done
if [[ "${RELEASE:-0}" == "1" && -z "$(const MarketplaceAppId)" ]]; then
  echo "build.sh: RELEASE=1 needs MarketplaceAppId in src/CopyMonitorCheck.Core/Product.cs (empty = trial only)" >&2; exit 1
fi
subst() { sed -e "s|@@FULL_NAME@@|$FULL_NAME|g" -e "s|@@NAME@@|$NAME|g" -e "s|@@SUPPORT_EMAIL@@|$SUPPORT_EMAIL|g" \
  -e "s|@@SUPPORT_URL@@|$SUPPORT_URL|g" -e "s|@@PRIVACY_URL@@|$PRIVACY_URL|g" -e "s|@@EULA_URL@@|$EULA_URL|g" "$1"; }

# A .NET 10 SDK builds every target (net48, net8.0-windows, net10.0-windows); the net8.0 tests run on a .NET 8 runtime.
DOTNET="${DOTNET:-}"
if [[ -z "$DOTNET" ]]; then
  if [[ -x "$HOME/.dotnet/dotnet" ]]; then DOTNET="$HOME/.dotnet/dotnet"; else DOTNET="$(command -v dotnet)"; fi
fi

if [[ "${SKIP_TESTS:-0}" != "1" ]]; then
  TEST_DOTNET="${TEST_DOTNET:-$( [[ -x /opt/homebrew/bin/dotnet ]] && echo /opt/homebrew/bin/dotnet || command -v dotnet )}"   # tests target net8.0
  "$TEST_DOTNET" test tests/CopyMonitorCheck.Core.Tests -c Release --nologo -v q -m:1
  # Shared licensing (compiled into our DLL) tests target net8.0.
  "${LIC_TEST_DOTNET:-$( [[ -x /opt/homebrew/bin/dotnet ]] && echo /opt/homebrew/bin/dotnet || command -v dotnet )}" test ../_shared/Licensing/tests -c Release --nologo -v q
fi
[[ "${CORE_ONLY:-0}" == "1" ]] && { echo "CORE_ONLY: tests done, no Revit build"; exit 0; }

BUNDLE="$HERE/dist/CopyMonitorCheck.bundle"
rm -rf "$BUNDLE"
mkdir -p "$BUNDLE/Contents/Help"
subst bundle/Help/CopyMonitorCheck.html > "$BUNDLE/Contents/Help/CopyMonitorCheck.html"

COMPONENTS=""
for Y in $YEARS; do
  echo "== Revit $Y"
  if [[ -n "${FROM_CI:-}" ]]; then
    OUT="$FROM_CI/CopyMonitorCheck.Revit/$Y"   # holding/bin/autodesk-ci layout: ci-out/bin/CopyMonitorCheck.Revit/<year>
    [[ -f "$OUT/CopyMonitorCheck.dll" ]] || OUT="$FROM_CI/addins/copy-monitor-check/src/CopyMonitorCheck.Revit/bin/Release/$Y"
    [[ -f "$OUT/CopyMonitorCheck.dll" ]] || { echo "build.sh: no CI binaries in $OUT" >&2; exit 1; }
  else
    "$DOTNET" build src/CopyMonitorCheck.Revit/CopyMonitorCheck.Revit.csproj -c Release -p:RevitVersion="$Y" -p:Version="$VERSION" --nologo -v q -m:1
    OUT="src/CopyMonitorCheck.Revit/bin/Release/$Y"
  fi
  DEST="$BUNDLE/Contents/$Y"
  mkdir -p "$DEST"
  cp "$OUT"/CopyMonitorCheck.dll "$OUT"/CopyMonitorCheck.Core.dll "$DEST/"
  [[ -f "$OUT/CopyMonitorCheck.deps.json" ]] && cp "$OUT/CopyMonitorCheck.deps.json" "$DEST/"
  # Revit 2026+: own load context so another add-in's assemblies cannot clash with ours.
  MS=""
  if [[ "$Y" -ge 2026 ]]; then
    MS="  <ManifestSettings>\n    <UseRevitContext>False</UseRevitContext>\n    <ContextName>BrightstepCopyMonitorCheck</ContextName>\n  </ManifestSettings>\n"
  fi
  subst bundle/CopyMonitorCheck.addin.template > "$DEST/addin.tmp"
  python3 - "$DEST/addin.tmp" "$DEST/CopyMonitorCheck.addin" "$MS" <<'PY'
import sys, os
src, dst, ms = sys.argv[1], sys.argv[2], sys.argv[3].encode().decode('unicode_escape')
open(dst, 'w', newline='\r\n').write(open(src).read().replace('@@MANIFEST_SETTINGS@@', ms))
os.remove(src)
PY
  COMPONENTS+="  <Components Description=\"Revit $Y\">\n"
  COMPONENTS+="    <RuntimeRequirements OS=\"Win64\" Platform=\"Revit\" SeriesMin=\"R$Y\" SeriesMax=\"R$Y\" />\n"
  COMPONENTS+="    <ComponentEntry AppName=\"$NAME\" Version=\"$VERSION\" ModuleName=\"./Contents/$Y/CopyMonitorCheck.addin\" AppDescription=\"$NAME for Revit $Y\" />\n"
  COMPONENTS+="  </Components>\n"
done

subst bundle/PackageContents.xml.template > "$BUNDLE/pc.tmp"
python3 - "$BUNDLE/pc.tmp" "$BUNDLE/PackageContents.xml" "$COMPONENTS" "$VERSION" <<'PY'
import sys, os
src, dst, comps, ver = sys.argv[1:5]
t = open(src).read()
os.remove(src)
t = t.replace('@@COMPONENTS@@', comps.encode().decode('unicode_escape')).replace('@@VERSION@@', ver)
open(dst, 'w', newline='\r\n').write(t)
PY

# Sanity: every XML parses, every ModuleName and Assembly exists, no Revit API DLL was copied.
python3 - "$BUNDLE" <<'PY'
import sys, os, xml.etree.ElementTree as ET
b = sys.argv[1]
root = ET.parse(os.path.join(b, 'PackageContents.xml')).getroot()
for ce in root.iter('ComponentEntry'):
    p = os.path.join(b, ce.get('ModuleName'))
    assert os.path.isfile(p), p
    a = ET.parse(p).getroot().find('AddIn')
    dll = os.path.join(os.path.dirname(p), a.findtext('Assembly'))
    assert os.path.isfile(dll), dll
for d, _, files in os.walk(b):
    for f in files:
        assert not f.lower().startswith('revitapi'), os.path.join(d, f)
print('bundle OK:', len(list(root.iter('ComponentEntry'))), 'components')
PY
# Release guard: no placeholder contact and no unfilled template token may ship.
if grep -rIl -e 'example\.' -e '@@' "$BUNDLE" --include='*.xml' --include='*.addin' --include='*.html'; then
  echo "build.sh: placeholder left in the bundle (files above)" >&2; exit 1
fi
(cd dist && rm -f CopyMonitorCheck.bundle.zip && zip -qr CopyMonitorCheck.bundle.zip CopyMonitorCheck.bundle)
echo "dist/CopyMonitorCheck.bundle and dist/CopyMonitorCheck.bundle.zip ready"
