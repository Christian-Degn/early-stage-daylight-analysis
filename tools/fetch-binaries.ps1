<#
.SYNOPSIS
    Downloads pinned versions of Radiance (and later Accelerad) into bin/radiance and bin/accelerad.

.DESCRIPTION
    The binaries are not committed to git (brief section 7). Each download is checked against a pinned
    SHA256. Accelerad is added in phase 5, after checking its and NVIDIA OptiX's licence terms.

.PARAMETER Force
    Re-download even if the target folder already exists.
#>
[CmdletBinding()]
param(
    [switch]$Force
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
