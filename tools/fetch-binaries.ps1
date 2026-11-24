<#
.SYNOPSIS
    Downloads pinned versions of Radiance and Accelerad into bin/radiance and bin/accelerad.

.DESCRIPTION
    The binaries are not committed to git (brief section 7). Versions and download URLs are pinned
    here in phase 1 (Radiance) and phase 5 (Accelerad, after checking its and NVIDIA OptiX's licence terms).
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

throw 'fetch-binaries.ps1 is not implemented yet. Radiance is pinned in phase 1, Accelerad in phase 5.'
