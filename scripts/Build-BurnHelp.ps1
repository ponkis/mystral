[CmdletBinding()]
param(
    [ValidateSet("Burn", "Download")]
    [string]$Guide = "Burn"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$name = "Mystral${Guide}Guide"
$projectFile = Join-Path $repoRoot "Help\${Guide}Guide\$name.hhp"
$outputDir = Join-Path $repoRoot "Resources\Help"
$outputFile = Join-Path $outputDir "$name.chm"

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
    throw "HTML Help Workshop (hhc.exe) was not found. Install Microsoft HTML Help Workshop to rebuild $name.chm."
}

New-Item -ItemType Directory -Path $outputDir -Force | Out-Null
if (Test-Path $outputFile) {
    Remove-Item -Path $outputFile -Force
}

Write-Host "Compiling $projectFile using $hhc..."
$compiler = Start-Process -FilePath $hhc -ArgumentList ('"' + $projectFile + '"') -PassThru -Wait -WindowStyle Hidden
$exitCode = $compiler.ExitCode

# hhc.exe returns 1 on success and 0 on failure.
if ($exitCode -ne 1 -or -not (Test-Path $outputFile) -or (Get-Item $outputFile).Length -le 0) {
    throw "Failed to compile $outputFile (hhc.exe exit code: $exitCode)."
}

$sizeKb = [math]::Round((Get-Item $outputFile).Length / 1KB, 1)
Write-Host "Built $outputFile ($sizeKb KB)."
