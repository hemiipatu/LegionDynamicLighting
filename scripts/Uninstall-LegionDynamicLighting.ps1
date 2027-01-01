<#
.SYNOPSIS
    Removes everything the LegionDynamicLighting installer adds.

.DESCRIPTION
    Finds and removes, after asking you to type YES:

      - the device(s) with hardware ID root\LegionDynamicLighting
      - the LegionDynamicLighting driver package(s) in the Windows driver store
      - the "CN=LegionDynamicLighting Local" certificate from the machine's Trusted Root and
        Trusted Publishers stores and from your personal stores, with its private key

    It also removes leftovers from the project's earlier name, LegionLampArray. It works out what
    to remove by looking, so it also cleans up after a manual or half-finished installation.

    Removing devices, driver packages or machine-wide certificates needs an administrator
    PowerShell. Run it like this, so Windows does not block the downloaded script:

        powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionDynamicLighting.ps1

.PARAMETER CheckOnly
    List what would be removed, without removing anything. Works without administrator rights.

.PARAMETER Yes
    Do not ask for confirmation.
#>
[CmdletBinding()]
param(
    [switch]$CheckOnly,
    [switch]$Yes
)

Set-StrictMode -Version 3
$ErrorActionPreference = 'Stop'

$HardwareIds  = @('root\LegionDynamicLighting', 'root\LegionLampArray')
$Subjects     = @('CN=LegionDynamicLighting Local', 'CN=LegionLampArray Local')
$CatalogMatch = '^\s*CatalogFile\s*=\s*Legion(DynamicLighting|LampArray)\.cat\s*$'
$CertStores   = @('LocalMachine\Root', 'LocalMachine\TrustedPublisher',
                  'CurrentUser\My', 'CurrentUser\CA', 'CurrentUser\Root', 'CurrentUser\TrustedPublisher')

function Write-Step([string]$Text) { Write-Host "`n==> $Text" -ForegroundColor Cyan }
function Write-Pass([string]$Text) { Write-Host "    [ OK ] $Text" -ForegroundColor Green }
function Write-Fail([string]$Text) { Write-Host "    [FAIL] $Text" -ForegroundColor Red }
function Write-Note([string]$Text) { Write-Host "    [NOTE] $Text" -ForegroundColor Yellow }

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    return (New-Object Security.Principal.WindowsPrincipal $identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Find-Leftovers {
    $devices = @(Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object {
        $ids = @($_.HardwareID)
        @($HardwareIds | Where-Object { $ids -contains $_ }).Count -gt 0
    })

    # Driver store copies are renamed oemNN.inf; recognise ours by its catalog file name.
    $packages = @(Get-ChildItem -Path (Join-Path $env:windir 'INF\oem*.inf') -ErrorAction SilentlyContinue | Where-Object {
        Select-String -LiteralPath $_.FullName -Pattern $CatalogMatch -Quiet
    })

    $certificates = @(foreach ($store in $CertStores) {
        Get-ChildItem -Path "Cert:\$store" -ErrorAction SilentlyContinue |
            Where-Object { $Subjects -contains $_.Subject } |
            ForEach-Object { [pscustomobject]@{ Store = $store; Thumbprint = $_.Thumbprint; Path = "Cert:\$store\$($_.Thumbprint)" } }
    })

    return [pscustomobject]@{ Devices = $devices; Packages = $packages; Certificates = $certificates }
}

function Show-Leftovers($Found) {
    foreach ($device in $Found.Devices) { Write-Host "    Device:      $($device.InstanceId) ($($device.Status))" }
    foreach ($package in $Found.Packages) { Write-Host "    Driver:      $($package.Name) in the driver store" }
    foreach ($cert in $Found.Certificates) { Write-Host "    Certificate: $($cert.Store) $($cert.Thumbprint)" }
}

function Get-LeftoverCount($Found) {
    return $Found.Devices.Count + $Found.Packages.Count + $Found.Certificates.Count
}

# ---------------------------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------------------------
Write-Step 'Looking for LegionDynamicLighting on this PC (nothing is changed yet)'
$found = Find-Leftovers
if ((Get-LeftoverCount $found) -eq 0) {
    Write-Pass 'Nothing to remove: no device, driver package or certificate found.'
    exit 0
}
Show-Leftovers $found

if ($CheckOnly) {
    Write-Host "`n-CheckOnly was given, so nothing has been removed." -ForegroundColor Green
    exit 0
}

$needsAdmin = $found.Devices.Count -gt 0 -or $found.Packages.Count -gt 0 -or
    @($found.Certificates | Where-Object { $_.Store -like 'LocalMachine\*' }).Count -gt 0
if ($needsAdmin -and -not (Test-Administrator)) {
    Write-Fail 'Some of these need an administrator PowerShell to remove (right-click PowerShell > Run as administrator).'
    Write-Note 'Nothing has been removed.'
    exit 1
}

if (-not $Yes) {
    $answer = Read-Host "`nType YES to remove all of the above"
    if ($answer -cne 'YES') {
        Write-Host 'Cancelled. Nothing has been removed.'
        exit 1
    }
}

$errors = 0

# pnputil's codes for success: 0, and 3010 or 1641 when Windows has to restart to finish.
$restart = $false
function Test-PnpUtil([int]$Code) {
    if ($Code -eq 3010 -or $Code -eq 1641) { $script:restart = $true }
    return ($Code -eq 0 -or $Code -eq 3010 -or $Code -eq 1641)
}

Write-Step 'Removing devices'
foreach ($device in $found.Devices) {
    $output = & pnputil.exe /remove-device $device.InstanceId 2>&1
    if (Test-PnpUtil $LASTEXITCODE) { Write-Pass "Removed $($device.InstanceId)" }
    else { Write-Fail "Could not remove $($device.InstanceId): $($output -join ' ')"; $errors++ }
}

Write-Step 'Removing driver packages'
foreach ($package in $found.Packages) {
    $output = & pnputil.exe /delete-driver $package.Name /uninstall /force 2>&1
    if (Test-PnpUtil $LASTEXITCODE) { Write-Pass "Removed $($package.Name)" }
    else { Write-Fail "Could not remove $($package.Name): $($output -join ' ')"; $errors++ }
}

Write-Step 'Removing certificates'
foreach ($cert in $found.Certificates) {
    try {
        if ($cert.Store -eq 'CurrentUser\My') {
            Remove-Item -LiteralPath $cert.Path -DeleteKey  # also deletes the private key
        } else {
            Remove-Item -LiteralPath $cert.Path
        }
        Write-Pass "Removed $($cert.Store) $($cert.Thumbprint)"
    } catch {
        Write-Fail "Could not remove $($cert.Store) $($cert.Thumbprint): $($_.Exception.Message)"
        $errors++
    }
}

Write-Step 'Checking nothing is left'
$left = Find-Leftovers
if ((Get-LeftoverCount $left) -eq 0) {
    Write-Pass 'LegionDynamicLighting is fully removed.'
} else {
    Write-Fail 'These are still present:'
    Show-Leftovers $left
    $errors++
}

Write-Note 'If you added --force-disable-spectrumkb to Lenovo Legion Toolkit, remove it in its Arguments window.'
if ($restart) { Write-Note 'Restart Windows to finish removing the driver, then run this again with -CheckOnly to check that nothing is left.' }
if ($errors -gt 0) { exit 1 }
exit 0
