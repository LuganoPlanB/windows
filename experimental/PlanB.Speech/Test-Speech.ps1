# SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
# SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

# Register a loose development package for the current Windows user.
[CmdletBinding()]
param([switch]$InstallModel)
$ErrorActionPreference = 'Stop'
if ([Environment]::OSVersion.Version.Build -lt 26100) { throw 'Windows 11 24H2 or later required.' }
$project = Join-Path $PSScriptRoot 'PlanB.Speech.csproj'
$output = Join-Path $PSScriptRoot 'bin/DevelopmentPackage'
$existing = Get-AppxPackage -Name PlanB.Speech.Experimental
if ($existing -and $existing.InstallLocation -ne $output) { throw 'Another copy is registered. Remove it first.' }
dotnet publish $project -c Release --self-contained -p:RestoreLockedMode=true -o $output
if ($LASTEXITCODE) { throw 'Speech build failed.' }
Copy-Item "$PSScriptRoot/AppxManifest.xml" $output
Copy-Item "$PSScriptRoot/../../PlanB Desktop/PlanB Desktop/Resources/Welcome/planBIcon.png" "$output/Logo.png"
Add-AppxPackage -Register "$output/AppxManifest.xml"
$aliasPath = "$env:LOCALAPPDATA/Microsoft/WindowsApps/PlanB.Speech.exe"
if ($InstallModel) { & $aliasPath --install-model }
else { & $aliasPath --status }
if ($LASTEXITCODE) { throw 'Speech model check failed.' }
