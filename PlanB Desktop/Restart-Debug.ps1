# SPDX-License-Identifier: GPL-3.0-or-later
# SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation

#requires -Version 7.0
<#
.SYNOPSIS
Gracefully stops, rebuilds, and launches the local Plan B Windows Debug build.
.DESCRIPTION
Use this from PowerShell for edits that require a restart. In Visual Studio,
set Plan B Windows as the startup project and press F5 with Debug | x64 selected.
Use Alt+F10 to apply supported C# edits. WPF XAML Hot Reload applies supported
XAML edits while debugging. Keep Explorer running and exit the installed copy
of Plan B Windows before launching from source.
#>
param()

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'PlanB Desktop/PlanB Desktop.csproj'
$exe = Join-Path $PSScriptRoot 'PlanB Desktop/bin/x64/Debug/net10.0-windows/win-x64/PlanBDesktop.exe'
$session = (Get-Process -Id $PID).SessionId

if (Test-Path -LiteralPath $exe -PathType Leaf) {
    $quit = Start-Process -FilePath $exe -ArgumentList '--quit' -Wait -PassThru -WindowStyle Hidden
    if ($quit.ExitCode -ne 0) {
        throw 'The Debug build did not shut down successfully.'
    }
}

$running = Get-Process -Name PlanBDesktop -ErrorAction SilentlyContinue |
    Where-Object SessionId -eq $session
if ($running) {
    throw 'Plan B Windows is still running. Use Exit Plan B Windows in its menu, then rerun this script.'
}

dotnet build $project -c Debug -p:Platform=x64 --nologo
if ($LASTEXITCODE -ne 0) {
    throw "Debug build failed (exit code $LASTEXITCODE)."
}

Start-Process -FilePath $exe -WorkingDirectory (Split-Path -LiteralPath $exe)
