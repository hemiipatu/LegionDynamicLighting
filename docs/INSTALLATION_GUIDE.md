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
- [ ] **A Lenovo Legion laptop with a Spectrum per-key RGB keyboard** (see [Supported keyboards](site/keyboards.md))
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

### Step 1: Download the test build

Sign in to GitHub, open the latest successful [CI run](https://github.com/hemiipatu/LegionDynamicLighting/actions/workflows/ci.yml) and download **LegionDynamicLighting-x64-unsigned**. Extract it to `Downloads\LegionDynamicLighting-package`.

### Step 2: Check your PC

Open PowerShell in that folder, without administrator rights, and run this. It changes nothing.

```powershell
powershell -ExecutionPolicy Bypass -File .\Install-LegionDynamicLighting.ps1 -CheckOnly
```

Every line should show `[ OK ]`, ending with **All checks passed**. If one shows `[FAIL]`, stop there and see [Troubleshooting](#-troubleshooting). `-ExecutionPolicy Bypass` lets Windows run the downloaded script, for this one command only.

### Step 3: Run the installer

In Start, type `PowerShell`, right-click **Windows PowerShell** and choose **Run as administrator**. Then run:

```powershell
cd "$env:USERPROFILE\Downloads\LegionDynamicLighting-package"
powershell -ExecutionPolicy Bypass -File .\Install-LegionDynamicLighting.ps1
```

It runs the checks again and lists what it will change. Type `YES` to go ahead. It ends by saying whether **Legion Spectrum Keyboard (LampArray)** is running. If anything fails part-way, it undoes what it did.

### Step 4: Hand the keyboard over

Close Lenovo Vantage and Legion Zone, or disable them in Lenovo Legion Toolkit. If you use Lenovo Legion Toolkit, add `--force-disable-spectrumkb` in its Arguments window and restart it, so it leaves the keyboard alone.

You don't need to set up a lighting profile; any of them works.

### Step 5: Give each game its own layout (optional)

Legion Lighting Profiles shows a different layout for each game. See [Give each game its own layout](site/profiles.md).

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

### Check 1: The device is running

The installer's last line says so. In Device Manager > Human Interface Devices, **Legion Spectrum Keyboard (LampArray)** has no warning icon.

### Check 2: Windows can colour it

Open **Settings > Personalization > Dynamic Lighting**. The keyboard has its own card, named after your PC. Pick a colour or an effect: the keys, logo, vents and light bar change to match.

### Check 3: The keyboard gets its lights back

Turn off **Use Dynamic Lighting on my devices**. Within a second the keyboard returns to its own profile.

---

## 🔄 Updating

1. Download and extract the new package
2. In an administrator PowerShell, run the **old** package's uninstaller, then the **new** package's installer
3. The `Device Parameters` registry settings are removed with the device; set them again if you changed them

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
| No Spectrum per-key RGB keyboard found | This laptop's keyboard is not a supported type (see [Supported keyboards](site/keyboards.md)) |
| An application control policy enforces user-mode code integrity | A policy on this PC (often set by an employer) blocks self-signed drivers; the driver cannot be used here |
| PowerShell is in ConstrainedLanguage mode | A policy on this PC blocks the installer |
| Already installed | Run the uninstaller first |

---

### Issue 4: The device is installed but not running

The installer reports a problem code.

**Solutions:**
1. **Code 10:** the driver could not open the keyboard. Check that it is a [supported keyboard](site/keyboards.md). If it is, check Event Viewer > Applications and Services Logs > Microsoft > Windows > DriverFrameworks-UserMode for errors from `LegionDynamicLighting.dll`, and report them in an issue.
2. **Code 52:** Windows does not trust the signature. Run the uninstaller and the installer again.

---

### Issue 5: Windows lists the keyboard, but the colours do not change

**Cause:** another program is probably controlling the keyboard.

**Solution:** close Lenovo Vantage and Legion Zone, and add `--force-disable-spectrumkb` in Lenovo Legion Toolkit's Arguments window and restart it.

---

### Issue 6: Other colours show through dimly

**Cause:** the keyboard keeps running one of its own profiles underneath.

**Solution:** in Legion Lighting Profiles, open **Settings**, find **Keyboard profile for Windows** and choose a profile you don't use. Reinstalling the driver clears this; the app offers to set it again.

---

## 🗑️ Uninstallation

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
- **No credentials:** nothing is asked for or stored apart from the optional registry settings.
- **Network use:** none. The scripts do not download anything.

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
