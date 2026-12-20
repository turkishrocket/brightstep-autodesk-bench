# autodesk-ci build + test step (runs in payload/ on windows-latest). Format of ci.json: README.md.
# FAILS when: a build exits non-zero, a build writes no new .dll/.exe, a named test exits non-zero,
# a named test runs 0 tests (or writes no trx), or ci.json names no build.
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force ../ci-out, ../ci-out/tests, ../ci-out/bin | Out-Null
$out = (Resolve-Path ../ci-out).Path
$root = (Get-Location).Path
$cfg = Get-Content ci.json -Raw | ConvertFrom-Json
$c = if ($cfg.configuration) { $cfg.configuration } else { 'Release' }
$reasons = [System.Collections.Generic.List[string]]::new()

# {"A": ["1","2"], "B": "x"} -> list of hashtables (cartesian product; a list value means one build per value)
function Expand-Props($props) {
  $sets = [System.Collections.Generic.List[hashtable]]::new(); $sets.Add(@{})
  if ($props) {
    foreach ($p in $props.PSObject.Properties) {
      $next = [System.Collections.Generic.List[hashtable]]::new()
      foreach ($s in $sets) { foreach ($v in @($p.Value)) { $h = $s.Clone(); $h[$p.Name] = "$v"; $next.Add($h) } }
      $sets = $next
    }
  }
  return ,$sets
}
# "path" or {"project": "path", "properties": {...}} -> list of {project, props, args}
function Expand-Entries($list, $sharedProps) {
  $r = [System.Collections.Generic.List[object]]::new()
  foreach ($e in @($list)) {
    if ($null -eq $e) { continue }
    $proj = if ($e -is [string]) { $e } else { $e.project }
    $props = if ($e -is [string]) { $sharedProps } elseif ($e.properties) { $e.properties } else { $sharedProps }
    foreach ($s in (Expand-Props $props)) {
      $a = @($s.Keys | Sort-Object | ForEach-Object { "-p:$_=$($s[$_])" })
      $r.Add([pscustomobject]@{ project = $proj; props = $s; args = $a })
    }
  }
  return ,$r
}
function New-Outputs($since) {
  @(Get-ChildItem -Recurse -File -Path $root -Include *.dll, *.exe -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\bin\\' -and $_.LastWriteTimeUtc -ge $since })
}

$builds = Expand-Entries ($(if ($cfg.builds) { $cfg.builds } else { $cfg.build })) $cfg.properties
$tests = Expand-Entries ($(if ($cfg.tests) { $cfg.tests } else { $cfg.test })) $null
if ($builds.Count -eq 0) { $reasons.Add('ci.json names no build') }

$buildRes = @(); $i = 0
foreach ($b in $builds) {
  $i++
  $head = "### build $i : dotnet build $($b.project) -c $c $($b.args -join ' ')"
  $since = (Get-Date).ToUniversalTime().AddSeconds(-2)
  $lines = @(& dotnet build $b.project -c $c -nologo -tl:off @($b.args) 2>&1 | ForEach-Object { "$_" })
  $ok = ($LASTEXITCODE -eq 0)
  @($head) + $lines | Add-Content "$out/build.log"
  @($head) + $lines | Write-Host
  $made = New-Outputs $since
  if (-not $ok) { $reasons.Add("build $i failed: $($b.project) $($b.args -join ' ')") }
  elseif ($made.Count -eq 0) { $reasons.Add("build $i built nothing (no new .dll/.exe under bin\): $($b.project) $($b.args -join ' ')") }
  $buildRes += [pscustomobject]@{ project = $b.project; properties = $b.props; ok = $ok; new_outputs = $made.Count }
}

$testRes = @(); $j = 0; $tTotal = 0; $tPassed = 0; $tFailed = 0
foreach ($t in $tests) {
  $j++
  $rd = "$out/tests/$j"
  $head = "### test $j : dotnet test $($t.project) -c $c $($t.args -join ' ')"
  $lines = @(& dotnet test $t.project -c $c -nologo -tl:off @($t.args) --logger "trx;LogFilePrefix=t$j" --results-directory $rd 2>&1 | ForEach-Object { "$_" })
  $ok = ($LASTEXITCODE -eq 0)
  @($head) + $lines | Add-Content "$out/test.log"
  @($head) + $lines | Write-Host
  $total = 0; $executed = 0; $passed = 0; $failed = 0
  $trx = @(Get-ChildItem -Recurse -File -Filter *.trx -Path $rd -ErrorAction SilentlyContinue)
  foreach ($f in $trx) {
    $k = ([xml](Get-Content $f.FullName -Raw)).TestRun.ResultSummary.Counters
    $total += [int]$k.total; $executed += [int]$k.executed; $passed += [int]$k.passed; $failed += [int]$k.failed
  }
  if (-not $ok) { $reasons.Add("test $j failed: $($t.project) ($failed failed of $executed)") }
  elseif ($trx.Count -eq 0) { $reasons.Add("test $j wrote no test results (trx): $($t.project)") }
  elseif ($executed -eq 0) { $reasons.Add("test $j ran 0 tests: $($t.project)") }
  $tTotal += $executed; $tPassed += $passed; $tFailed += $failed
  $testRes += [pscustomobject]@{ project = $t.project; properties = $t.props; ok = ($ok -and $executed -gt 0); executed = $executed; passed = $passed; failed = $failed; trx = $trx.Count }
}

$warn = if (Test-Path "$out/build.log") { (Select-String -Path "$out/build.log" -Pattern ' warning ' | Measure-Object).Count } else { 0 }
$err = if (Test-Path "$out/build.log") { (Select-String -Path "$out/build.log" -Pattern ' error ' | Measure-Object).Count } else { 0 }
$dlls = @(Get-ChildItem -Recurse -Filter *.dll -Path . | Where-Object { $_.FullName -match "\\bin\\$c\\" -and $_.FullName -notmatch '\\tests?\\' } | ForEach-Object { $_.FullName.Substring($root.Length + 1) })
Get-ChildItem -Recurse -Directory -Path . | Where-Object { $_.FullName -match "\\bin\\$c$" -and $_.FullName -notmatch '\\tests?\\' } | ForEach-Object { Copy-Item -Recurse $_.FullName ("$out/bin/" + $_.Parent.Parent.Name) -Force }
if ($dlls.Count -eq 0 -and $builds.Count -gt 0) { $reasons.Add("no add-in output: 0 .dll under bin\$c\ outside test folders") }

$buildOk = ($builds.Count -gt 0) -and -not ($buildRes | Where-Object { -not $_.ok -or $_.new_outputs -eq 0 })
$testOk = if ($tests.Count -eq 0) { $null } else { -not ($testRes | Where-Object { -not $_.ok }) }
$pass = ($reasons.Count -eq 0)
[ordered]@{
  pass = $pass; build_ok = $buildOk; test_ok = $testOk; reasons = @($reasons)
  tests_executed = $tTotal; tests_passed = $tPassed; tests_failed = $tFailed
  warnings = $warn; errors = $err; outputs = @($dlls); builds = @($buildRes); tests = @($testRes)
} | ConvertTo-Json -Depth 6 | Set-Content "$out/summary.json"
Get-Content "$out/summary.json"
if (-not $pass) { exit 1 }
