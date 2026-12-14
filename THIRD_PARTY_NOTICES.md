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

The Spectrum keyboard protocol (packet layouts, operation codes and how the keyboard is found) is taken from [LenovoLegionToolkit-Team/LenovoLegionToolkit](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit), licensed under the GNU General Public License v3.0. No code is copied; `src/core/spectrum.c` reimplements the protocol in C, and `src/companion/Core/SpectrumProtocol.cs` reimplements the packets for reading and writing the keyboard's stored profiles in C#.

Legion Lighting Profiles reads the Spectrum profile files LLT exports (a list of effects with colours and key codes, from [BartoszCichecki/LenovoLegionToolkit](https://github.com/BartoszCichecki/LenovoLegionToolkit), GPL v3.0). No code is copied; `src/companion/Core/LltConverter.cs` reads the format.

## OpenRGB

The key codes of the Legion 7 Gen 7 and 8 keyboard and the key each belongs to, used to tell Windows which key each lamp is under, come from `Controllers/LenovoControllers/LenovoDevices.h` in [OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB), licensed under the GNU General Public License v2.0. No code is copied; `src/core/spectrum.c` holds a table of the codes and their standard HID key usages.

## Microsoft Windows-driver-samples

The UMDF 2 HID minidriver structure (how `mshidumdf.sys` passes HID requests, and the INF sections it needs) follows the `hid/vhidmini2` sample in [microsoft/Windows-driver-samples](https://github.com/microsoft/Windows-driver-samples), licensed under the Microsoft Public License. The sample was used as a reference; the driver and INF were written for this project.

## Microsoft Windows-universal-samples

How Legion Lighting Profiles declares itself a Dynamic Lighting background controller (the `com.microsoft.windows.lighting` app extension in `src/companion/Package/AppxManifest.xml`) follows the `Samples/LampArray` sample in [microsoft/Windows-universal-samples](https://github.com/microsoft/Windows-universal-samples), licensed under the MIT License. No code is copied.

## Microsoft Windows App SDK (WinUI 3)

The profile editor is built with [Microsoft.WindowsAppSDK.WinUI](https://www.nuget.org/packages/Microsoft.WindowsAppSDK.WinUI), and the app's download contains its runtime files. They are Microsoft's, under the Microsoft Software License Terms for the Windows App SDK, not under this project's licence; [LICENSE-EXCEPTION.md](LICENSE-EXCEPTION.md) allows the app to be shared with them. By using the app you accept those terms for Microsoft's files. They are in the download as `licences/WindowsAppSDK/license.txt`, with Microsoft's notices for the open source parts beside them.

## Microsoft Windows SDK projection for .NET

The app calls Windows through `Microsoft.Windows.SDK.NET.dll` from [Microsoft.Windows.SDK.NET.Ref](https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref), which is in the app's download. It is Microsoft's, under the [Microsoft Software License Terms for the Windows SDK](https://aka.ms/WinSDKLicenseURL), and is one of the files Microsoft [allows apps to include](https://learn.microsoft.com/en-us/legal/windows-sdk/redist). By using the app you accept those terms for it. [LICENSE-EXCEPTION.md](LICENSE-EXCEPTION.md) covers it too. `WinRT.Runtime.dll`, from the same package, is built from [microsoft/CsWinRT](https://github.com/microsoft/CsWinRT), licensed under the MIT License.

## Microsoft Edge WebView2

The Windows App SDK brings `WebView2Loader.dll` and `Microsoft.Web.WebView2.Core.dll` from [Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) into the app's download. The app does not use them itself. They are under a BSD 3-clause licence, in the download as `licences/WebView2/LICENSE.txt`.

## .NET

The app's download contains the [.NET](https://github.com/dotnet/runtime) and [Windows Forms](https://github.com/dotnet/winforms) runtimes, licensed under the MIT License. Their licences and notices are in the download under `licences/DotNet` and `licences/WindowsDesktop`.

## Microsoft Windows SDK Build Tools

`Install-LegionLightingProfiles.ps1` downloads the [Microsoft.Windows.SDK.BuildTools](https://www.nuget.org/packages/Microsoft.Windows.SDK.BuildTools) package from nuget.org on the user's PC, and uses `makeappx.exe` and `signtool.exe` from it to pack and sign the app's sparse package. The package is used under Microsoft's licence terms shown on nuget.org; it is not included in this repository or in the app's download. Building the app also uses `makepri.exe` from this package.

## xUnit.net

The tests in `src/companion/Tests` use [xUnit.net](https://github.com/xunit/xunit), licensed under the Apache License 2.0. It is used only to run the tests and is not shipped with the app.
