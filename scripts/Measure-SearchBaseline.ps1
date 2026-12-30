# SPDX-License-Identifier: GPL-3.0-or-later
# SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ProductionBin,
    [Parameter(Mandatory)][string]$HostDll,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateRange(1, 50)][int]$Runs = 5,
    [ValidateRange(1, 2)][int]$Rounds = 2
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows -or [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Windows x64 PowerShell is required.'
}
$production = (Resolve-Path -LiteralPath $ProductionBin).Path
$hostPath = (Resolve-Path -LiteralPath $HostDll).Path
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a fresh output directory.' }
$output = New-Item -ItemType Directory -Path $OutputDirectory
for ($round = 1; $round -le $Rounds; $round++) {
    foreach ($count in @(100, 500, 2000)) {
        for ($run = 1; $run -le $Runs; $run++) {
            $receipt = Join-Path $output.FullName "round-$round-count-$count-run-$run.json"
            & dotnet $hostPath $production "$count" $receipt
            if ($LASTEXITCODE -ne 0) { throw "Search workload failed: round=$round count=$count run=$run exit=$LASTEXITCODE" }
        }
    }
}
$samples = Get-ChildItem -LiteralPath $output.FullName -Filter '*.json' | ForEach-Object {
    $round = [int]([regex]::Match($_.Name, '^round-(\d+)-').Groups[1].Value)
    $receipt = Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json
    foreach ($sample in $receipt.warm) {
        [pscustomobject]@{ Round = $round; Kind = 'app-query'; Count = $receipt.count; Query = $sample.query; Milliseconds = $sample.measured.milliseconds; Bytes = $sample.measured.uiThreadAllocatedBytes; Notifications = $sample.notifications }
    }
    foreach ($sample in $receipt.files.warm) {
        [pscustomobject]@{ Round = $round; Kind = 'file-query'; Count = $receipt.count; Query = "limit-$($sample.limit)"; Milliseconds = $sample.measured.milliseconds; Bytes = $sample.measured.uiThreadAllocatedBytes; Notifications = $null }
    }
    foreach ($phase in @(
        @{ Kind = 'app-descriptor-cold'; Value = $receipt.coldPreparationAndFirstQuery },
        @{ Kind = 'file-build'; Value = $receipt.files.coldBuild },
        @{ Kind = 'programs-first-open'; Value = $receipt.programs.firstOpen },
        @{ Kind = 'programs-reopen-refresh'; Value = $receipt.programs.reopenRefresh }
    )) {
        [pscustomobject]@{ Round = $round; Kind = $phase.Kind; Count = $receipt.count; Query = ''; Milliseconds = $phase.Value.milliseconds; Bytes = $phase.Value.uiThreadAllocatedBytes; Notifications = $null }
    }
}
$summary = $samples | Group-Object Round, Kind, Count, Query | ForEach-Object {
    $ordered = @($_.Group.Milliseconds | Sort-Object)
    $middle = [int][Math]::Floor($ordered.Count / 2)
    $median = if ($ordered.Count % 2 -eq 0) { ($ordered[$middle - 1] + $ordered[$middle]) / 2 } else { $ordered[$middle] }
    [pscustomobject]@{ Group = $_.Name; Samples = $ordered.Count; MedianMs = $median; P95Ms = $ordered[[int][Math]::Ceiling($ordered.Count * 0.95) - 1]; MeanBytes = ($_.Group.Bytes | Measure-Object -Average).Average; MeanNotifications = ($_.Group.Notifications | Measure-Object -Average).Average }
}
$summary | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $output.FullName 'summary.json') -Encoding utf8
$summary | Format-Table
