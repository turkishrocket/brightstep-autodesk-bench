# Fire Truck Turning for AutoCAD: progress

Spec: `research/specs/fire-truck-turning-autocad-SPEC.md` (#209). Builder run 20 Dec 2026 22:05-00:15 CET.

- 22:10 skeleton: Core (netstandard2.0, feet inside), AutoCAD layer csproj (2025-2027 pins as plant-schedule), tests (net8.0), Clipper2 vendored.
RESUME: write Core (Units, Vehicle, PathGeom, Tracker, Envelope, Conflicts) then tests.
- 22:32 Core written (Units, Vehicle + strict JSON, PathGeom, Tracker exact-tractrix update, Envelope Clipper2 union of chunk hulls, Conflicts, Turn); tests (kinematics closed forms, sheet, units, conflicts, fuzz 3 seed sets); AutoCAD layer (Commands, Dwg, VehicleForm WPF), build.sh, ci.json, package template, ribbon CUIX. First test run: 43/49; fixes in (tractrix closed form replaces SPEC's physically wrong "1% of L after 3 L"; holes allowed in looped paths).
RESUME: rerun tests on build Mac (remote_mac.sh run ... dotnet test), compile AutoCAD layer (build Mac `dotnet build -p:AcadVersion=2026`), then ci-public.sh + repack-from-ci.sh.
