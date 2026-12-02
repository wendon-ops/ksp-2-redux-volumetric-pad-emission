# Builds the mod against your real game files and assembles dist\VolumetricPadSteam.
# Usage:  .\build.ps1 -GameDir "C:\path\to\Redux install" [-Install]
param(
  [string]$GameDir = $env:KSP2_DIR,
  [switch]$Install
)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

if (-not $GameDir) {
  $guesses = @(
    "C:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program 2",
    "C:\Program Files\Steam\steamapps\common\Kerbal Space Program 2"
  )
  foreach ($g in $guesses) { if (Test-Path "$g\KSP2_x64_Data\Managed") { $GameDir = $g; break } }
}
if (-not $GameDir -or -not (Test-Path "$GameDir\KSP2_x64_Data\Managed")) {
  throw "Pass the folder that contains KSP2_x64.exe (your Redux install): .\build.ps1 -GameDir 'D:\Games\KSP2 Redux'"
}

if (Test-Path build) { Remove-Item build -Recurse -Force }
$out = "dist\VolumetricPadSteam"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null

dotnet build src\VolumetricPadSteam.csproj -c Release -o build "-p:KSP2Dir=$GameDir"
if ($LASTEXITCODE -ne 0) { throw "build failed" }

Copy-Item build\VolumetricPadSteam.dll, mod\swinfo.json, mod\config.json $out
Write-Host "Built $out"

if ($Install) {
  $dest = Join-Path $GameDir "mods\VolumetricPadSteam"
  $keep = $null
  if (Test-Path "$dest\config.json") { $keep = Get-Content "$dest\config.json" -Raw }   # keep your tweaks
  New-Item -ItemType Directory -Force $dest | Out-Null
  Copy-Item "$out\*" $dest -Force
  if ($keep) { Set-Content "$dest\config.json" $keep }
  Write-Host "Installed to $dest"
}
