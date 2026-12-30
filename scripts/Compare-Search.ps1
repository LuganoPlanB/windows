#requires -Version 7.4
# SPDX-License-Identifier: GPL-3.0-or-later
# SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ParentBin,
    [Parameter(Mandatory)][string]$CandidateBin,
    [Parameter(Mandatory)][string]$HostDll,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet(100, 500, 2000)][int[]]$Counts = @(100, 500, 2000),
    [ValidateRange(5, 50)][int]$Pairs = 5
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') { throw 'Windows x64 is required.' }
$bins = @{ parent = (Resolve-Path -LiteralPath $ParentBin).Path; candidate = (Resolve-Path -LiteralPath $CandidateBin).Path }
$hostPath = (Resolve-Path -LiteralPath $HostDll).Path
if ($bins.parent -eq $bins.candidate) { throw 'Parent and candidate must be separate reviewed production builds.' }
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a fresh output directory.' }
$output = (New-Item -ItemType Directory -Path $OutputDirectory).FullName
$sdk = & dotnet --version
if ($LASTEXITCODE -ne 0) { throw 'SDK inspection failed.' }
@{ sdk = $sdk; hostSha256 = (Get-FileHash -LiteralPath $hostPath).Hash; parent = $bins.parent; candidate = $bins.candidate; counts = $Counts; pairs = $Pairs; baselineRounds = 2 } |
    ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $output 'identity.json') -Encoding utf8
function Run-Workload([string]$side, [int]$count, [string]$id) {
    $receipt = Join-Path $output "$id.json"
    & dotnet $hostPath $bins[$side] "$count" $receipt *> (Join-Path $output "$id.log")
    $code = $LASTEXITCODE
    "$code" | Set-Content -LiteralPath (Join-Path $output "$id.exit")
    if ($code -ne 0) { throw "Workload failed: $id; inspect its retained log." }
    $value = Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json
    $expectedApi = if ($side -eq 'parent') { 'legacy-production-search' } else { 'production-app-search-session' }
    if ($value.status -ne 'passed' -or $value.workload -ne $expectedApi -or $value.count -ne $count -or $value.apartment -ne 'STA') { throw "Wrong candidate/API or incomplete workload: $id" }
    return $value
}
function Stats($values) {
    $ordered = @($values | Sort-Object)
    if ($ordered.Count -eq 0) { throw 'No measurement samples.' }
    $middle = [int][Math]::Floor($ordered.Count / 2)
    $median = if ($ordered.Count % 2 -eq 0) { ($ordered[$middle - 1] + $ordered[$middle]) / 2 } else { $ordered[$middle] }
    return @{ samples = $ordered.Count; median = $median; p95 = $ordered[[int][Math]::Ceiling($ordered.Count * .95) - 1]; min = $ordered[0]; max = $ordered[-1] }
}
$noise = @(); $comparisons = @()
foreach ($round in 1, 2) {
    foreach ($count in $Counts) {
        $rows = foreach ($run in 1..5) { Run-Workload 'parent' $count "baseline-$round-$count-$run" }
        $noise += @{ round = $round; count = $count; firstOpenMs = Stats $rows.programs.firstOpen.milliseconds; coldDescriptorMs = Stats $rows.coldPreparationAndFirstQuery.milliseconds }
    }
}
foreach ($count in $Counts) {
    $sides = @{ parent = [Collections.Generic.List[object]]::new(); candidate = [Collections.Generic.List[object]]::new() }
    foreach ($pair in 1..$Pairs) {
        $order = if ($pair % 2) { @('parent', 'candidate') } else { @('candidate', 'parent') }
        $current = @{}
        foreach ($side in $order) { $current[$side] = Run-Workload $side $count "pair-$count-$pair-$side"; $sides[$side].Add($current[$side]) }
        if ($current.parent.warm.Count -ne 100 -or $current.candidate.warm.Count -ne 100 -or $current.parent.files.warm.Count -ne 75 -or $current.candidate.files.warm.Count -ne 75) { throw 'Incomplete sample coverage.' }
        for ($i = 0; $i -lt 100; $i++) {
            $a = $current.parent.warm[$i]; $b = $current.candidate.warm[$i]
            if ($a.query -ne $b.query -or $a.resultDigest -ne $b.resultDigest -or $a.resultCount -ne $b.resultCount) { throw "App result oracle mismatch: $count/$pair/$i" }
            if ($b.preparations -ne 0 -or $b.scans -ne 0 -or $b.notifications -ne 0) { throw "Warm candidate performed work outside cached query: $count/$pair/$i" }
        }
        for ($i = 0; $i -lt 75; $i++) {
            $a = $current.parent.files.warm[$i]; $b = $current.candidate.files.warm[$i]
            if ($a.limit -ne $b.limit -or $a.resultDigest -ne $b.resultDigest -or $a.resultCount -ne $b.resultCount -or $a.hasMore -ne $b.hasMore) { throw "File result oracle mismatch: $count/$pair/$i" }
        }
        foreach ($check in @('ordinal-query-keeps-current-profile-peer', 'production-menu-dispatch-keeps-action-reference', 'empty-search-removes-cached-peers')) {
            if ($check -notin $current.parent.programs.checks -or $check -notin $current.candidate.programs.checks) { throw "Missing shared launch/result check: $check" }
        }
    }
    foreach ($side in 'parent', 'candidate') {
        $rows = $sides[$side]
        $warm = foreach ($query in 'Code', 'Code (2)', 'Synthetic', 'No such application') {
            $values = @($rows.warm | Where-Object query -eq $query)
            @{ query = $query; milliseconds = Stats $values.measured.milliseconds; staBytes = Stats $values.measured.uiThreadAllocatedBytes; notifications = Stats $values.notifications; preparations = Stats $values.preparations; scans = Stats $values.scans }
        }
        $file = foreach ($limit in 8, 40, 72) { $values = @($rows.files.warm | Where-Object limit -eq $limit); @{ limit = $limit; milliseconds = Stats $values.measured.milliseconds; staBytes = Stats $values.measured.uiThreadAllocatedBytes } }
        $comparisons += @{ count = $count; side = $side; pairs = $Pairs; warmApp = $warm; warmFile = $file;
            firstOpenMs = Stats $rows.programs.firstOpen.milliseconds; reopenMs = Stats $rows.programs.reopenRefresh.milliseconds;
            coldDescriptorMs = Stats $rows.coldPreparationAndFirstQuery.milliseconds; coldFileBuildMs = Stats $rows.files.coldBuild.milliseconds }
    }
}
@{ status = 'passed'; equivalence = 'All ordered app/file results and shared dispatch checks match; candidate warm scans/preparations/notifications are zero.'; noise = $noise; comparisons = $comparisons;
    limits = 'No adoption decision. Inspect gains against noise and cold/small/file regressions; extend noisy cases. Physical UI and full verification are independent gates.' } |
    ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $output 'summary.json') -Encoding utf8
'Comparison complete; inspect summary.json and retained raw receipts before adoption.'
