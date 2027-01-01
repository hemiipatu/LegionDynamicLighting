<#
.SYNOPSIS
    Registers Legion Lighting Profiles so Windows lets it control the keyboard in the background.

.DESCRIPTION
    Run from the extracted LegionLightingProfiles folder, after the LegionDynamicLighting driver
    is installed. Windows only lets an app control Dynamic Lighting devices in the background
    when it has package identity, so this script gives LegionLightingProfiles.exe one with a
    sparse package (a package with an external location). The script:

      1. Checks this PC can use the app. Nothing is changed if a check fails.
      2. Shows what it will change and asks you to type YES.
      3. Downloads Microsoft's Windows SDK build tools package from nuget.org into a temporary
         folder, checks its SHA-256, and takes makepri.exe, makeappx.exe and signtool.exe from it.
         Nothing is installed; the temporary folder is deleted at the end.
      4. Indexes the logo sizes in Package\Assets, with the editor's WinUI resources in winui.pri
         (resources.pri, so the taskbar, Start and Settings show the app icon and the editor finds
         its text and styles), packs Package\AppxManifest.xml into a sparse package and signs it with the
         "CN=LegionDynamicLighting Local" certificate that the driver installer made.
      5. Copies the logos in Package\Assets to Assets in this folder, where Windows looks for them.
      6. Registers the package for your user account, with this folder as its external location.

    No administrator rights are needed. Run it like this, so Windows does not block the
    downloaded script:

        powershell -ExecutionPolicy Bypass -File .\Install-LegionLightingProfiles.ps1

    The package points at this folder, so do not move or rename it afterwards; to move it,
    uninstall, move it, and install again.

.PARAMETER CheckOnly
    Run the checks and show the plan, without changing anything.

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

$PackageName  = 'LegionLightingProfiles'
$CertSubject  = 'CN=LegionDynamicLighting Local'
$DriverId     = 'root\LegionDynamicLighting'
$MinBuild     = 23466
$AppFolder    = $PSScriptRoot
$ExePath      = Join-Path $AppFolder 'LegionLightingProfiles.exe'
$LayoutPath   = Join-Path $AppFolder 'Package'
$ManifestPath = Join-Path $LayoutPath 'AppxManifest.xml'
$WinUIPri     = Join-Path $AppFolder 'winui.pri'

# Microsoft.Windows.SDK.BuildTools from nuget.org, pinned by version and SHA-256.
$ToolsVersion = '10.0.28000.3231'
$ToolsSha256  = '8A4264AE5B6294FBE74718F954FE276A5EE88C0DF2B2483A6E5F53CE2BE963D0'
$ToolsUrl     = "https://api.nuget.org/v3-flatcontainer/microsoft.windows.sdk.buildtools/$ToolsVersion/microsoft.windows.sdk.buildtools.$ToolsVersion.nupkg"

function Write-Step([string]$Text)    { Write-Host "`n==> $Text" -ForegroundColor Cyan }
function Write-Pass([string]$Text)    { Write-Host "    [ OK ] $Text" -ForegroundColor Green }
function Write-Fail([string]$Text)    { Write-Host "    [FAIL] $Text" -ForegroundColor Red }
function Write-Note([string]$Text)    { Write-Host "    [NOTE] $Text" -ForegroundColor Yellow }

function Get-SigningCertificate {
    $now = Get-Date
    return Get-ChildItem Cert:\CurrentUser\My |
        Where-Object { $_.Subject -eq $CertSubject -and $_.HasPrivateKey -and $_.NotAfter -gt $now } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
}

function Invoke-Checks {
    $failed = 0
    Write-Step 'Checking this PC (nothing is changed)'

    $build = [int](Get-CimInstance Win32_OperatingSystem).BuildNumber
    if ($build -ge $MinBuild -and [Environment]::Is64BitOperatingSystem) {
        Write-Pass "Windows 11 x64 (build $build) supports background Dynamic Lighting control"
    } else {
        Write-Fail "Background Dynamic Lighting control needs 64-bit Windows 11 build $MinBuild or later; this is build $build"
        $failed++
    }

    $missing = @($ExePath, $ManifestPath, $WinUIPri) | Where-Object { -not (Test-Path -LiteralPath $_) }
    if ($missing) {
        foreach ($file in $missing) { Write-Fail "Missing from this folder: $($file.Substring($AppFolder.Length).TrimStart('\'))" }
        $failed++
    } else {
        Write-Pass "App found in $AppFolder"
    }

    $cert = Get-SigningCertificate
    if ($null -eq $cert) {
        Write-Fail "No usable '$CertSubject' certificate in Cert:\CurrentUser\My. Install the driver first (Install-LegionDynamicLighting.ps1 makes it)"
        $failed++
    } else {
        $root = New-Object System.Security.Cryptography.X509Certificates.X509Store ('Root', 'LocalMachine')
        $root.Open('ReadOnly')
        $trusted = @($root.Certificates | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }).Count -gt 0
        $root.Close()
        if ($trusted) {
            Write-Pass "Signing certificate $($cert.Thumbprint) is trusted, valid until $($cert.NotAfter.ToString('d MMMM yyyy'))"
        } else {
            Write-Fail "The '$CertSubject' certificate is not in the machine's Trusted Root store. Reinstall the driver"
            $failed++
        }
    }

    $driver = @(Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { @($_.HardwareID) -contains $DriverId })
    if ($driver.Count -gt 0 -and $driver[0].Status -eq 'OK') {
        Write-Pass 'The LegionDynamicLighting driver is installed and running'
    } elseif ($driver.Count -gt 0) {
        Write-Note "The LegionDynamicLighting driver is installed but not running (status $($driver[0].Status)); the app will wait for it"
    } else {
        Write-Note 'The LegionDynamicLighting driver is not installed; the app will have no keyboard to control until it is'
    }

    if (Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue) {
        Write-Note 'Legion Lighting Profiles is already registered; it will be replaced'
    }

    return $failed
}

function Show-Plan {
    Write-Step 'The installer will change these things on Windows'
    Write-Host "    1. Download Microsoft.Windows.SDK.BuildTools $ToolsVersion from nuget.org into a temporary folder"
    Write-Host '       (makepri.exe, makeappx.exe and signtool.exe are used from there; nothing is installed)'
    Write-Host "    2. Copy the logos into this folder, then pack and sign a sparse package with the '$CertSubject' certificate"
    Write-Host "    3. Register the package '$PackageName' for your user account, pointing at this folder"
    Write-Host '    Undo it with: powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionLightingProfiles.ps1'
}

function Get-BuildTools([string]$Folder) {
    $nupkg = Join-Path $Folder 'buildtools.zip'
    Write-Host "    Downloading $ToolsUrl"
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $progress = $ProgressPreference
    $ProgressPreference = 'SilentlyContinue'
    try {
        Invoke-WebRequest -UseBasicParsing -Uri $ToolsUrl -OutFile $nupkg
    } finally {
        $ProgressPreference = $progress
    }
    $hash = (Get-FileHash -LiteralPath $nupkg -Algorithm SHA256).Hash
    if ($hash -ne $ToolsSha256) {
        throw "The downloaded build tools have SHA-256 $hash, not the expected $ToolsSha256"
    }
    Write-Pass 'Build tools downloaded and their SHA-256 matches'

    $tools = Join-Path $Folder 'tools'
    New-Item -ItemType Directory -Path $tools | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($nupkg)
    try {
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -match '^bin/[^/]+/x64/[^/]+$') {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $tools $entry.Name), $true)
            }
        }
    } finally {
        $zip.Dispose()
    }
    foreach ($name in 'makepri.exe', 'makeappx.exe', 'signtool.exe') {
        if (-not (Test-Path -LiteralPath (Join-Path $tools $name))) { throw "$name was not found in the build tools package" }
    }
    return $tools
}

function Invoke-Tool([string]$Path, [string[]]$Arguments) {
    $output = & $Path @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) {
        $output | ForEach-Object { Write-Host "    $_" }
        throw "$(Split-Path -Leaf $Path) failed with exit code $LASTEXITCODE"
    }
}

function Install-App {
    $temp = Join-Path ([IO.Path]::GetTempPath()) ("LegionLightingProfiles-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $temp | Out-Null
    try {
        Write-Step 'Getting makeappx and signtool'
        $tools = Get-BuildTools $temp

        Write-Step 'Copying the logos next to the app'
        # Windows reads a sparse package's logos from its external location (this folder), not
        # from the package; without them the taskbar and Start show a blank icon.
        $assets = Join-Path $AppFolder 'Assets'
        if (Test-Path -LiteralPath $assets) { Remove-Item -LiteralPath $assets -Recurse -Force }
        Copy-Item -LiteralPath (Join-Path $LayoutPath 'Assets') -Destination $assets -Recurse
        Write-Pass "Copied to $assets"

        Write-Step "Indexing the logos and the editor's resources"
        # Windows picks the taskbar, Start and Settings icons from the logo sizes in Assets
        # through resources.pri; without it, only the one plain logo is used. With package
        # identity, the editor's WinUI resources (its text, such as colour names, and styles) are
        # read from the same file, so winui.pri is merged in: without it the editor cannot start.
        # Built in a copy, so this folder is left as it is.
        $layout = Join-Path $temp 'layout'
        Copy-Item -LiteralPath $LayoutPath -Destination $layout -Recurse
        Copy-Item -LiteralPath $WinUIPri -Destination (Join-Path $layout 'winui.pri')
        $priConfig = Join-Path $temp 'priconfig.xml'
        Invoke-Tool (Join-Path $tools 'makepri.exe') @('createconfig', '/cf', $priConfig, '/dq', 'en-GB', '/pv', '10.0.0', '/o')
        # One resources.pri for this one package: drop the split into per-scale files, which is for bundles.
        [xml]$config = Get-Content -LiteralPath $priConfig -Raw
        foreach ($node in @($config.SelectNodes('//packaging'))) { [void]$node.ParentNode.RemoveChild($node) }
        $config.Save($priConfig)
        Invoke-Tool (Join-Path $tools 'makepri.exe') @('new', '/pr', $layout, '/cf', $priConfig, '/mn', (Join-Path $layout 'AppxManifest.xml'), '/of', (Join-Path $layout 'resources.pri'), '/o')
        # Now part of resources.pri; the package itself does not need it.
        Remove-Item -LiteralPath (Join-Path $layout 'winui.pri')
        # Windows reads the logos from this folder, so the index that picks their sizes goes here too.
        Copy-Item -LiteralPath (Join-Path $layout 'resources.pri') -Destination (Join-Path $AppFolder 'resources.pri') -Force
        Write-Pass 'Built resources.pri'

        Write-Step 'Packing and signing the sparse package'
        $msix = Join-Path $temp "$PackageName.msix"
        # /nv: the package holds no program files (they stay in this folder), so skip content checks.
        Invoke-Tool (Join-Path $tools 'makeappx.exe') @('pack', '/o', '/nv', '/d', $layout, '/p', $msix)
        $cert = Get-SigningCertificate
        Invoke-Tool (Join-Path $tools 'signtool.exe') @('sign', '/fd', 'SHA256', '/sha1', $cert.Thumbprint, '/s', 'My', $msix)
        Write-Pass "Signed with $($cert.Thumbprint)"

        Write-Step 'Registering the package'
        Get-Process -Name $PackageName -ErrorAction SilentlyContinue | Stop-Process -Force
        $old = Get-AppxPackage -Name $PackageName -ErrorAction SilentlyContinue
        if ($old) {
            $script:removedOld = $true
            Remove-AppxPackage -Package $old.PackageFullName
            Write-Pass 'Removed the previous registration'
        }
        Add-AppxPackage -Path $msix -ExternalLocation $AppFolder
        $new = Get-AppxPackage -Name $PackageName
        if ($null -eq $new) { throw 'The package is not listed after registering it' }
        Write-Pass "Registered $($new.PackageFullName)"
    } finally {
        Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# ---------------------------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------------------------
$failures = Invoke-Checks
if ($failures -gt 0) {
    Write-Host "`n$failures check(s) failed. Nothing has been changed." -ForegroundColor Red
    exit 1
}

Show-Plan
if ($CheckOnly) {
    Write-Host "`nAll checks passed. -CheckOnly was given, so nothing has been changed." -ForegroundColor Green
    exit 0
}

if (-not $Yes) {
    $answer = Read-Host "`nType YES to install"
    if ($answer -cne 'YES') {
        Write-Host 'Cancelled. Nothing has been changed.'
        exit 1
    }
}

$removedOld = $false
try {
    Install-App
} catch {
    Write-Fail "Installation failed: $($_.Exception.Message)"
    if ($removedOld) { Write-Note 'The previous registration may have been removed. Run this script again to register the app.' }
    else { Write-Note 'Nothing was registered.' }
    Write-Note 'The temporary files have been removed. Your profiles and settings have not been touched.'
    exit 1
}

Write-Step 'Next'
Write-Host '    1. Start Legion Lighting Profiles from the Start menu (or LegionLightingProfiles.exe in this folder).'
Write-Host '    2. Open Settings > Personalization > Dynamic Lighting > Background light control and pick'
Write-Host '       Legion Lighting Profiles, so it may set the keyboard while a game has focus.'
Write-Host '    3. Double-click the tray icon to change the idle layout or add your own. To turn on'
Write-Host '       start-up with Windows, use the tray menu.'
exit 0
