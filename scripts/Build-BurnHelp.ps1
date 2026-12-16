[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectFile = Join-Path $repoRoot "Help\BurnGuide\MystralBurnGuide.hhp"
$outputDir = Join-Path $repoRoot "Resources\Help"
$outputFile = Join-Path $outputDir "MystralBurnGuide.chm"

$hhcCandidates = @(
    "${env:ProgramFiles(x86)}\HTML Help Workshop\hhc.exe",
    "$env:ProgramFiles\HTML Help Workshop\hhc.exe"
)
$hhc = $hhcCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $hhc) {
    $cmd = Get-Command hhc.exe -ErrorAction SilentlyContinue
    if ($cmd) {
        $hhc = $cmd.Source
    }
}

if (-not $hhc) {
    throw "HTML Help Workshop (hhc.exe) was not found. Install Microsoft HTML Help Workshop to rebuild MystralBurnGuide.chm."
}

New-Item -ItemType Directory -Path $outputDir -Force | Out-Null
if (Test-Path $outputFile) {
    Remove-Item -Path $outputFile -Force
}

Write-Host "Compiling $projectFile using $hhc..."
$output = & $hhc $projectFile 2>&1
$exitCode = $LASTEXITCODE
$output | ForEach-Object { Write-Host $_ }

# hhc.exe returns 1 on success and 0 on failure.
if ($exitCode -ne 1 -or -not (Test-Path $outputFile) -or (Get-Item $outputFile).Length -le 0) {
    throw "Failed to compile $outputFile (hhc.exe exit code: $exitCode)."
}

$sizeKb = [math]::Round((Get-Item $outputFile).Length / 1KB, 1)
Write-Host "Built $outputFile ($sizeKb KB)."
