<#
.SYNOPSIS
    Builds KuLT and produces a ready-to-publish release folder, zip and checksum.

.DESCRIPTION
    The release number comes from <Version> in Directory.Build.props, so this script and the
    application always agree. The release folder is written under dist\KuLT-win-x64-v<version>;
    no other version already in dist is touched.

    Per-user files are never published: settings.json and the log folder are left out, and
    nklibs.db ships empty on purpose (every user supplies their own key database).

.PARAMETER Force
    Replace an existing release folder of the same version.

.PARAMETER DistRoot
    Output root. Defaults to <repo>\dist. Used to validate the script without writing to dist.

.EXAMPLE
    .\scripts\Release.ps1
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [string]$DistRoot
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($DistRoot)) {
    $DistRoot = Join-Path $repoRoot 'dist'
}

# 1. Release number: single source of truth.
[xml]$buildProps = Get-Content -LiteralPath (Join-Path $repoRoot 'Directory.Build.props')
$version = @($buildProps.Project.PropertyGroup | ForEach-Object { $_.Version } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($version)) {
    throw 'No <Version> entry found in Directory.Build.props'
}

Write-Host "Release version: $version"

# 2. Build.
Push-Location $repoRoot
try {
    dotnet build 'KLT.slnx' -c Release
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE"
    }
}
finally {
    Pop-Location
}

# 3. The executable must carry the version being published.
$sourceDir = Join-Path $repoRoot 'bin\Release'
$exePath = Join-Path $sourceDir 'KuLT.exe'
if (-not (Test-Path -LiteralPath $exePath)) {
    throw "Missing build output: $exePath"
}

$productVersion = (Get-Item -LiteralPath $exePath).VersionInfo.ProductVersion
if ($productVersion -ne $version) {
    throw "KuLT.exe reports version '$productVersion' but Directory.Build.props says '$version'."
}

# 4. Target folder for this version only.
$releaseName = "KuLT-win-x64-v$version"
if (-not (Test-Path -LiteralPath $DistRoot)) {
    New-Item -ItemType Directory -Path $DistRoot -Force | Out-Null
}

$releaseDir = Join-Path $DistRoot $releaseName
if (Test-Path -LiteralPath $releaseDir) {
    if (-not $Force) {
        throw "$releaseDir already exists. Use -Force to replace it."
    }
    Remove-Item -LiteralPath $releaseDir -Recurse -Force
}

New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

# 5. Copy the build, leaving out files that belong to a user.
$excluded = @('settings.json', 'crash.log', 'logs')
Get-ChildItem -LiteralPath $sourceDir -Force |
    Where-Object { $excluded -notcontains $_.Name } |
    Copy-Item -Destination $releaseDir -Recurse -Force

# The key database ships empty on purpose: every user supplies their own.
$dbPath = Join-Path $releaseDir 'nklibs.db'
if (Test-Path -LiteralPath $dbPath) {
    $dbLength = (Get-Item -LiteralPath $dbPath).Length
    if ($dbLength -ne 0) {
        throw "nklibs.db must ship empty, found $dbLength bytes."
    }
}

# 6. Zip and checksum.
$zipPath = Join-Path $DistRoot "$releaseName.zip"
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}

Compress-Archive -Path (Join-Path $releaseDir '*') -DestinationPath $zipPath -CompressionLevel Optimal

$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
$sumsPath = Join-Path $DistRoot "SHA256SUMS-v$version.txt"
"$hash  $releaseName.zip" | Set-Content -LiteralPath $sumsPath -Encoding ASCII

Write-Host ''
Write-Host "Release folder : $releaseDir"
Write-Host "Archive        : $zipPath"
Write-Host "Checksum       : $sumsPath"
Write-Host "SHA256         : $hash"
