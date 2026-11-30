<#
.SYNOPSIS
    Downloads pinned Radiance and optionally a separate local Accelerad installation.

.DESCRIPTION
    The binaries are not committed to git (brief section 7). Each download is checked against a pinned
    SHA256. Accelerad is extracted from the upstream installer without registering a system installation.
    Its runtime and licence stay under LOCALAPPDATA, outside the add-in package.

.PARAMETER Force
    Re-download even if the target folder already exists.

.PARAMETER Accelerad
    Also prepare the opt-in Accelerad 0.7 beta runtime for the current Windows user.

.PARAMETER SevenZipExecutable
    Full 7-Zip console executable (7z.exe) for extracting the upstream NSIS installer.

.PARAMETER AcceleradInstaller
    Optional local copy of the pinned Accelerad installer, checked against the same SHA256.
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [switch]$Accelerad,
    [string]$SevenZipExecutable = (Join-Path $env:ProgramFiles '7-Zip\7z.exe'),
    [string]$AcceleradInstaller
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repoRoot = Split-Path -Parent $PSScriptRoot
$binRoot = Join-Path $repoRoot 'bin'

# Radiance 6.0.3, official LBNL release (https://github.com/LBNL-ETA/Radiance/releases/tag/rad6R0P3)
$radiance = @{
    Name    = 'Radiance 6.0.3'
    Url     = 'https://github.com/LBNL-ETA/Radiance/releases/download/rad6R0P3/Radiance_84f888ec_Windows.zip'
    Sha256  = '765bd4e19a09c9256d798963b0e6fd714628a2d8a6ea811978144c988515f110'
    Target  = Join-Path $binRoot 'radiance'
    # File that must exist below the target after install
    Marker  = 'bin\rcontrib.exe'
}

function Install-Package($pkg) {
    $marker = Join-Path $pkg.Target $pkg.Marker
    if ((Test-Path $marker) -and -not $Force) {
        Write-Host "$($pkg.Name): already installed in $($pkg.Target)"
        return
    }

    $tmp = Join-Path ([System.IO.Path]::GetTempPath()) ("qd-fetch-" + [guid]::NewGuid())
    New-Item -ItemType Directory -Path $tmp | Out-Null
    try {
        $zip = Join-Path $tmp 'package.zip'
        Write-Host "$($pkg.Name): downloading $($pkg.Url)"
        Invoke-WebRequest -Uri $pkg.Url -OutFile $zip -UseBasicParsing

        $hash = (Get-FileHash -Path $zip -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($hash -ne $pkg.Sha256) {
            throw "$($pkg.Name): SHA256 mismatch. Expected $($pkg.Sha256), got $hash."
        }

        $extract = Join-Path $tmp 'x'
        Expand-Archive -Path $zip -DestinationPath $extract

        # The archive may wrap the install in one or more folders: find the folder holding the marker file.
        $found = Get-ChildItem -Path $extract -Recurse -File -Filter (Split-Path $pkg.Marker -Leaf) |
            Where-Object { $_.FullName.EndsWith($pkg.Marker, [System.StringComparison]::OrdinalIgnoreCase) } |
            Select-Object -First 1
        if (-not $found) { throw "$($pkg.Name): $($pkg.Marker) not found in archive." }
        $root = $found.FullName.Substring(0, $found.FullName.Length - $pkg.Marker.Length).TrimEnd('\')

        if (Test-Path $pkg.Target) { Remove-Item -Recurse -Force $pkg.Target }
        New-Item -ItemType Directory -Path (Split-Path $pkg.Target) -Force | Out-Null
        Move-Item -Path $root -Destination $pkg.Target
        Write-Host "$($pkg.Name): installed in $($pkg.Target)"
    }
    finally {
        Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
    }
}

Install-Package $radiance


if ($Accelerad) {
    $install = Join-Path $env:LOCALAPPDATA 'QuickDaylight\accelerad'
    $exeMarker = 'bin\accelerad_rcontrib.exe'
    $ptxMarker = 'lib\rcontrib.ptx'
    if ((Test-Path -LiteralPath (Join-Path $install $exeMarker)) -and
        (Test-Path -LiteralPath (Join-Path $install $ptxMarker)) -and -not $Force) {
        Write-Host "Accelerad: already installed in $install"
        return
    }

    if (-not (Test-Path -LiteralPath $SevenZipExecutable -PathType Leaf)) {
        throw 'Supply -SevenZipExecutable pointing to the full 7z.exe, which supports NSIS extraction.'
    }

    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    $staging = Join-Path $tempRoot ('quickdaylight-accelerad-' + [Guid]::NewGuid().ToString('N'))
    $package = Join-Path $staging 'Accelerad_07_beta_win64.exe'
    $payload = Join-Path $staging 'payload'
    New-Item -ItemType Directory -Path $staging | Out-Null
    try {
        $url = 'https://github.com/nljones/Accelerad/releases/download/Accelerad_07_beta/Accelerad_07_beta_win64.exe'
        $expected = '5341fb91e5b534285baeef4472217a5ec50080707d02dc73234940912fc20bf3'
        if ($AcceleradInstaller) {
            Copy-Item -LiteralPath $AcceleradInstaller -Destination $package
        }
        else {
            Invoke-WebRequest -Uri $url -OutFile $package
        }
        $actual = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash
        if ($actual -ne $expected) { throw "Accelerad checksum mismatch. Expected $expected, got $actual." }

        & $SevenZipExecutable x $package "-o$payload" -y | Out-Null
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $payload $exeMarker)) -or
            -not (Test-Path -LiteralPath (Join-Path $payload $ptxMarker))) {
            throw 'The upstream Accelerad package could not be extracted.'
        }

        New-Item -ItemType Directory -Force -Path $install | Out-Null
        foreach ($entry in 'bin', 'lib', 'Accelerad_EULA.rtf', 'README.pdf') {
            Copy-Item -LiteralPath (Join-Path $payload $entry) -Destination $install -Recurse -Force
        }
        Write-Host "Accelerad: installed separately in $install"
    }
    finally {
        $resolved = (Resolve-Path -LiteralPath $staging).Path
        if ($resolved.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -and
            (Split-Path $resolved -Leaf).StartsWith('quickdaylight-accelerad-', [StringComparison]::Ordinal)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
