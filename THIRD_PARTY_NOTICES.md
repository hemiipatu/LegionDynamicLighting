# Third-Party Notices

LegionDynamicLighting is licensed under the GNU General Public License v3.0 (see [LICENSE](LICENSE)). It builds on the work below.

## Microsoft ArduinoHidForWindows

The HID LampArray report descriptor in `src/core/lamparray.c` follows the layout of `src/LampArrayReportDescriptor.h` from [microsoft/ArduinoHidForWindows](https://github.com/microsoft/ArduinoHidForWindows).

```
MIT License

Copyright (c) Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Lenovo Legion Toolkit

The Spectrum keyboard protocol (packet layouts, operation codes and how the keyboard is found) is taken from [LenovoLegionToolkit-Team/LenovoLegionToolkit](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit), licensed under the GNU General Public License v3.0. No code is copied; `src/core/spectrum.c` reimplements the protocol in C.

## OpenRGB

The key codes of the Legion 7 Gen 7 and 8 keyboard and the key each belongs to, used to tell Windows which key each lamp is under, come from `Controllers/LenovoControllers/LenovoDevices.h` in [OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB), licensed under the GNU General Public License v2.0. No code is copied; `src/core/spectrum.c` holds a table of the codes and their standard HID key usages.

## Microsoft Windows-driver-samples

The UMDF 2 HID minidriver structure (how `mshidumdf.sys` passes HID requests, and the INF sections it needs) follows the `hid/vhidmini2` sample in [microsoft/Windows-driver-samples](https://github.com/microsoft/Windows-driver-samples), licensed under the Microsoft Public License. The sample was used as a reference; the driver and INF were written for this project.
