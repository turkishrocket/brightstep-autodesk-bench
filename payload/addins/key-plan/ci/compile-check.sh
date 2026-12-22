#!/usr/bin/env zsh
# Compile the Revit layer for every year (no tests, no bundle). Usage on the build Mac light lane:
#   remote_mac.sh run companies/autodesk/addins/key-plan "zsh -lc './ci/compile-check.sh'"
cd "$(dirname "$0")/.."
D=dotnet; [[ -x $HOME/.dotnet/dotnet ]] && D=$HOME/.dotnet/dotnet
for y in ${=YEARS:-2024 2025 2026 2027}; do
  echo "== $y"
  $D build src/KeyPlan.Revit/KeyPlan.Revit.csproj -c Release -p:RevitVersion=$y --nologo -v q -m:1 2>&1 | grep -E "error|Warn.*CS|Build succeeded|Error\(s\)" | sort -u | head -40
done
