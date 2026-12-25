---
title: Supported keyboards
description: Which Lenovo Legion keyboards work with LegionDynamicLighting, and how to check yours.
---

It works with Legion keyboards that use Lenovo's Spectrum per-key lighting. Only the Legion 7 16IAX7 has been tested.

## Which models

| Keyboard | Usually found on | Works? |
| :--- | :--- | :--- |
| **Spectrum per-key RGB** | Legion 7 from 2021 to 2024, some Legion 5 Pro and 7i | Yes. Tested on the Legion 7 16IAX7 (82TD); other models are not tested yet |
| **4-zone RGB** | Many Legion 5 and 5 Pro | No, it works in a different way |
| **White backlight** | Lower-priced models | No, there is no colour to control |
| **Corsair iCUE** | Some Legion 7 from 2020 and 2021 | No, it is Corsair's hardware |
| **2025 and later** | Current models | Not needed. These appear to support Dynamic Lighting already |

Model coverage follows Lenovo Legion Toolkit's documentation.

## Check yours

In Device Manager, open **Human Interface Devices**. Look for **HID-compliant vendor-defined device** entries with hardware IDs that start with `HID\VID_048D`. A per-key Spectrum page in Lenovo Legion Toolkit is another sign.

## Help test another model

If you have a different Legion with per-key lighting, a report lets that model be tested without the laptop. In [the app](profiles.md), open **Settings** and choose **Report...** beside **Report your keyboard**. You see the whole report before you post it, and it holds no names or serial numbers.

[Open a keyboard report on GitHub](https://github.com/hemiipatu/LegionDynamicLighting/issues/new?template=keyboard_report.yml)
