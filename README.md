# LegionDynamicLighting

> Windows Dynamic Lighting for Lenovo Legion Spectrum per-key RGB keyboards: a user-mode driver, and an app for per-game lighting profiles.

![GitHub issues](https://img.shields.io/github/issues/hemiipatu/LegionDynamicLighting?style=for-the-badge)
![GitHub closed issues](https://img.shields.io/github/issues-closed/hemiipatu/LegionDynamicLighting?style=for-the-badge)
[![License: GPL v3](https://img.shields.io/badge/license-gplv3-blue.svg?style=for-the-badge)](https://www.gnu.org/licenses/gpl-3.0)
[![Maintenance](https://img.shields.io/badge/maintained%3f-yes-green.svg?style=for-the-badge)](https://github.com/hemiipatu/LegionDynamicLighting/graphs/commit-activity)
![GitHub contributors](https://img.shields.io/github/contributors/hemiipatu/LegionDynamicLighting?style=for-the-badge)
![GitHub commit activity](https://img.shields.io/github/commit-activity/m/hemiipatu/LegionDynamicLighting?style=for-the-badge)
[![CI](https://img.shields.io/github/actions/workflow/status/hemiipatu/LegionDynamicLighting/ci.yml?branch=master&label=ci&style=for-the-badge)](https://github.com/hemiipatu/LegionDynamicLighting/actions/workflows/ci.yml)

> **Status: early development.** Tested on a Legion 7 16IAX7 (82TD) with Windows 11 26H2: the installer works and Dynamic Lighting controls the keyboard. Other models and some behaviour are not tested yet; see [What Still Needs Testing](#-what-still-needs-testing).

## 📋 Overview

**LegionDynamicLighting** lets Windows Dynamic Lighting (Settings > Personalization > Dynamic Lighting) control the per-key RGB keyboard on Lenovo Legion laptops from before 2025, such as the Legion 7 16IAX7. Those keyboards use Lenovo's own lighting protocol rather than the HID LampArray standard Dynamic Lighting needs, so Windows does not list them. This driver creates a virtual LampArray device and passes the colours Windows sets on to the real keyboard.

It comes with an optional app, [Legion Lighting Profiles](#-per-game-lighting-profiles), for your own layout in each game:

![The profile editor in the dark theme: a drawn keyboard showing a rainbow wave, with the profiles on the left and the profile's layers on the right](docs/images/editor.png)

More screenshots, including effects, selecting keys and Settings, are in the [Gallery](docs/GALLERY.md).

### What It Does

1. **Adds a LampArray device:** a virtual HID device that Windows lists under Dynamic Lighting, with one lamp per key, placed using the keyboard's own key map and tagged with the key it lights, so games can light individual keys.
2. **Drives the real keyboard:** each frame from Windows (or any Dynamic Lighting app) is sent to the keyboard as a per-key colour map, using its "Aurora" mode.
3. **Hands control back:** when Windows returns the device to autonomous mode, or the laptop sleeps, the keyboard goes back to its own lighting profile.

## ⚙️ Requirements

### Windows
- **Windows 11, build 22000 or later** (the driver relies on `mshidumdf.sys`, which ships with Windows 11)
- **A Lenovo Legion laptop with a Spectrum per-key RGB keyboard** (see [Supported Keyboards](#supported-keyboards))
- **Administrator rights** to install the driver
- **No application control policy enforcing user-mode code integrity**, because the installer signs the driver with a certificate made on your PC (the installer checks this)

### Supported Keyboards

LegionDynamicLighting works only with Legion keyboards that use Lenovo's **Spectrum** per-key RGB protocol. It reads the key map from the keyboard, so different layouts and key counts are handled without changes.

| Legion keyboard | Typical models | Supported |
|-----------------|----------------|-----------|
| **Spectrum per-key RGB** (ITE controller, USB VID `048D`, 960-byte feature reports) | Gen 6 to Gen 9 (2021 to 2024) Legion 7, and some Legion 5 Pro and 7i | ✅ Yes: tested on the Legion 7 16IAX7 (82TD); other models not tested yet |
| **4-zone RGB** | Many Legion 5 and 5 Pro models | ❌ No: a different, 4-zone protocol (could be added later) |
| **White backlight only** | Lower-priced configurations | ❌ No: no colour to control |
| **Corsair iCUE lighting** | Some 2020 to 2021 Legion 7 models | ❌ No: Corsair hardware and protocol |
| **Gen 10 and later** (2025 onwards) | Current models | ➖ Not needed: these keyboards appear to support Dynamic Lighting already |

Model coverage follows Lenovo Legion Toolkit's documentation. Lamp positions assume a 16-inch keyboard deck (330 x 115 mm); on 15-inch or 17-inch models set `KeyboardWidthUm` and `KeyboardHeightUm` (see [Configuration](#️-configuration)).

To check a laptop: in Device Manager, open **Human Interface Devices** and look for several **HID-compliant vendor-defined device** entries whose hardware IDs start with `HID\VID_048D`. Lenovo Legion Toolkit showing a per-key "Spectrum" lighting page is another sign.

### Linux and macOS
- Not supported. The core logic builds and is tested on Linux, but the driver is Windows-only.

## 🚀 Quick Start

For the full steps and what each one changes, see the [Installation Guide](docs/INSTALLATION_GUIDE.md).

1. **Download** `LegionDynamicLighting-<version>-x64.zip` from the newest [release](https://github.com/hemiipatu/LegionDynamicLighting/releases) and extract it. The next steps use the `LegionDynamicLighting` folder inside it.

2. **Check** that this PC can use it (changes nothing, no admin needed), in PowerShell in that folder:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Install-LegionDynamicLighting.ps1 -CheckOnly
   ```

3. **Install**, in PowerShell opened with **Run as administrator**, in the same folder:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Install-LegionDynamicLighting.ps1
   ```
   It lists what it will change and asks you to type `YES`.

4. **Hand the keyboard over:** close Lenovo Vantage, and add `--force-disable-spectrumkb` in Lenovo Legion Toolkit's Arguments window and restart it, so it leaves the keyboard alone.

5. **Open Settings > Personalization > Dynamic Lighting.** The keyboard appears as **Legion Spectrum Keyboard (LampArray)**.

To update, see [Updating](docs/INSTALLATION_GUIDE.md#-updating). To remove everything again: `powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionDynamicLighting.ps1` (as administrator).

## 🎮 Per-Game Lighting Profiles

**Legion Lighting Profiles** is a small notification-area app that works with the driver: it shows your own per-key colour layout while a game is in focus, and goes back to an idle layout (or to Windows' own effect) when you switch away or it closes, much like per-game profiles in iCUE. Settings can only colour the whole keyboard, so this needs an app that sets individual lamps.

![A layout for a shooter in the light theme: the movement, weapon, action and sprint keys each have their own colour on a dark purple keyboard, with the light bar, vents and logo in orange, and each colour listed as a layer on the right](docs/images/light/gallery/shooter-dark.png)

- **Runs alongside Dynamic Lighting:** it is a Dynamic Lighting background controller, so Windows hands it the keyboard when you pick it under **Background light control**, and it only touches the LegionDynamicLighting keyboard.
- **Profile editor:** double-click the tray icon (or tray menu > **Edit profiles...**) to colour keys, the light bar, vents and logo in layers on a drawn keyboard, set the games, base colour and brightness, and see each change on the real keyboard as you make it.
- **One JSON file per game** in the `profiles` folder next to the app, picked up as soon as you save it.
- **Comes with examples:** an idle layout, which the app writes to `profiles` the first time it runs (only if there is no such folder, so updating never replaces your own), and styles to start from under **New profile** > **Example**: Breathing, Rain, Rainbow cycle, Rainbow wave, Ripple, Starlight and Sunset.
- **Imports Lenovo Legion Toolkit layouts:** export a Spectrum profile from LLT's Keyboard page and import it with **New profile** in the editor, the tray menu (or `LegionLightingProfiles.exe import-llt`).
- **Saves layouts to the keyboard:** stores a profile in one of the keyboard's own six profiles, so it shows when the app is not running (see [Saving to the keyboard](#saving-to-the-keyboard)).
- **Says when the keyboard is missing:** if the driver is not installed or not running, a notification and the tray menu say so, and link to the steps to fix it.
- **Says when another program may take the keyboard:** while Lenovo Vantage, Legion Zone or Lenovo Legion Toolkit (without `--force-disable-spectrumkb` in its Arguments window) is running, the tray menu names it, and a notification says so once. Nothing is closed or changed.
- **Needs:** the driver installed, and Windows 11 build 23466 or later (background lighting control).

### Install

1. **Download** `LegionLightingProfiles-<version>-x64.zip` from the same [release](https://github.com/hemiipatu/LegionDynamicLighting/releases) as the driver, extract it and move the `LegionLightingProfiles` folder inside it somewhere it can stay, for example `E:\Apps\LegionLightingProfiles`. The app runs from that folder, so do not move it after installing.
2. **Register it** (no administrator rights needed), in PowerShell in that folder:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Install-LegionLightingProfiles.ps1
   ```
   Windows only lets an app control lighting in the background when it has package identity, so the script registers a sparse package for the app, signed with the `LegionDynamicLighting Local` certificate the driver installer made. It downloads Microsoft's Windows SDK build tools package from nuget.org (pinned version and SHA-256) into a temporary folder for `makeappx` and `signtool`, and deletes it afterwards. `-CheckOnly` runs the checks without changing anything.
3. **Start** Legion Lighting Profiles from the Start menu, then open **Settings > Personalization > Dynamic Lighting > Background light control** and pick it.
4. **Optional:** tray icon > **Start with Windows**.

Remove it with `Uninstall-LegionLightingProfiles.ps1`; your profiles stay in the folder.

#### Where things are kept

Everything stays in the app folder, so it can live on any drive:

| Folder | What is in it |
|--------|---------------|
| `profiles\` | One JSON file per profile |
| `backups\` | Automatic and manual backups of the profiles and settings (another folder can be chosen in **Settings > Backups**) |
| `data\` | The rest the app writes: `settings.json` (the editor's and tray app's choices), `update-check.json`, `keyboard-memory.json`, `keyboard-backups\` and `LegionLightingProfiles.log` |

To run, the app also unpacks itself (about 190 MB) into `%TEMP%\.net\LegionLightingProfiles`. When it starts, it deletes the copies other versions left there.

Versions before the `data` folder kept these files beside the app; the app moves them into `data` when it starts. The keyboard profile for Windows is also kept by the driver in the registry (see [Configuration](#️-configuration)). Uninstalling the driver removes the certificate too, after which Windows no longer trusts the app's package: install the driver and then this app again. [Updating](docs/INSTALLATION_GUIDE.md#-updating) the driver does the same.

### Editing Profiles

Double-click the tray icon, or tray menu > **Edit profiles...**. Profiles are on the left, the keyboard in the middle, and the profile's layers and settings on the right. The settings of the layer you open are under the keyboard.

- **New profile** (+ beside **Profiles**, or Ctrl+N): a blank one with every light off, a copy of the open one, an example, or **Import from Lenovo Legion Toolkit...**. It is only written to `profiles` when you save it, in a file named after it.
- **Select keys:** click or drag across them; hold Ctrl to add keys or take one out. **Quick select** picks every key (Ctrl+A), the light bar, vents and logo, the keys in no layer, or a layer's keys. Esc, Ctrl+D or the × beside the selection clears it; Esc and Ctrl+D work anywhere in the window while keys are selected.
- **Colour them:** with keys selected, the bar under the keyboard has a palette, any colour, and **Off**. The light bar, vents and logo are drawn where they are on the laptop and coloured the same way.
- **Layers:** every coloured key is in a layer, listed on the right with effects above colours and the **Base colour** for every other key at the bottom. Choosing a colour for exactly one layer's keys recolours it; for any other keys it makes a new layer, named for the colour, which you can rename. To change a layer's keys, open it and Ctrl+click keys (or Ctrl+Space): a colour layer gains or loses them (they take its colour, or show the base colour again), an open effect covers them or stops covering them (the light bar, vents and logo too), and with the base colour open a key leaves its layer. Or right-click a key, or the selection, for **Add to layer** and **Remove from** each layer it is in (the Menu key or Shift+F10 opens it from the keyboard). An effect covering the whole keyboard then covers every other key, and keeps at least one. A layer left with no keys goes. Delete takes keys back to the base colour, and Alt+click or Enter opens a key's layer.
- **Brightness:** **Windows** uses the brightness set in Windows' Dynamic Lighting settings; **This profile** sets its own level.
- **Moving, locking and hiding layers:** each layer's ⋯ menu (or a right-click on it) moves it up or down (Alt+Up, Alt+Down), renames it (F2), locks it (Ctrl+L), hides it while you edit, or deletes it. A locked layer's colour, keys and settings stay as they are, and colouring its keys leaves them alone; the lock is saved in the profile. Hiding only lasts while the editor is open and is not saved. The base colour can't be locked.
- **Effects:** **Add** above the layers, or **Add effect** with keys selected, adds a gradient, wave, ripple or other effect, for the selected keys or the whole keyboard. Its settings open under the keyboard: what it covers, its colours, direction, speed and size. Upper effects draw over lower ones.
- **Games:** **Add game** lists the programs running now and the games Windows has recognised on this PC; you can also type or browse for an `.exe`. A profile with no games is the idle layout. Giving your only idle layout a game shows a warning, as nothing lights the desktop then. If you have none, a game's profile offers to create one; if you have one, saving a new profile with no games asks for its game first, as only one idle layout is used.
- **Undo** (Ctrl+Z) and **Redo** (Ctrl+Y) cover every change, and a whole drag is one step. **Discard** goes back to the saved profile, and Undo brings your changes back.
- **On the keyboard:** while the editor is in front, the keyboard shows the profile being edited instead of the usual one; with another window in front, such as a game, it shows what it usually would. The status beside the profile's name says whether it does (Live on keyboard, Preview off, Paused or Keyboard not found); its panel turns **Show edits on the keyboard** off, says why the keyboard is not found with a **How to fix this** button, and opens Dynamic Lighting settings. Closing the editor goes back to the usual rules.
- **When it shows:** under the profile's name, "Shows while game.exe is in focus" with **Change**, which takes you to its games.
- **Save** (Ctrl+S) rewrites the file, so comments in it are lost (the editor asks first). Key names it cannot show on a key, such as `Lamp:12`, are kept. **Delete profile** moves the file to the Recycle Bin.
- **Backups:** each day the profiles or settings change, the tray app saves a copy of them all as a `.zip` in `backups` beside the profiles folder, or a folder you choose in **Settings** (if that folder can't be used, backups go beside the profiles and Settings says so). The editor also backs up before deleting a profile and before a restore. The newest 30 are kept (1 to 365 in Settings). **Restore...** lists them and backs up what you have first, so a restore can be undone; **Also restore settings** brings back the theme, layout, update and backup settings too. **Export...** and **Import...** move everything to another PC as one `.zip`.
- **Without a mouse:** F6 moves between the profiles, the keyboard and the side panel. On the keyboard, the arrow keys move around, Space selects, Enter opens a key's layer and Delete takes it back to the base colour. Screen readers hear each key's name, colour and layer, and Windows contrast themes are followed. Small animations show what changed (keys selected, a layer added or moved, a locked key refusing, the keyboard's status); none loops, and with **Animation effects** off in Windows' accessibility settings they all happen at once.
- **Settings** (Ctrl+,): the theme and the UK or US keyboard layout; **Start with Windows** and **Pause profile switching**, the same as in the tray menu (Start with Windows is greyed, with the reason, when Task Manager or your organisation has turned it off); a link to Dynamic Lighting settings; **Keyboard profile for Windows**, which sets one of the keyboard's own profiles aside so it does not show through while Windows lights the keyboard (see `AuroraProfile` under [Configuration](#️-configuration)); the profiles folder and **Import from Legion Toolkit**; **Updates** (what the last check found, **Check now**, **Check for updates automatically** and **Include pre-releases**, which is on while the app is a test version before 1.0); **Backups** (see above); and **About**, with the version, links to the guide, issues, the log file and the licences, and **Report your keyboard** (see [Reporting your keyboard](#reporting-your-keyboard)). Keyboard backups are put back from **Keyboard memory** (see [Saving to the keyboard](#saving-to-the-keyboard)). The punctuation keys are named for the Windows layout that types them (see [Profiles](#profiles)), so pick the one Windows uses. Kept in `data\settings.json` in the app folder (see [Where things are kept](#where-things-are-kept)).

### Profiles

A profile is a JSON file in `profiles`. Comments and trailing commas are allowed.

```jsonc
{
  "name": "Call of Duty: Warzone",
  "games": ["cod.exe"],          // one or more executables; no games = the idle layout
  "priority": 0,                 // optional: higher wins when two profiles list the same game
  "brightness": 1.0,             // optional: 0 to 1
  "base": "#280C00",             // every lamp not listed below
  "accent": "#FF3C00",           // optional: light bar, vents and logo
  "lightBar": "#FF0000",         // optional: front light bar only (overrides accent)
  "vents": "off",                // optional: rear vents only
  "logo": "#FFFFFF",             // optional: logo only
  "keys": [                      // groups in order; a later group wins for a key in both
    { "name": "Movement", "colour": "#FFFFFF", "keys": ["W", "A", "S", "D"] },
    { "colour": "#FFAA00", "keys": ["LeftShift", "LeftCtrl", "Space", "C"] }
  ]
}
```

- **Choosing a profile:** a game's profile shows while that game's window is in focus. When you switch to another window, such as the desktop, a browser or a second game without a profile, the profile without `games` is shown. If several profiles list the same game, the higher `priority` wins, then the first by file name. With no idle layout, the app lets go of the keyboard and Windows shows its own effect. The app comes with an idle layout, all in one purple; delete it to have Windows' own effect instead.
- **Idle layout and switching speed:** with an idle layout the app keeps hold of the keyboard between games, so a game's layout appears as soon as its window is in front. Without one, Windows takes the keyboard back between games and, when the next game starts, hands it to the app again only when the foreground window changes, which can take 30 seconds while the game loads.
- **Effects:** an optional `effects` list, drawn over the colours in order. Each has a `type`, and where it applies `colours`, `speed` (1 is normal, 0.1 to 5), `direction` (`right`, `left`, `up`, `down` or an angle in degrees) and `size` (0.05 to 2). `keys` and `zones` (`lightBar`, `vents`, `logo`) say what it covers; with neither it covers the whole keyboard. For example `{ "type": "wave", "colours": ["#FF0000", "#0000FF"], "size": 0.3 }`.

  | Type | What it does | Size |
  | :--- | :--- | :--- |
  | `solid` | One fixed colour (the editor makes a colour layer instead) | |
  | `gradient` | A fixed blend of the colours across the keys | |
  | `wave` | Bands of the colours (or a rainbow, with none) moving across | Band width |
  | `breathing` | Fades in and out, through each colour | |
  | `colourCycle` | Moves through the colours (or the spectrum) together | |
  | `ripple` | A ring spreads out from each key pressed | Ring width |
  | `reactive` | A pressed key lights, then fades | |
  | `starlight` | Random keys twinkle | How many |
  | `rain` | Drops fall down the columns | Trail length |

  Ripple, Reactive, Starlight and Rain draw over the colours beneath them; the others replace them. Animated effects are sent about 30 times a second (15 on battery) only while a profile with one is showing and only when a colour changes, and pause while the PC is locked or its display is off.
- **Key presses:** Ripple and Reactive need to know when a key goes down, so while a profile using them is showing, the app watches key presses with a Windows keyboard hook. It only notes which key went down to light it; nothing typed is stored, logged or sent anywhere, and the hook is removed when no such effect is showing.
- **Locked layers:** `"locked": true` on a group or effect keeps it from being changed in the editor; the lighting ignores it.
- **Layer names:** a group's optional `name` is the name of its layer in the editor; the lighting ignores it. The editor gives groups without a name the name of their colour when it opens them, and saves those names.
- **Colours** are `#RRGGBB`, `r,g,b` or `off` (the lamp is off), anywhere a colour goes.
- **Light bar, vents and logo:** `accent` covers all three, and `lightBar`, `vents` and `logo` set one each. The app finds them from where Windows says each lamp is: the lamps with no key round the keys (on the Legion 7 16IAX7, 8 vent lamps along the back and down the sides towards the back, 10 light bar lamps down the sides towards the front and along the front, and the logo). The log lists the lamps it found for each. A zone the keyboard does not have is listed under **Show problems**.
- **Key names:** letters, `0` to `9`, `F1` to `F24`, `Escape`, `Tab`, `CapsLock`, `LeftShift`, `RightShift`, `LeftCtrl`, `RightCtrl`, `LeftAlt`, `RightAlt`, `LeftWin`, `Menu`, `Space`, `Enter`, `Backspace`, `Insert`, `Delete`, `Home`, `End`, `PageUp`, `PageDown`, `PrintScreen`, `Up`, `Down`, `Left`, `Right`, `NumLock`, `Num0` to `Num9`, `NumDivide`, `NumMultiply`, `NumSubtract`, `NumAdd`, `NumDecimal`. Case is ignored, and common aliases (`Esc`, `Shift`, `Ctrl`, `Alt`, `Caps`, `Del`) work too.
- **Punctuation keys** follow the virtual key Windows gives them on your keyboard layout: `Oem1` to `Oem8`, `Oem102`, `OemPlus`, `OemMinus`, `OemComma` and `OemPeriod` work on any layout, and `Semicolon`, `Quote`, `Backtick`, `Slash`, `Backslash`, `LeftBracket`, `RightBracket`, `Comma`, `Period`, `Minus` and `Equals` are the US-layout names. Numpad Enter shares `Enter`. `Lamp:12` and `VK:0x41` address a lamp or virtual key directly.
- **Problems** (a file that does not load, or a key with no lamp) show under tray icon > **Show problems**; details go to `data\LegionLightingProfiles.log` in the app folder.

### Saving to the keyboard

The keyboard keeps six lighting profiles of its own, the ones Lenovo Vantage and Lenovo Legion Toolkit set up. It shows the current one whenever nothing else is lighting it: at start-up before Windows signs in, after this app or the driver stops, and on other operating systems. **Save to keyboard...** (in the editor's side panel, or in the tray menu for the profile showing now) stores a profile's colours and effects in one of them, as does the editor's **Keyboard memory** page.

- **Which profile:** the dialog offers profiles 1 to 6 and starts on the one the keyboard is showing now. That one is what returns when the driver lets go of the keyboard. The keyboard stays on it even if you save to another, so save to that one to see the layout there.
- **What is stored:** each lamp's colour as fixed colours, one per colour used, and the keyboard's own version of the effects. The profile's `brightness` is multiplied into the colours, though not into a rainbow, which has none of its own; the keyboard's own brightness setting is left as it is. Lamps that are `off` are left unlit.
- **Effects:** the keyboard runs these by itself, so they carry on without the app or Windows. They will not look exactly the same: it has three speeds, four directions, up to three colours and no size.

  | Effect | In the keyboard |
  | :--- | :--- |
  | `solid`, `gradient` | Fixed colours; a gradient in up to 16 steps |
  | `wave` | Rainbow Wave, or Color Wave with colours of its own |
  | `breathing` | Color Pulse |
  | `colourCycle` | Smooth |
  | `rain`, `ripple`, `reactive` | Rain, Ripple and Type, only over keys that are off: a lamp has one effect in the keyboard, with nothing beneath it. Over other colours they are left out |
  | `starlight` | Left out: the keyboard has none |

  The app says after saving what was left out or changed.
- **Backups:** before writing, the app saves what the keyboard profile held in `data\keyboard-backups\` in the app folder, and reads the profile back afterwards to check it. **Restore keyboard profile...** in the tray menu, or **Restore from a backup...** on the editor's **Keyboard memory** page, writes a backup back.
- **Keyboard memory page:** **Keyboard memory**, below the profiles in the editor, shows the six keyboard profiles, which one is in use, and a picture of what this app last saved or restored in each (noted in `data\keyboard-memory.json` in the app folder). It has **Save a profile to the keyboard...**, a **Save a profile here...** link on each, and **Restore from a backup...**. What Lenovo Vantage or Lenovo Legion Toolkit stored is shown as not known.
- **While the app runs** its live colours still win; the stored layout shows when it stops. It also shows during sleep: on laptops with Modern Standby, Windows hands the keyboard back when the screen turns off, and takes it again on waking.

From a command line:

```powershell
.\LegionLightingProfiles.exe save-keyboard .\profiles\idle.json --slot 2
.\LegionLightingProfiles.exe backup-keyboard --slot 2 --out .\slot2.json
.\LegionLightingProfiles.exe restore-keyboard .\slot2.json --slot 2
```

Without `--slot`, the keyboard profile showing now is used. `--layout us` or `--layout uk` sets the Windows keyboard layout for the punctuation keys, as for `import-llt`.

### Reporting your keyboard

Only the Legion 7 16IAX7 has been tested. If you have another Legion with a per-key RGB keyboard, a report of its lights lets that model be tested without having one. In the editor, open **Settings**, choose **Report...** beside **Report your keyboard**, at the end of the page, then **Copy and open form**. It shows the whole report first, and sends nothing itself: you paste it into a [keyboard report issue](https://github.com/hemiipatu/LegionDynamicLighting/issues/new?template=keyboard_report.yml) and post it.

Or from a command line:

```powershell
.\LegionLightingProfiles.exe keyboard-report
```

It saves `data\keyboard-report.txt` in the app folder (`--out` saves it elsewhere).

A report holds the laptop model, the keyboard controller's USB product ID and version, and the code of every light. It holds no serial numbers or names. Making one only reads: it changes no light, stored profile or setting, and works without the driver or administrator rights. If the keyboard is another kind, the report says so.

Each report in `tests/keyboards/` is run through the driver's lamp code and the app's key and light bar, vent and logo detection by the tests. To add one, save it there, run `make -C tests keyboards` to write its `.lamps` file, check that, and run both sets of tests. The `made-up-` ones stand in for other layouts until real reports arrive.

### Importing from Lenovo Legion Toolkit

In LLT's **Keyboard** page, design the layout and **Export** it, then choose **New profile** > **Import from Lenovo Legion Toolkit...** in the editor, or tray icon > **Import LLT layout...**, or:

```powershell
.\LegionLightingProfiles.exe import-llt .\Warzone.json --game cod.exe --name "Call of Duty: Warzone"
```

The importer replays LLT's effects in order (later ones win, as in LLT), uses the most common key colour as `base`, the most common light bar, vent and logo colour as `accent` (with `lightBar`, `vents` or `logo` for any that differ), and maps Spectrum key codes to key names with the driver's key table. On ISO keyboards it assumes a UK Windows layout for the punctuation keys; add `--layout us` if Windows uses the US layout.

Animated effects become the nearest effect here, with their colours, speed and direction: Rainbow Wave and Color Wave become `wave`, Color Change and Smooth `colourCycle`, Color Pulse `breathing`, Type `reactive`, and Rain and Ripple keep their names. They will not look exactly the same, as LLT's run in the keyboard itself. Rainbow Screw, which turns round the keyboard, becomes a wave, with a warning; effects driven by audio or the screen are skipped, also with a warning.

## 🏗️ Architecture Diagram

```
Windows Dynamic Lighting (or a LampArray app)
        ↓  HID LampArray feature reports
hidclass.sys → mshidumdf.sys → WUDFRd
        ↓  IOCTL_UMDF_HID_* requests
LegionDynamicLighting.dll (UMDF 2, in WUDFHost)
  ├── src/core/lamparray.c   lamp table, attribute reports, colour frames
  └── src/core/spectrum.c    Spectrum packets, key map → lamp positions
        ↓  HidD_SetFeature / HidD_GetFeature (960-byte reports, ID 7)
Spectrum keyboard controller (ITE, VID 048D)
```

## 📁 Directory Structure

```
LegionDynamicLighting/
├── .github/
│   ├── ISSUE_TEMPLATE/                 (Issue forms and chooser settings)
│   ├── workflows/                      (CI, CodeQL, releases, issue triage and health checks)
│   └── pull_request_template.md        (Pull request checklist)
├── docs/
│   ├── images/                         (Screenshots for the README, the gallery and the website)
│   │   ├── gallery/                    (Screenshots only shown in the gallery)
│   │   └── light/                      (The same screenshots in the light theme)
│   ├── site/                           (Pages for hemiipatu.github.io)
│   ├── GALLERY.md                      (Screenshots of every part of the app)
│   ├── releases/                       (Introductions for the release notes)
│   └── INSTALLATION_GUIDE.md           (Signing, installation, updating and removal)
├── scripts/                          (Install and uninstall scripts for the driver and the app)
├── src/
│   ├── companion/                      (Legion Lighting Profiles: per-game layouts, C# / .NET 10)
│   │   ├── App/                        (Notification-area app: Dynamic Lighting background controller)
│   │   ├── Editor/                     (Profile editor, WinUI 3; built into the app)
│   │   ├── Core/                       (Profiles, key names, LLT import; no Windows dependencies)
│   │   ├── Package/                    (Sparse package manifest and logos, for package identity)
│   │   ├── Tests/                      (xUnit tests for Core)
│   │   └── profiles/                   (Example profiles, built into the app)
│   ├── core/                           (Portable C: LampArray model and Spectrum protocol)
│   └── driver/                         (UMDF 2 HID minidriver, INF and project)
├── tests/                              (Unit tests for src/core, run with make; keyboards/ holds keyboard reports)
├── tools/                              (package-companion.sh: builds the app into dist/; scripts its build uses)
│   └── screenshots/                    (Retakes the screenshots, with made-up profiles)
├── CONTRIBUTING.md                     (Commit message conventions)
├── LegionDynamicLighting.sln           (Visual Studio solution)
├── LICENSE
├── LICENSE-EXCEPTION.md                (Permission to share the app with Microsoft's runtime files)
├── README.md
├── SECURITY.md                         (Vulnerability reporting)
├── THIRD_PARTY_NOTICES.md              (Credits and licences of referenced work)
└── VERSION                             (Version of the driver and the app)
```

## 🧩 Components

### 1. **src/core/lamparray.c** - LampArray device model
- **Platform:** Any (portable C11)
- **Features:**
  - The HID report descriptor (Lighting and Illumination page, report IDs 1 to 6)
  - Answers attribute queries and collects multi-lamp and range colour updates into frames
  - Tracks autonomous mode
- **Best for:** anything that needs to act as a LampArray

### 2. **src/core/spectrum.c** - Spectrum keyboard protocol
- **Platform:** Any (portable C11)
- **Features:**
  - Builds and parses the keyboard's 960-byte feature reports
  - Turns the keyboard's key grid into lamps with positions in micrometres
  - Tells Windows which key each lamp is under (US, UK/ISO and Japanese layouts, detected from the keyboard), so games and apps can light individual keys
  - Marks the light bar, vent and logo lamps (codes 0x100 and up) as accent lamps, even where the keyboard puts them in its key grid, so Windows and apps do not treat them as keys
  - Packs a frame into one Aurora bitmap (up to 191 lamps, including the logo, vents and light bar)
- **Best for:** talking to the keyboard without the driver, for example in a test tool

### 3. **src/driver/** - UMDF 2 HID minidriver
- **Platform:** Windows 11 x64
- **Features:**
  - Presents the LampArray to Windows through `mshidumdf.sys`
  - Finds and opens the keyboard the same way Lenovo Legion Toolkit does
  - Limits updates to about 30 frames a second, and resends the frame every second while Windows has control
- **Best for:** using Dynamic Lighting with the keyboard

## ⚙️ Configuration

Optional `REG_DWORD` values in the device's `Device Parameters` registry key: `HKLM\SYSTEM\CurrentControlSet\Enum\<device instance path>\Device Parameters`, where the instance path is shown in Device Manager under **Details > Device instance path**. Disable and re-enable the device after changing them.

| Value | Default | Purpose |
|-------|---------|---------|
| `AuroraProfile` | the profile the keyboard is showing | Lighting profile to use for Aurora mode (Lenovo's software numbers them 1 to 6). The keyboard keeps running that profile's own lighting underneath, which shows through dimly, so a profile made for it works best, holding only Lenovo's Aurora sync effect over every light: **Settings > Keyboard profile for Windows** in Legion Lighting Profiles stores one and sets this value. Reinstalling or updating the driver clears it; the app remembers the profile chosen and, when the keyboard next appears, offers in a notification to set it again. If the keyboard's own profile key is pressed meanwhile, the driver switches it straight back to this profile and notes the one chosen. When Windows hands the lighting back, the driver switches the keyboard back to the profile it was showing before, or the one chosen meanwhile. |
| `KeyboardWidthUm` | `330000` (330 mm) | Width of the lit area, used to place lamps |
| `KeyboardHeightUm` | `115000` (115 mm) | Depth of the lit area, front to back |

## 🐛 Troubleshooting

### The device has a yellow warning in Device Manager

**Problem:** the device failed to start, usually with code 10.

**Solutions:**
1. **Check the keyboard is found:** the driver needs a HID collection with vendor `048D` and 960-byte feature reports. Other Legion keyboards (4-zone, single colour) are not supported.
2. **Check the signature is trusted:** an untrusted signature stops the driver loading (code 52). Run the uninstaller, then the installer again.

### Dynamic Lighting lists the keyboard but the colours do not change

**Problem:** Windows sends colours, but the keyboard keeps its own effect.

**Solutions:**
1. **Stop other lighting software.** Lenovo Vantage, Legion Zone and Lenovo Legion Toolkit (without `--force-disable-spectrumkb`) send their own commands to the keyboard.

## 🔒 Security

- The driver runs in user mode, inside the Windows Driver Foundation host process (`WUDFHost.exe`), not in the kernel. A crash restarts the host rather than stopping Windows.
- It opens only the Spectrum keyboard's vendor HID collection, and sends it only the lighting commands listed in `src/core/spectrum.h`.
- The tray app opens the same collection only when you save to the keyboard, back up or restore a keyboard profile, or report your keyboard. Besides read requests, it sends one command (`0xCB`, write a profile's effects), and only after asking which profile and saving a backup. **Keyboard profile for Windows** also sets the driver's `AuroraProfile` registry value, through a Windows prompt for administrator rights. Reading a stored profile also switches the keyboard to it, so the app reads the one it was on again afterwards to switch back. It never changes the keyboard's brightness or firmware.
- The driver has no network access and only reads its optional registry settings.
- The tray app's only network use is the update check: once a day, if **Check for updates automatically** is on, it reads the project's public list of releases from GitHub (`api.github.com`), sending only its name and version as the User-Agent GitHub requires. It never downloads or installs anything; a newer version is offered as a link to its release page.
- The app's install script downloads Microsoft's build tools from nuget.org, once.
- The app keeps its profiles, settings, log and keyboard backups in its own folder, and unpacks its runtime files to `%TEMP%\.net`.
- Installing it does change Windows: it adds a certificate to the machine's trusted stores, a driver package and a root-enumerated device. The installer lists these and asks first, and the uninstaller removes them all. Read the [Installation Guide](docs/INSTALLATION_GUIDE.md) before installing.

To report a vulnerability privately, see the [Security Policy](SECURITY.md).

### Automated Checks

- CI builds the driver on a Windows runner, checks the INF and the install scripts, and runs the core unit tests on Linux, on pushes and pull requests.
- CodeQL scans the driver, the app and the GitHub Actions workflows on pushes, pull requests, and weekly.
- Dependabot checks weekly for updates to the GitHub Actions and the app's NuGet packages.
- New bug reports are labelled by the part they are about, and asked for any missing version or laptop model.
- A weekly check makes sure nuget.org still has the build tools version the app's install script downloads, and opens an issue if not. While that issue is open it checks daily, and closes it once the version is back.

## 🧪 What Still Needs Testing

Tested on the Legion 7 16IAX7 (82TD), Windows 11 26H2, up to January 2027:

- The installer, and the driver opening the keyboard from `WUDFHost.exe`.
- Dynamic Lighting setting the colours of the keys, logo, vents and light bar.
- Colours show on any lighting profile; an Aurora Sync profile is not needed.
- Windows taking control again after sleep, without the device being restarted.

Not checked yet:

- Key bindings: games or apps lighting individual keys (for example W, A, S and D). On Japanese keyboards four keys that sit in different places (codes `0x4C`, `0x4D`, `0x4E` and `0x60`) are left unbound, because the sources disagree on where they are.
- Other Spectrum models and keyboard layouts. The tests run made-up US and Japanese key maps, and ones without the logo, light bar or vents; no real one but the Legion 7 16IAX7's (UK) has been seen.
- Whether the keyboard leaves Aurora mode by itself if frames stop, which the 1-second keep-alive is there to prevent.

Legion Lighting Profiles, on the same laptop:

- **Tested:** switching layouts with games, the idle layout, the profile editor with its live colours on the keyboard, **Save to keyboard** with fixed colours and a wave, **Report your keyboard**, the notification when Lenovo Legion Toolkit may take the keyboard, installing with `Install-LegionLightingProfiles.ps1`, and the editor with Narrator and a contrast theme.
- **Not checked yet:**
  - **Start with Windows**.
  - How the other effects saved to the keyboard look, and how close they are to the app's own.
  - Animated effects imported from a real Lenovo Legion Toolkit export, and how close they look to the originals.
  - The notification when Lenovo Vantage or Legion Zone may take the keyboard.
  - The notification when the keyboard is not found. The check behind it was tried on Windows against a working driver, a missing one and a left-over device.

Tried and dropped: showing the logo, vents and light bar as separate Dynamic Lighting devices. Windows named every one after the PC and showed the same picture, because a root-enumerated device belongs to the PC's own device container, and the lighting became unreliable. Settings can only colour a whole device, so separate zones would need an app that sets individual lamps.

## 🛠️ Building

### Requirements

- **Driver:** Visual Studio 2022 with the Windows Driver Kit (WDK) 10.0.26100 and its Visual Studio extension. The CI `windows-2022` runner has both, so a build needs nothing installed locally.
- **Core tests:** any C11 compiler and `make` (Linux, WSL or macOS).
- **Legion Lighting Profiles:** the .NET 10 SDK or later, on Windows or Linux (the Windows-only app builds on Linux with `EnableWindowsTargeting`).

### Build

```bash
# Core unit tests (Linux or WSL)
make -C tests
```

```powershell
# Driver (Developer PowerShell for Visual Studio, with the WDK)
msbuild LegionDynamicLighting.sln /p:Configuration=Release /p:Platform=x64
```

The driver package (`LegionDynamicLighting.inf`, `.dll`, `.cat`) is written under `build\x64\Release\`. The build does not sign it.

```bash
# Legion Lighting Profiles: tests, then the app into dist/LegionLightingProfiles/ with a zip and checksum
dotnet test src/companion/Tests/Tests.csproj
tools/package-companion.sh
```

### Screenshots

The screenshots in `docs/images/` come from the built app and the made-up profiles in `tools/screenshots/profiles/`,
with the keyboard preview off, so they need no keyboard and leave its lighting alone. The
[Gallery](docs/GALLERY.md)'s own are in `docs/images/gallery/`. After a change to the editor, build the app, then
retake them on Windows with:

```powershell
powershell -ExecutionPolicy Bypass -File tools\screenshots\take.ps1
```

It copies the app to `dist\screenshots`, opens the editor there and steps through it with UI Automation, without
moving the mouse or pressing keys. Each picture is copied from the screen, so leave it alone until the script ends.
The ones in the repository were taken at 150% display scale.

## 📚 File Reference

| File | Purpose | Platform |
|------|---------|----------|
| `src/core/lamparray.c`, `.h` | HID LampArray descriptor and report handling | All |
| `src/core/spectrum.c`, `.h` | Spectrum keyboard protocol and lamp layout | All |
| `src/driver/Driver.c`, `.h` | UMDF 2 HID minidriver: device setup, HID requests, frame pacing | Windows |
| `src/driver/Keyboard.c`, `.h` | Finds and talks to the keyboard through the Win32 HID API | Windows |
| `src/driver/LegionDynamicLighting.inx` | INF template (the build stamps it into `LegionDynamicLighting.inf`) | Windows |
| `src/driver/LegionDynamicLighting.vcxproj` | Driver project | Windows |
| `src/driver/LegionDynamicLighting.rc` | DLL version information | Windows |
| `scripts/Install-LegionDynamicLighting.ps1` | Checks the PC, signs the catalog with a local certificate, creates the device and installs the driver | Windows |
| `scripts/Uninstall-LegionDynamicLighting.ps1` | Removes the device, driver package and certificate, and checks nothing is left | Windows |
| `tests/test_core.c`, `tests/Makefile` | Unit tests for `src/core` | All |
| `tests/keyboards/` | Keyboard reports (`.txt`) and the lamps the driver makes from them (`.lamps`) | All |
| `src/companion/App/` | Legion Lighting Profiles: tray menu, game detection, Dynamic Lighting control, the keyboard's own memory | Windows |
| `src/companion/Editor/` | Profile editor (WinUI 3), a library the app opens | Windows |
| `src/companion/Core/` | Profile format, key names, profile choice, frame planning, LLT import, editor keyboard layout and profile model, settings, backups and where files are kept | All |
| `src/companion/Tests/` | Unit tests for `src/companion/Core` | All |
| `src/companion/Package/AppxManifest.xml` | Sparse package manifest: package identity and the Dynamic Lighting extension | Windows |
| `src/companion/profiles/` | Example profiles (an idle layout and some styles), built into the app | All |
| `scripts/Install-LegionLightingProfiles.ps1` | Packs, signs and registers the app's sparse package | Windows |
| `scripts/Uninstall-LegionLightingProfiles.ps1` | Removes the app's package registration | Windows |
| `tools/package-companion.sh` | Builds the app into `dist/LegionLightingProfiles/` with a zip and checksum | Windows, WSL |
| `tools/merge-resources.py` | Merges WinUI's resource files for the app | Windows, WSL |
| `tools/merge-manifests.py` | Stands in for `mt.exe` when the app is built in WSL | WSL |
| `tools/make-icons.py` | Redraws the app icon and its logos in `src/companion/Package/Assets` (needs Pillow) | Windows, WSL |
| `tools/screenshots/take.ps1` | Retakes the screenshots in `docs/images/` | Windows |
| `.github/workflows/ci.yml` | Builds the driver and the app, runs the unit tests and checks the app's package manifest | All |
| `.github/workflows/codeql.yml` | CodeQL security analysis | All |
| `.github/workflows/release.yml` | Builds and publishes a release, run by hand | All |
| `.github/workflows/issue_triage.yml` | Labels new bug reports and asks for missing details | All |
| `.github/workflows/source_health.yml` | Weekly check that nuget.org still has the build tools the app's installer downloads | All |
| `.github/dependabot.yml` | Weekly GitHub Actions and NuGet updates | All |
| `.github/ISSUE_TEMPLATE/config.yml` | Issue chooser settings and support links | All |
| `.github/ISSUE_TEMPLATE/bug_report.yml` | Form for reporting bugs | All |
| `.github/ISSUE_TEMPLATE/feature_request.yml` | Form for suggestions and build problems | All |
| `.github/ISSUE_TEMPLATE/keyboard_report.yml` | Form for sharing a keyboard report from another laptop | All |
| `.github/pull_request_template.md` | Pull request checklist | All |
| `docs/INSTALLATION_GUIDE.md` | Signing, installation, updating and removal | All |
| `docs/releases/` | Introductions for the release notes, one file per version | All |
| `docs/GALLERY.md` | Screenshots of every part of the app, for showing it off | All |
| `docs/images/` | Screenshots used in this file, the gallery and the website, in both themes | All |
| `docs/site/` | Pages for the website, [hemiipatu.github.io](https://hemiipatu.github.io/) | All |
| `CONTRIBUTING.md` | Commit message and release conventions | All |
| `SECURITY.md` | How to report a vulnerability privately | All |
| `THIRD_PARTY_NOTICES.md` | Credits and licences of referenced work | All |
| `VERSION` | Version of the driver and the app | All |
| `.editorconfig` | Line endings, indentation and encoding for editors | All |
| `LICENSE` | GPL v3 License | All |
| `LICENSE-EXCEPTION.md` | Permission to share the app with Microsoft's runtime files | All |
| `README.md` | This file | All |

## 📄 License

This project is licensed under the **GNU General Public License v3.0**. See [LICENSE](LICENSE) file for details. An additional permission in [LICENSE-EXCEPTION.md](LICENSE-EXCEPTION.md) allows it to be shared with the Microsoft files Legion Lighting Profiles needs.

Those files, from the Windows App SDK and the Windows SDK, are in the app's download and stay under Microsoft's terms, which you accept for them by using the app. The terms and the credits for other work are in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md); the download has the licences in its `licences` folder.

## 🤝 Contributing

To report issues or suggest improvements:

1. **Check existing issues:** [https://github.com/hemiipatu/LegionDynamicLighting/issues](https://github.com/hemiipatu/LegionDynamicLighting/issues)
2. **Submit a new issue:** [https://github.com/hemiipatu/LegionDynamicLighting/issues/new/choose](https://github.com/hemiipatu/LegionDynamicLighting/issues/new/choose)
3. **Provide details:**
   - Operating system and version
   - LegionDynamicLighting version
   - Laptop model and machine type (for example 82TD)
   - Full error message or description of unexpected behaviour
   - Steps to reproduce the issue

See [CONTRIBUTING.md](CONTRIBUTING.md) for commit message conventions.

## 🔗 Related Resources

- [Dynamic Lighting devices (Microsoft Learn)](https://learn.microsoft.com/en-us/windows-hardware/design/component-guidelines/dynamic-lighting-devices)
- [HID Usage Tables 1.4, Lighting and Illumination page (USB-IF)](https://www.usb.org/sites/default/files/hut1_4.pdf)
- [Lenovo Legion Toolkit](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit)
- [Using Dynamic Lighting in apps: LampArray and background control (Microsoft Learn)](https://learn.microsoft.com/windows/uwp/devices-sensors/lighting-dynamic-lamparray)
- [LampArray sample (Microsoft)](https://github.com/microsoft/Windows-universal-samples/tree/main/Samples/LampArray)
- [vhidmini2 UMDF sample (Microsoft)](https://github.com/microsoft/Windows-driver-samples/tree/main/hid/vhidmini2)

---

**Last Updated:** January 2027
