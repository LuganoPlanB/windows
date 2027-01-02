# SPDX-License-Identifier: GPL-3.0-or-later
# SPDX-FileCopyrightText: Copyright (C) 2027 Denis Roio, Plan B foundation
#requires -Version 7.0
param([Parameter(Mandatory)][string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$release = Invoke-RestMethod https://api.github.com/repos/dyne/freej/releases/latest
$asset = @($release.assets | Where-Object name -Like 'freej-*-windows-x86_64-sdk.zip')
if ($asset.Count -ne 1 -or $asset[0].digest -notmatch '^sha256:[a-f0-9]{64}$') {
    throw "Expected one Windows x64 SDK with a SHA-256 digest in $($release.tag_name)."
}

$temp = [IO.Directory]::CreateTempSubdirectory('PlanB-FreeJ-')
try {
    $zip = Join-Path $temp.FullName $asset[0].name
    Write-Host "Staging $($asset[0].name) $($asset[0].digest)"
    Invoke-WebRequest $asset[0].browser_download_url -OutFile $zip
    if ("sha256:$((Get-FileHash $zip).Hash)" -ne $asset[0].digest) { throw 'FreeJ SDK digest mismatch.' }
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $temp.FullName)
    $sdk = Join-Path $temp.FullName ([IO.Path]::GetFileNameWithoutExtension($zip))
    foreach ($dll in 'freej.dll','SDL3.dll','frei0r-1/filter/sobel.dll') {
        if (!(Test-Path "$sdk/bin/$dll")) { throw "Missing FreeJ runtime file $dll" }
    }
    # Keep runtime dependencies isolated and retain bundled licenses and provenance.
    $destination = New-Item -ItemType Directory -Force -Path "$OutputDirectory/FreeJ"
    # FreeJ resolves builtin: filters relative to the host executable.
    Copy-Item "$sdk/bin/frei0r-1" -Destination $OutputDirectory -Recurse -Force
    Get-ChildItem $sdk -Exclude bin,include,lib,example.c,live.yaml,show.js |
        Copy-Item -Destination $destination.FullName -Recurse -Force
    $bin = New-Item -ItemType Directory -Force -Path "$($destination.FullName)/bin"
    Get-ChildItem "$sdk/bin" -Exclude frei0r-1 | Copy-Item -Destination $bin.FullName -Recurse -Force
} finally {
    $temp.Delete($true)
}
