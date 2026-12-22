#!/usr/bin/env bash
# SPEC invariant 3: mutation checks in a TEMP COPY (never the live source). Each mutation must turn the core tests red.
# Usage: tests/mutate.sh   (run from anywhere; needs dotnet with a .NET 8 runtime)
set -uo pipefail
HERE="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="${DOTNET:-$(command -v dotnet)}"
C=src/CopyMonitorCheck.Core
MUTS=(
  "step 6 one-to-one dropped~$C/Checker.cs~.Where(g => g.Count() > 1))~.Where(g => g.Count() > 99))"
  "10x uniqueness rule dropped~$C/Checker.cs~within.Count >= 2 || (within.Count == 1 && near.Count >= 2)~within.Count >= 2"
  "level without the link transform (Elevation, not ProjectElevation + T_L)~$C/Model.cs~case Kind.Level: return Level(t.OfPoint(new Vec3(0, 0, Elev)).Z);~case Kind.Level: return Level(Elev);"
  "E/N sign flipped (fixtures)~$C/Drift.cs~d.East = src.Point.X - copy.Point.X;~d.East = copy.Point.X - src.Point.X;"
  "E/N sign flipped (grids)~$C/Drift.cs~d.North = src.A.Y + ey * t - my;~d.North = my - src.A.Y - ey * t;"
  "name-pair coincidence veto dropped~$C/Checker.cs~if (near.Any(x => !ReferenceEquals(x, n)))~if (false)"
  "rename-in-place veto dropped~$C/Checker.cs~if (named && s.Name != c.Name)~if (false)"
  "first run made a result~$C/Checker.cs~FirstRun(r, i);~;"
  "unconfirmed first run stored as a pair~$C/Record.cs~(x.Confirmed ? x.SourceUid : \"\")~x.SourceUid"
  "mirror check dropped~$C/Checker.cs~if (!(L.Total.Determinant > 0))~if (false)"
)
fail=0
T0="$(mktemp -d /tmp/cmc-mut.XXXXXX)"; rsync -a --exclude bin --exclude obj --exclude dist --exclude qa "$HERE/" "$T0/"
if "$DOTNET" test "$T0/tests/CopyMonitorCheck.Core.Tests" -c Release --nologo -v q --artifacts-path "$T0/art" >"$T0/log.txt" 2>&1; then echo "baseline green"; else echo "BASELINE RED: $(grep -Eo 'Failed [A-Za-z0-9_.]+' "$T0/log.txt" | sort -u | head)"; grep -A8 "Error Message" "$T0/log.txt" | head -20; fi; rm -rf "$T0"
for m in "${MUTS[@]}"; do
  IFS='~' read -r name file from to <<<"$m"
  from="${from//\&/&}"; to="${to//\&/&}"
  T="$(mktemp -d /tmp/cmc-mut.XXXXXX)"
  rsync -a --exclude bin --exclude obj --exclude dist --exclude qa "$HERE/" "$T/"
  python3 - "$T/$file" "$from" "$to" <<'PY' || { echo "ANCHOR MISSING: $name"; fail=1; rm -rf "$T"; continue; }
import sys
p, a, b = sys.argv[1:4]
s = open(p).read()
assert s.count(a) >= 1, "mutation anchor not found: " + a
open(p, "w").write(s.replace(a, b))
PY
  if "$DOTNET" test "$T/tests/CopyMonitorCheck.Core.Tests" -c Release --nologo -v q --artifacts-path "$T/art" >"$T/log.txt" 2>&1; then
    echo "SURVIVED: $name (tests stayed green)"; fail=1
  else
    echo "caught: $name ($(grep -Eo 'Failed: +[0-9]+' "$T/log.txt" | head -1); $(grep -Eo 'Failed [A-Za-z0-9_.]+' "$T/log.txt" | sed 's/.*Tests\.//' | sort -u | head -4 | tr '\n' ' '))"
  fi
  rm -rf "$T"
done
exit $fail
