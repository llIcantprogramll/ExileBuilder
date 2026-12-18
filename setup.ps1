#Requires -Version 5.1
<#
.SYNOPSIS
    Downloads the pinned Path of Building Community release into engine\PathOfBuilding.

.DESCRIPTION
    ExileBuilder runs PoB's own calculation engine, unmodified. This script fetches
    the release named in engine\pob-version.txt from GitHub. It's a large download
    (several hundred MB, mostly passive tree images) and only needs to run once,
    or again after the pinned version changes.

.PARAMETER Force
    Download again even if the pinned version is already present.

.PARAMETER SourceUrl
    Download the zip from somewhere else (a mirror, or a local test server).
#>
param([switch]$Force, [string]$SourceUrl)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is very slow with the progress bar on

$root = $PSScriptRoot
$version = (Get-Content (Join-Path $root 'engine\pob-version.txt') -Raw).Trim()
$dest = Join-Path $root 'engine\PathOfBuilding'
$marker = Join-Path $dest '.keystone-pob-version'

if (-not $Force -and (Test-Path $marker) -and ((Get-Content $marker -Raw).Trim() -eq $version)) {
    Write-Host "Path of Building $version is already set up in engine\PathOfBuilding."
    exit 0
}

$url = if ($SourceUrl) { $SourceUrl } else { "https://github.com/PathOfBuildingCommunity/PathOfBuilding/archive/refs/tags/$version.zip" }
$temp = Join-Path ([IO.Path]::GetTempPath()) ("exilebuilder-pob-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $temp | Out-Null

try {
    $zip = Join-Path $temp 'pob.zip'
    Write-Host "Downloading Path of Building $version from GitHub (several hundred MB, this can take a few minutes)..."
    $curl = Get-Command curl.exe -ErrorAction SilentlyContinue
    if ($curl) {
        & $curl.Source --fail --location --silent --show-error --output $zip $url
        if ($LASTEXITCODE -ne 0) { throw "Download failed (curl exit code $LASTEXITCODE)." }
    } else {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
    }

    Write-Host "Extracting..."
    $tar = Get-Command tar.exe -ErrorAction SilentlyContinue
    if ($tar) {
        & $tar.Source -xf $zip -C $temp
        if ($LASTEXITCODE -ne 0) { throw "Extraction failed (tar exit code $LASTEXITCODE)." }
    } else {
        Expand-Archive -Path $zip -DestinationPath $temp
    }

    $extracted = Get-ChildItem -Path $temp -Directory | Select-Object -First 1
    if (-not $extracted -or -not (Test-Path (Join-Path $extracted.FullName 'src\Launch.lua'))) {
        throw "The download doesn't look like Path of Building's source."
    }

    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    Move-Item -Path $extracted.FullName -Destination $dest
    Set-Content -Path $marker -Value $version -Encoding ASCII
    Write-Host "Done. Path of Building $version is in engine\PathOfBuilding."
}
finally {
    Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
}
