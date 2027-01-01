---
title: Give each game its own layout
description: Set up Legion Lighting Profiles, which shows a different keyboard layout for each game.
---

Legion Lighting Profiles shows your own layout while a game is in front, and your idle layout the rest of the time. It needs [the driver](../INSTALLATION_GUIDE.md) and Windows 11 build 23466 or later.

## Install the app

### Step 1: Export your Legion Toolkit layouts

Skip this if you don't use Lenovo Legion Toolkit, or don't want to reuse its layouts. The `--force-disable-spectrumkb` argument hides its keyboard page, so export each layout (**Keyboard** page, **Export**) before adding the argument, or remove it for a moment.

### Step 2: Download the app

Download `LegionLightingProfiles-<version>-x64.zip` from the same [release](https://github.com/hemiipatu/LegionDynamicLighting/releases) as the driver. Extract it and move the `LegionLightingProfiles` folder inside it somewhere it can stay, for example `E:\Apps\LegionLightingProfiles`, because the app runs from there.

### Step 3: Register it with Windows

In PowerShell in that folder, without administrator rights:

```powershell
powershell -ExecutionPolicy Bypass -File .\Install-LegionLightingProfiles.ps1
```

This signs a small package for the app with the driver's certificate and registers it for your account, so Windows lets it control lights in the background. To do that it downloads Microsoft's build tools from nuget.org into a temporary folder and checks them. Nothing else is installed.

### Step 4: Let it control the lights

Start the app from the Start menu, then choose it in **Settings > Personalization > Dynamic Lighting > Background light control**.

## Make a layout

### Step 1: Create a profile

Double-click the app's icon in the notification area, then choose **+** beside **Profiles**. Start blank, from an example or from a Lenovo Legion Toolkit layout.

### Step 2: Colour the keys

Click or drag across keys, then choose a colour. Your keyboard shows each change as you make it.

### Step 3: Choose the game

**Add game** lists running programs and the games Windows knows. A profile with no games is your idle layout.

### Step 4: Save it

The layout appears whenever that game is in front.

![The profile editor showing the Rainbow wave idle layout](../images/editor.png "The Rainbow wave example, used as the idle layout")

## Effects

| Effect | What it does |
| :--- | :--- |
| Gradient | A fixed blend of colours across the keys |
| Wave | Bands of colour, or a rainbow, moving across |
| Breathing | Fades in and out, through each colour |
| Colour cycle | All the keys move through the colours together |
| Ripple | A ring spreads out from each key you press |
| Reactive | A key lights when pressed, then fades |
| Starlight | Random keys twinkle |
| Rain | Drops fall down the columns |

Ripple and Reactive watch for key presses only while they are showing. Nothing you type is stored or sent.

## Keep a layout in the keyboard

The keyboard has six profiles of its own. **Save to keyboard...** stores a layout in one of them, so it shows even when the app isn't running. The app backs up what was there first.

## If the app can't light the keyboard

The app's menu says why, and links to the steps to fix it.

- **Not installed:** the app was started without being registered. Run the install script again from the folder the app is in.
- **Pick this app under Dynamic Lighting:** Windows hasn't handed it the keyboard yet. Choose it under **Background light control**.
- **The keyboard is not found:** the driver is not installed, not running or not listed by Dynamic Lighting. Choose the message for the steps.

## Update the app

Choose **Exit** in the app's menu, then copy the new version's files over the ones in your app folder and run `Install-LegionLightingProfiles.ps1` there again. Don't delete the old folder first, because your profiles are in it. See [Updating](../INSTALLATION_GUIDE.md#-updating).

## Remove the app

```powershell
powershell -ExecutionPolicy Bypass -File .\Uninstall-LegionLightingProfiles.ps1
```

Your profiles stay in the folder. Removing the driver also removes the certificate the app is signed with, so after reinstalling the driver, run `Install-LegionLightingProfiles.ps1` again.
