---
title: Let Windows light your Legion keyboard
description: Lets Windows Dynamic Lighting control the per-key RGB keyboard on Lenovo Legion laptops from before 2025, with a layout for each game.
---

Lenovo Legion laptops from before 2025 don't show up in Windows' Dynamic Lighting. This driver adds them, and its companion app gives each game its own layout.

<!-- keyboard -->

## Not released yet

Version 0.1.0 is being prepared. Test builds are available now, from GitHub, if you are signed in there. It has been tested on one laptop, the Legion 7 16IAX7.

**[Install a test build](../INSTALLATION_GUIDE.md)** [Check your keyboard is supported](keyboards.md)

<!-- columns -->

### The driver

Adds the keyboard to **Settings > Personalization > Dynamic Lighting**, with one light per key. When Windows lets go, the keyboard returns to its own lighting.

### Legion Lighting Profiles

An app for the notification area. It shows your layout while a game is in front, and your idle layout the rest of the time. [Set up game layouts](profiles.md)

<!-- /columns -->

![The profile editor: profiles on the left, the keyboard in the middle and layers such as Movement and Weapons on the right](../images/gallery/shooter-dark.png "The profile editor, with a layout for a shooter")

## What it changes on your PC

The installer adds a driver, one device and a certificate made on your PC, and trusts that certificate in Windows. It lists the changes and asks before making them. The uninstaller removes them all.

The driver runs outside the Windows kernel and never uses the network.
