<#
.SYNOPSIS
Prepare a native FreeJ show from the primary display or a supplied PNG.
#>
param([string]$Image, [ValidateSet('Prepare','PrepareLive','Preview','Render','Play')]$Mode='Prepare',
      [ValidateRange(1,120)][int]$Fps=30, [string]$Output, [switch]$ShowFps,
      [switch]$FullQuality, [switch]$ReducedQuality, [string]$FrameStats,
      [ValidateSet('auto','off','vulkan','direct3d12','direct3d11')][string]$Gpu='auto')
$ErrorActionPreference='Stop'
if ($FullQuality -and $ReducedQuality) { throw 'Choose only one playback quality override.' }

<# Select full-size artwork only after FreeJ verifies a GPU draw. #>
function Test-TouchGpu([string]$FreeJ, [string]$Driver) {
    if ($Driver -eq 'off') { return $false }
    $report=(& $FreeJ "--gpu=$Driver" --gpu-info | Out-String)
    return ($LASTEXITCODE -eq 0 -and $report -match '\bdraw=verified\b' -and $report -match '\bused=gpu\b')
}

<# Cache one FreeJ frame for this capture and installed Sobel implementation. #>
function Update-TouchEdges([string]$FreeJ, [int]$Width, [int]$Height) {
    $dll=Join-Path (Split-Path $FreeJ) 'frei0r-1/filter/sobel.dll'
    $plugin=(Get-FileHash -LiteralPath $dll).Hash.ToLowerInvariant()
    $key="$( (Get-FileHash desktop.png).Hash )-$plugin"
    if ((Test-Path touch-edges.png) -and (Test-Path touch-edges.key) -and
        (Get-Content touch-edges.key -First 1) -eq $key) { return }

    # FreeJ requires fresh output names. Publish only a completed frame.
    $stem="touch-$([guid]::NewGuid())"
    try {
        & $FreeJ edit create "$stem.yaml" --video desktop.png --duration 1/25 --fps 25 --size $Width $Height | Out-Null
        if ($LASTEXITCODE) { throw 'FreeJ could not prepare the desktop still.' }
        @"
effects:
  - id: outlines
    plugin: "directory:$plugin"
    bypass: false
    parameters: {}
"@ | Add-Content "$stem.yaml" -Encoding ascii
        & $FreeJ edit frame "$stem.yaml" --frame 0 --alpha straight -o "$stem.png" | Out-Null
        if ($LASTEXITCODE) { throw 'FreeJ could not render the Sobel still.' }
        Move-Item -LiteralPath "$stem.png" -Destination touch-edges.png -Force
        Set-Content touch-edges.key $key -Encoding ascii
    } finally {
        Remove-Item -LiteralPath "$stem.yaml","$stem.png" -ErrorAction SilentlyContinue
    }
}

Add-Type -AssemblyName System.Windows.Forms
if ($Image) {
    $imagePath=(Resolve-Path -LiteralPath $Image).Path
    $source=[Drawing.Bitmap]::new($imagePath)
    try { $bitmap=[Drawing.Bitmap]::new($source) } finally { $source.Dispose() }
} else {
    if (-not ('PlanBDisplay' -as [type])) {
        Add-Type 'using System.Runtime.InteropServices; public class PlanBDisplay { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }'
    }
    [void][PlanBDisplay]::SetProcessDPIAware()
    $size=[Windows.Forms.Screen]::PrimaryScreen.Bounds.Size
    $bitmap=[Drawing.Bitmap]::new($size.Width,$size.Height)
    $graphics=[Drawing.Graphics]::FromImage($bitmap)
    try { $graphics.CopyFromScreen(0,0,0,0,$size) } finally { $graphics.Dispose() }
}
Push-Location $PSScriptRoot
try {
    $w=$bitmap.Width
    $h=$bitmap.Height
    if ($h -le 64) { throw 'The screenshot needs more than 64 rows.' }
    if (!$Image -or $imagePath -ne (Join-Path $PSScriptRoot 'desktop.png')) {
        $bitmap.Save("$PSScriptRoot/desktop.png",[Drawing.Imaging.ImageFormat]::Png)
    }
    $live=$Mode -in 'Play','PrepareLive'
    $draft=$false
    $freej=Get-ItemPropertyValue 'HKCU:\Software\Dyne\FreeJ' -Name Executable -ErrorAction SilentlyContinue
    if (!$freej) { $freej="$env:LOCALAPPDATA\Programs\FreeJ\bin\freej.exe" }
    if ($live) {
        $draft=$ReducedQuality -or (!$FullQuality -and !(Test-TouchGpu $freej $Gpu))
        if (!$draft) {
            try { Update-TouchEdges $freej $w $h }
            catch {
                if ($FullQuality) { throw }
                Write-Warning "Using reduced quality. $($_.Exception.Message)"
                $draft=$true
            }
        }
        if ($draft) { Write-Host 'Touch quality=reduced' }
        else { Write-Host 'Touch quality=full' }
    }
    if ($draft) {
        # Reduce the animated Sobel layer only. FreeJ analyzes the original capture.
        $scale=[Math]::Min(1.0,384.0/[Math]::Max($w,$h))
        # The Windows frei0r chain requires dimensions divisible by eight.
        $sw=8*[Math]::Max(1,[int]($w*$scale/8))
        $sh=8*[Math]::Max(1,[int]($h*$scale/8))
        $small=[Drawing.Bitmap]::new($bitmap,$sw,$sh)
        try { $small.Save("$PSScriptRoot/analysis.png",[Drawing.Imaging.ImageFormat]::Png) }
        finally { $small.Dispose() }
    }
    $code=Get-Content -Raw splash.js
    $settings="const fps=$Fps, live=$([int]$live), draft=$([int]$draft), showFps=$([int]$ShowFps.IsPresent);"
    $scriptFile=if ($live) { "live.js" } else { "show.js" }
    "$settings`n$code" | Set-Content $scriptFile -Encoding ascii
    if ($Mode -in 'Prepare','PrepareLive') { return }
    $prefix=@()
    if ($FrameStats) { $prefix+="--frame-stats=$FrameStats" }
    $prefix+="--gpu=$Gpu"
    $options='--show','show.js','--size',$w,$h,'--fps',$Fps
    switch ($Mode) {
        Play { & $freej @prefix --pacing=deadline -j live.js }
        Preview {
            if (!$Output) { $Output='preview.png' }
            $frames=0,1.2,2.4,3.5,4.5,5.5,6.6,7.5,8.5,9.6,10 | ForEach-Object {
                [Math]::Min([int]($_*$Fps),10*$Fps-1)
            } | Select-Object -Unique
            & $freej @prefix edit preview @options --frames ($frames -join ',') -o $Output
        }
        Render {
            if (!$Output) { $Output='PlanB.mkv' }
            & $freej @prefix edit render @options --duration 10 -o $Output
        }
    }
    if ($LASTEXITCODE) { throw "FreeJ exited with code $LASTEXITCODE" }
} finally { $bitmap.Dispose(); Pop-Location }
