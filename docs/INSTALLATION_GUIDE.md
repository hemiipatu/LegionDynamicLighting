# 📘 Installation Guide - LegionDynamicLighting

A step-by-step guide to install, verify, update and troubleshoot LegionDynamicLighting.

> **Tested on the Legion 7 16IAX7 (82TD)** with Windows 11 26H2; other models are not tested yet. Installing a driver changes Windows: the installer shows what it will change and asks before doing it, and the uninstaller removes all of it.

## 📋 Table of Contents

1. [Requirements](#️-requirements)
2. [Installation](#-installation)
3. [Building from Source](#️-building-from-source)
4. [Verification Steps](#-verification-steps)
5. [Updating](#-updating)
6. [Troubleshooting](#-troubleshooting)
7. [Uninstallation](#️-uninstallation)
8. [Security Notes](#-security-notes)
9. [Support and Related Resources](#-support-and-related-resources)

---

## ⚙️ Requirements

### Prerequisites Checklist

- [ ] **Windows 11, build 22000 or later**, x64
- [ ] **A Lenovo Legion laptop with a Spectrum per-key RGB keyboard** (see [Supported Keyboards](../README.md#supported-keyboards))
- [ ] **Administrator rights**
- [ ] **No application control policy that enforces user-mode code integrity** (common on managed work PCs). The installer checks this for you.
- [ ] **A system restore point** (optional, but a good idea before installing any driver)

The installer checks all of these before it changes anything.

### What Gets Installed

This installation will:
- ✅ Create a code-signing certificate, **LegionDynamicLighting Local**, used only on this PC, and trust it in the machine's **Trusted Root** and **Trusted Publishers** stores
- ✅ Sign the driver catalog with it
- ✅ Add the driver to the Windows driver store and create one device, **Legion Spectrum Keyboard (LampArray)**, under Human Interface Devices
- ✅ **NOT** turn on test-signing mode, turn off Secure Boot or memory integrity, install a service, scheduled task or startup item, or change Lenovo Vantage or Lenovo Legion Toolkit settings

---

## 🚀 Installation

### Step 1: Download the driver package

1. Open the newest [release](https://github.com/hemiipatu/LegionDynamicLighting/releases) and download `LegionDynamicLighting-<version>-x64.zip`.
2. Optional: check the download. This should show the same SHA-256 as the release page:
   ```powershell
   Get-FileHash "$env:USERPROFILE\Downloads\LegionDynamicLighting-*-x64.zip"
   ```
3. Right-click the zip, choose **Extract All...** and extract it. The steps below call the `LegionDynamicLighting` folder inside it the package folder. It holds:

```
Install-LegionDynamicLighting.ps1
Uninstall-LegionDynamicLighting.ps1
LegionDynamicLighting.inf
LegionDynamicLighting.dll
legiondynamiclighting.cat
LegionDynamicLighting.pdb
LICENSE
LICENSE-EXCEPTION.md
THIRD_PARTY_NOTICES.md
```

### Step 2: Run the checks

Open a normal PowerShell window in the package folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\Install-LegionDynamicLighting.ps1 -CheckOnly
```

`-ExecutionPolicy Bypass` applies to this one command only; it lets Windows run the downloaded script. `-CheckOnly` changes nothing. Every line should show `[ OK ]` and it ends with **All checks passed**. If any line shows `[FAIL]`, stop there; see [Troubleshooting](#-troubleshooting).

### Step 3: Install

1. Open PowerShell **as administrator**: Start, type `PowerShell`, right-click **Windows PowerShell**, choose **Run as administrator**.
2. Go to the package folder (change the path if yours is somewhere else) and run the installer:

```powershell
cd "$env:USERPROFILE\Downloads\LegionDynamicLighting-0.1.0-x64\LegionDynamicLighting"
powershell -ExecutionPolicy Bypass -File .\Install-LegionDynamicLighting.ps1
```

3. It runs the checks again, lists what it will change, and asks you to type `YES`.
4. It ends by reporting whether **Legion Spectrum Keyboard (LampArray)** is running.

If anything fails part-way, the installer runs the uninstaller to undo what it had done.

### Step 4: Hand the keyboard over

Any lighting profile works; you do not need to set one up.

1. **Lenovo Vantage and Legion Zone:** close them, or disable them in Lenovo Legion Toolkit.
2. **Lenovo Legion Toolkit:** add `--force-disable-spectrumkb` in its Arguments window and restart it, so it stops sending lighting commands to the keyboard.

### Step 5 (optional): Per-game layouts with Legion Lighting Profiles

Legion Lighting Profiles shows your own per-key layout while a game is in focus, and the idle layout the rest of the time. It needs Windows 11 build 23466 or later and the driver from steps 1 to 3.

1. **Export LLT layouts first** if you want to reuse them: with `--force-disable-spectrumkb` LLT hides its Spectrum keyboard page, so export each layout (Keyboard page, Export) before adding the argument, or remove it for a moment.
2. **Download** `LegionLightingProfiles-<version>-x64.zip` from the same release, extract it, and move the `LegionLightingProfiles` folder inside it to where it can stay, for example `E:\Apps\LegionLightingProfiles`.
3. **Register it** in a normal (not administrator) PowerShell in that folder:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Install-LegionLightingProfiles.ps1
   ```
   It checks for the driver's `LegionDynamicLighting Local` certificate, downloads Microsoft's build tools package from nuget.org into a temporary folder (checked against a pinned SHA-256), signs a sparse package for the app with that certificate and registers it for your account. Nothing else is installed.
4. **Start** Legion Lighting Profiles from the Start menu, then pick it in **Settings > Personalization > Dynamic Lighting > Background light control**.
5. **Add profiles:** double-click the tray icon to make or import one in the editor, or write JSON files in the `profiles` folder (see the README's [Per-Game Lighting Profiles](../README.md#-per-game-lighting-profiles)).

If the tray menu says **Not installed**, the app was started without its package identity: run the install script again from the folder the app is in. If it cannot find the keyboard, it says why in a notification and in its menu: the driver is not installed, not running (with Device Manager's problem code) or not listed by Dynamic Lighting. Click either for the steps to fix it. If it says **Pick this app under Dynamic Lighting**, Windows has not handed it the keyboard yet (step 4).

To remove it: `powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionLightingProfiles.ps1`. Uninstalling the driver also removes the certificate the app's package is signed with, so after reinstalling the driver, run `Install-LegionLightingProfiles.ps1` again.

---

## 🛠️ Building from Source

### Requirements

- **Driver:** Visual Studio 2022 with the Windows Driver Kit (WDK) 10.0.26100 and its Visual Studio extension, or a fork of this repository, which builds it on a GitHub `windows-2022` runner
- **Core tests:** a C11 compiler and `make`, in Linux or WSL

### Build

```bash
# Core unit tests (Linux or WSL)
make -C tests
```

```powershell
# Driver (Developer PowerShell for Visual Studio)
msbuild LegionDynamicLighting.sln /p:Configuration=Release /p:Platform=x64
```

The package is written under `build\x64\Release\LegionDynamicLighting\`, unsigned. Copy the two scripts from `scripts\` next to it to install it.

---

## ✅ Verification Steps

### Check 1: The device starts

The installer's last line says the device is running. In Device Manager > Human Interface Devices, **Legion Spectrum Keyboard (LampArray)** is listed without a warning icon.

### Check 2: Dynamic Lighting lists the keyboard

Open Settings > Personalization > Dynamic Lighting. The keyboard has its own card, named after your PC. Pick a colour or an effect: the keys, logo, vents and light bar change to match.

### Check 3: Control is handed back

Turn off **Use Dynamic Lighting on my devices**. Within a second the keyboard returns to its own profile.

---

## 🔄 Updating

The driver and the app come in the same release. If you use both, update both, the driver first.

### Update the driver

1. Download and extract the new driver package, as in [Step 1](#step-1-download-the-driver-package).
2. Right-click the Legion Lighting Profiles tray icon and choose **Exit**, if you use the app.
3. In an **administrator** PowerShell in the new package folder, remove the old driver, then install the new one:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionDynamicLighting.ps1
   powershell -ExecutionPolicy Bypass -File .\Install-LegionDynamicLighting.ps1
   ```
4. If you had changed the `Device Parameters` registry settings, set them again: they are removed with the device.
5. If you use the app, register it again as below, even if the app itself has not changed. Removing the driver also removes the certificate that the app's registration relies on, and installing it makes a new one.

### Update or re-register the app

Your profiles, settings and keyboard backups are in the app's folder and are not part of the download, so they are kept.

1. Right-click the tray icon and choose **Exit**.
2. For a new version, extract the new zip and copy everything from its `LegionLightingProfiles` folder into your existing app folder, replacing the files there. Do not delete the old folder first: it holds your profiles.
3. In a normal PowerShell in your app folder, register it:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Install-LegionLightingProfiles.ps1
   ```
4. Start it from the Start menu. Check that it is still picked under **Background light control** in Windows' Dynamic Lighting settings, and that **Start with Windows** in the tray menu is how you want it, as registering replaces the old registration.

---

## 🐛 Troubleshooting

### Issue 1: "Run this from an administrator PowerShell"

**Cause:** the installer or uninstaller was started from a normal PowerShell window. Nothing has been changed.

**Solution:** open PowerShell with **Run as administrator** and run the command again.

---

### Issue 2: "running scripts is disabled on this system" or "is not digitally signed"

**Cause:** Windows blocks scripts downloaded from the internet.

**Solution:** start the script with `powershell -ExecutionPolicy Bypass -File .\<script>.ps1` as shown above, rather than `.\<script>.ps1` on its own.

---

### Issue 3: A check shows `[FAIL]`

| Message | Meaning |
|---------|---------|
| No Spectrum per-key RGB keyboard found | This laptop's keyboard is not a supported type (see [Supported Keyboards](../README.md#supported-keyboards)) |
| An application control policy enforces user-mode code integrity | A policy on this PC (often set by an employer) blocks self-signed drivers; the driver cannot be used here |
| PowerShell is in ConstrainedLanguage mode | A policy on this PC blocks the installer |
| Already installed | Run the uninstaller first |

---

### Issue 4: The device is installed but not running

The installer reports a problem code.

**Solutions:**
1. **Code 10:** the driver could not open the keyboard. Check Event Viewer > Applications and Services Logs > Microsoft > Windows > DriverFrameworks-UserMode for errors from `LegionDynamicLighting.dll`, and report them in an issue.
2. **Code 52:** Windows does not trust the signature. Run the uninstaller and the installer again.

More problems and answers: [README Troubleshooting](../README.md#-troubleshooting).

---

## 🗑️ Uninstallation

If you use Legion Lighting Profiles, remove it first: in a normal PowerShell in its folder, run `powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionLightingProfiles.ps1`. Your profiles stay in that folder; delete it if you no longer want them.

Then remove the driver, from its package folder:

1. To see what would be removed, without removing anything (works in a normal PowerShell):
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionDynamicLighting.ps1 -CheckOnly
   ```
2. To remove it, in an **administrator** PowerShell:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionDynamicLighting.ps1
   ```
   It removes the device, the driver package and the certificate (from every store, with its private key), then checks nothing is left. It also cleans up after a manual or half-finished installation.
3. If you added `--force-disable-spectrumkb` to Lenovo Legion Toolkit, remove it in its Arguments window.
4. Delete the package folder.

---

## 🔒 Security Notes

- **User-mode driver:** the driver runs inside `WUDFHost.exe`, not in the kernel. It opens only the keyboard's vendor HID collection.
- **Certificate:** the installer adds a certificate to the machine's trusted roots, so anything signed with its private key would be trusted on this PC. The key is created on this PC, cannot be exported, and stays in your personal store; the uninstaller deletes it.
- **No credentials:** no passwords or accounts are asked for or stored.
- **Network use:** the driver, its scripts and the app do not connect to the internet. The one exception is `Install-LegionLightingProfiles.ps1`, which downloads Microsoft's Windows SDK build tools from nuget.org into a temporary folder, checks them against a fixed SHA-256, and deletes them when it finishes.
- **App files:** Legion Lighting Profiles keeps its profiles, settings, log and keyboard backups in its own folder, and unpacks its runtime files to `%TEMP%\.net`.

To report a vulnerability privately, see the [Security Policy](../SECURITY.md).

---

## 📚 Support and Related Resources

If you encounter issues not covered here:

1. **Check the main [README.md](../README.md)** for usage and troubleshooting
2. **Search GitHub issues:** https://github.com/hemiipatu/LegionDynamicLighting/issues
3. **Create a new issue** with:
   - Operating system and LegionDynamicLighting version
   - The installer's full output
   - Steps to reproduce the issue

- [Dynamic Lighting devices (Microsoft Learn)](https://learn.microsoft.com/en-us/windows-hardware/design/component-guidelines/dynamic-lighting-devices)
- [Driver signing (Microsoft Learn)](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/driver-signing)
- [PnPUtil (Microsoft Learn)](https://learn.microsoft.com/en-us/windows-hardware/drivers/devtest/pnputil)

---

**Last Updated:** December 2026
