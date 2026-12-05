<#
.SYNOPSIS
    Installs the LegionDynamicLighting driver on this PC.

.DESCRIPTION
    Run from the extracted driver package folder. The script:

      1. Checks this PC can use the driver. Nothing is changed if a check fails.
      2. Shows what it will change and asks you to type YES.
      3. Creates a code-signing certificate for this PC only ("CN=LegionDynamicLighting Local")
         and trusts it in the machine's Trusted Root and Trusted Publishers stores.
      4. Signs the driver catalog (LegionDynamicLighting.cat) with that certificate.
      5. Creates the virtual device (hardware ID root\LegionDynamicLighting) and installs the driver on it.

    If step 3, 4 or 5 fails, everything done so far is undone with Uninstall-LegionDynamicLighting.ps1.

    Steps 2 to 5 need an administrator PowerShell. Run it like this, so Windows does not block the
    downloaded script:

        powershell -ExecutionPolicy Bypass -File .\Install-LegionDynamicLighting.ps1

.PARAMETER CheckOnly
    Run the checks and show the plan, without changing anything. Works without administrator rights.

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

$HardwareId   = 'root\LegionDynamicLighting'
$CertSubject  = 'CN=LegionDynamicLighting Local'
$HidClassGuid = [guid]'745a17a0-74d3-11d0-b6fe-00a0c90f57da'
$HidInterface = '{4d1e55b2-f16f-11cf-88cb-001111000030}'
$Package      = $PSScriptRoot
$InfPath      = Join-Path $Package 'LegionDynamicLighting.inf'
$CatPath      = Join-Path $Package 'LegionDynamicLighting.cat'
$DllPath      = Join-Path $Package 'LegionDynamicLighting.dll'
$Uninstaller  = Join-Path $Package 'Uninstall-LegionDynamicLighting.ps1'

function Write-Step([string]$Text)    { Write-Host "`n==> $Text" -ForegroundColor Cyan }
function Write-Pass([string]$Text)    { Write-Host "    [ OK ] $Text" -ForegroundColor Green }
function Write-Fail([string]$Text)    { Write-Host "    [FAIL] $Text" -ForegroundColor Red }
function Write-Note([string]$Text)    { Write-Host "    [NOTE] $Text" -ForegroundColor Yellow }

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    return (New-Object Security.Principal.WindowsPrincipal $identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# ---------------------------------------------------------------------------------------------
# Native helpers: reading HID capabilities, and creating a root-enumerated device the way
# devcon.exe "install" does (SetupAPI DIF_REGISTERDEVICE, then UpdateDriverForPlugAndPlayDevices).
# ---------------------------------------------------------------------------------------------
$NativeSource = @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

public static class LdlNative
{
    [StructLayout(LayoutKind.Sequential)]
    struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
                      NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
                      NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle device, ref HIDD_ATTRIBUTES attributes);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, ref HIDP_CAPS caps);

    [DllImport("setupapi.dll", SetLastError = true)]
    static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid classGuid, IntPtr parent);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetupDiCreateDeviceInfoW(IntPtr set, string name, ref Guid classGuid, string description, IntPtr parent, int flags, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, int property, byte[] buffer, int size);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiCallClassInstaller(int function, IntPtr set, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("newdev.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool UpdateDriverForPlugAndPlayDevicesW(IntPtr parent, string hardwareId, string infPath, int flags, out bool rebootRequired);

    const int DICD_GENERATE_ID = 1;
    const int SPDRP_HARDWAREID = 1;
    const int DIF_REMOVE = 5;
    const int DIF_REGISTERDEVICE = 0x19;
    const int INSTALLFLAG_FORCE = 1;

    // Vendor ID and feature report length of a HID interface. Opened without access rights,
    // so it only reads the capabilities. Returns false if the interface cannot be queried.
    public static bool TryGetHidInfo(string path, out int vendorId, out int featureLength)
    {
        vendorId = 0;
        featureLength = 0;
        using (SafeFileHandle device = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (device.IsInvalid) return false;
            HIDD_ATTRIBUTES attributes = new HIDD_ATTRIBUTES();
            attributes.Size = Marshal.SizeOf(attributes);
            if (!HidD_GetAttributes(device, ref attributes)) return false;
            IntPtr data;
            if (!HidD_GetPreparsedData(device, out data)) return false;
            try
            {
                HIDP_CAPS caps = new HIDP_CAPS();
                if (HidP_GetCaps(data, ref caps) != 0x00110000) return false; // HIDP_STATUS_SUCCESS
                vendorId = attributes.VendorID;
                featureLength = caps.FeatureReportByteLength;
                return true;
            }
            finally { HidD_FreePreparsedData(data); }
        }
    }

    // Creates a root-enumerated device with the given hardware ID and installs the INF on it.
    // Returns true if Windows asks for a restart.
    public static bool InstallRootDevice(Guid classGuid, string className, string hardwareId, string infPath)
    {
        IntPtr set = SetupDiCreateDeviceInfoList(ref classGuid, IntPtr.Zero);
        if (set == new IntPtr(-1)) throw new Win32Exception();
        try
        {
            SP_DEVINFO_DATA data = new SP_DEVINFO_DATA();
            data.cbSize = Marshal.SizeOf(data);
            if (!SetupDiCreateDeviceInfoW(set, className, ref classGuid, null, IntPtr.Zero, DICD_GENERATE_ID, ref data))
                throw new Win32Exception();

            byte[] ids = Encoding.Unicode.GetBytes(hardwareId + "\0\0");
            if (!SetupDiSetDeviceRegistryPropertyW(set, ref data, SPDRP_HARDWAREID, ids, ids.Length))
                throw new Win32Exception();
            if (!SetupDiCallClassInstaller(DIF_REGISTERDEVICE, set, ref data))
                throw new Win32Exception();

            bool reboot;
            if (!UpdateDriverForPlugAndPlayDevicesW(IntPtr.Zero, hardwareId, infPath, INSTALLFLAG_FORCE, out reboot))
            {
                int error = Marshal.GetLastWin32Error();
                SetupDiCallClassInstaller(DIF_REMOVE, set, ref data); // do not leave a device without a driver
                throw new Win32Exception(error);
            }
            return reboot;
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }
}
'@

# ---------------------------------------------------------------------------------------------
# Checks. These only read; a failure stops the script before anything is changed.
# ---------------------------------------------------------------------------------------------
function Invoke-Checks {
    $failed = 0
    Write-Step 'Checking this PC (nothing is changed)'

    if ($ExecutionContext.SessionState.LanguageMode -eq 'FullLanguage') {
        Write-Pass 'PowerShell can run the installer (full language mode)'
    } else {
        Write-Fail "PowerShell is in $($ExecutionContext.SessionState.LanguageMode) mode; a policy on this PC blocks the installer"
        return 1
    }
    if (-not ('LdlNative' -as [type])) {
        Add-Type -TypeDefinition $NativeSource -ErrorAction Stop
    }

    $build = [Environment]::OSVersion.Version.Build
    if ($build -ge 22000 -and [Environment]::Is64BitOperatingSystem) {
        Write-Pass "Windows 11 x64 (build $build)"
    } else {
        Write-Fail "Needs 64-bit Windows 11 (build 22000 or later); this is build $build"
        $failed++
    }

    $missing = @($InfPath, $CatPath, $DllPath, $Uninstaller) | Where-Object { -not (Test-Path -LiteralPath $_) }
    if ($missing) {
        foreach ($file in $missing) { Write-Fail "Missing from the package folder: $(Split-Path -Leaf $file)" }
        $failed++
    } else {
        Write-Pass "Driver package found in $Package"
    }

    $keyboard = $null
    foreach ($device in @(Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -match '^HID\\VID_048D' })) {
        $path = '\\?\' + ($device.InstanceId -replace '\\', '#') + '#' + $HidInterface
        $vendor = 0
        $length = 0
        if ([LdlNative]::TryGetHidInfo($path, [ref]$vendor, [ref]$length) -and $vendor -eq 0x048D -and $length -eq 960) {
            $keyboard = $device
            break
        }
    }
    if ($keyboard) {
        Write-Pass "Spectrum per-key RGB keyboard found ($($keyboard.InstanceId))"
    } else {
        Write-Fail 'No Spectrum per-key RGB keyboard found (a HID device with vendor 048D and 960-byte feature reports)'
        $failed++
    }

    $guard = Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard -ClassName Win32_DeviceGuard -ErrorAction SilentlyContinue
    if ($null -eq $guard) {
        Write-Note 'Could not read the code integrity status; continuing'
    } elseif ($guard.UsermodeCodeIntegrityPolicyEnforcementStatus -eq 2) {
        Write-Fail 'An application control policy enforces user-mode code integrity; it would block a self-signed driver'
        $failed++
    } else {
        Write-Pass 'No user-mode code integrity policy is enforced, so a self-signed user-mode driver can load'
        if (@($guard.SecurityServicesRunning) -contains 2) {
            Write-Note 'Memory integrity is on; it applies to kernel drivers only, so it does not affect this driver'
        }
    }

    $existing = @(Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { @($_.HardwareID) -contains $HardwareId })
    if ($existing.Count -gt 0) {
        Write-Fail 'LegionDynamicLighting is already installed. Run Uninstall-LegionDynamicLighting.ps1 first'
        $failed++
    } else {
        Write-Pass 'LegionDynamicLighting is not installed yet'
    }

    if (Get-Process -Name 'Lenovo Legion Toolkit', 'LenovoVantage*', 'LegionZone' -ErrorAction SilentlyContinue) {
        Write-Note 'Lenovo lighting software is running. After installing, start Lenovo Legion Toolkit with --force-disable-spectrumkb and close Vantage or Legion Zone'
    }

    return $failed
}

function Show-Plan {
    Write-Step 'The installer will change these things on Windows'
    Write-Host "    1. Create a certificate '$CertSubject' in your personal store (Cert:\CurrentUser\My)"
    Write-Host '    2. Add it to the machine''s Trusted Root and Trusted Publishers stores'
    Write-Host '    3. Sign LegionDynamicLighting.cat in this folder with it'
    Write-Host "    4. Create the device $HardwareId and install the driver (adds it to the driver store)"
    Write-Host '    Undo it all with: powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionDynamicLighting.ps1'
}

# ---------------------------------------------------------------------------------------------
# Installation
# ---------------------------------------------------------------------------------------------
function Get-SigningCertificate {
    $now = Get-Date
    $cert = Get-ChildItem Cert:\CurrentUser\My |
        Where-Object { $_.Subject -eq $CertSubject -and $_.HasPrivateKey -and $_.NotAfter -gt $now.AddDays(30) } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
    if ($cert) {
        Write-Pass "Using the existing certificate $($cert.Thumbprint)"
        return $cert
    }
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $CertSubject -CertStoreLocation Cert:\CurrentUser\My `
        -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyExportPolicy NonExportable -NotAfter $now.AddYears(5)
    Write-Pass "Created certificate $($cert.Thumbprint), valid until $($cert.NotAfter.ToString('d MMMM yyyy'))"
    return $cert
}

function Add-TrustedCertificate($Cert, [string]$StoreName) {
    # Add the public part only; the private key stays in your personal store.
    $public = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 (, $Cert.RawData)
    $store = New-Object System.Security.Cryptography.X509Certificates.X509Store ($StoreName, 'LocalMachine')
    $store.Open('ReadWrite')
    try { $store.Add($public) } finally { $store.Close() }
    Write-Pass "Trusted in LocalMachine\$StoreName"
}

function Install-Driver {
    Write-Step 'Certificate'
    $cert = Get-SigningCertificate
    Add-TrustedCertificate $cert 'Root'
    Add-TrustedCertificate $cert 'TrustedPublisher'

    Write-Step 'Signing the driver catalog'
    $result = Set-AuthenticodeSignature -LiteralPath $CatPath -Certificate $cert -HashAlgorithm SHA256
    $check = Get-AuthenticodeSignature -LiteralPath $CatPath
    if ($check.Status -ne 'Valid') {
        throw "The catalog signature is not valid ($($check.Status): $($check.StatusMessage)); signing reported $($result.Status)"
    }
    Write-Pass 'LegionDynamicLighting.cat is signed and its signature is trusted'

    Write-Step 'Creating the device and installing the driver'
    $reboot = [LdlNative]::InstallRootDevice($HidClassGuid, 'HIDClass', $HardwareId, $InfPath)
    Write-Pass 'Driver installed'

    Start-Sleep -Seconds 2
    $device = Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { @($_.HardwareID) -contains $HardwareId } | Select-Object -First 1
    if ($null -eq $device) {
        Write-Fail 'The device was not found after installing'
    } elseif ($device.Status -eq 'OK') {
        Write-Pass "$($device.FriendlyName) is running ($($device.InstanceId))"
    } else {
        $problem = (Get-PnpDeviceProperty -InstanceId $device.InstanceId -KeyName DEVPKEY_Device_ProblemCode -ErrorAction SilentlyContinue).Data
        Write-Fail "The device is installed but not running (status $($device.Status), problem code $problem)."
        Write-Note 'Leave it installed and report the problem code, or remove it with Uninstall-LegionDynamicLighting.ps1'
    }
    if ($reboot) { Write-Note 'Windows asks for a restart to finish installing' }
}

# ---------------------------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------------------------
$isAdmin = Test-Administrator
if (-not $CheckOnly -and -not $isAdmin) {
    Write-Fail 'Run this from an administrator PowerShell (right-click PowerShell > Run as administrator).'
    Write-Note 'Nothing has been changed. To only run the checks without administrator rights, add -CheckOnly.'
    exit 1
}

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

try {
    Install-Driver
} catch {
    Write-Fail "Installation failed: $($_.Exception.Message)"
    Write-Step 'Undoing the changes made so far'
    & $Uninstaller -Yes
    exit 1
}

Write-Step 'Next'
Write-Host '    1. Close Lenovo Vantage and Legion Zone; start Lenovo Legion Toolkit with --force-disable-spectrumkb.'
Write-Host '    2. Open Settings > Personalization > Dynamic Lighting. The keyboard has a card named after this PC.'
exit 0
