<#
.SYNOPSIS
    Removes the Legion Lighting Profiles package registration.

.DESCRIPTION
    Stops the app and removes the sparse package that Install-LegionLightingProfiles.ps1
    registered for your user account. The folder with the app, its profiles and its log is
    left alone; delete it yourself if you no longer want it. The "CN=LegionDynamicLighting Local"
    certificate is also left alone, because the driver uses it; Uninstall-LegionDynamicLighting.ps1
    removes it.

        powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionLightingProfiles.ps1

.PARAMETER Yes
    Do not ask for confirmation.
#>
[CmdletBinding()]
param(
    [switch]$Yes
)

Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'

$PackageName = 'LegionLightingProfiles'

function Write-Step([string]$Text)    { Write-Host "`n==> $Text" -ForegroundColor Cyan }
function Write-Pass([string]$Text)    { Write-Host "    [ OK ] $Text" -ForegroundColor Green }
function Write-Fail([string]$Text)    { Write-Host "    [FAIL] $Text" -ForegroundColor Red }

$package = Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue
if ($null -eq $package) {
    Write-Pass 'Legion Lighting Profiles is not registered; nothing to do'
    exit 0
}

if (-not $Yes) {
    $answer = Read-Host "Type YES to remove $($package.PackageFullName)"
    if ($answer -cne 'YES') {
        Write-Host 'Cancelled. Nothing has been changed.'
        exit 1
    }
}

try {
    Write-Step 'Removing Legion Lighting Profiles'
    Get-Process -Name $PackageName -ErrorAction SilentlyContinue | Stop-Process -Force
    Remove-AppxPackage -Package $package.PackageFullName
    Write-Pass "Removed $($package.PackageFullName)"
} catch {
    Write-Fail "Could not remove the package: $($_.Exception.Message)"
    exit 1
}
Write-Host '    The app folder and its profiles were left in place.'
exit 0
