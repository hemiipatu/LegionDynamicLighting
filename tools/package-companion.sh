#!/usr/bin/env bash
# Builds Legion Lighting Profiles into dist/LegionLightingProfiles/ (self-contained win-x64,
# single file, with the example profiles built in) with its package manifest, licences and
# install scripts, then zips it beside the folder with a SHA-256 checksum. Runs in WSL or on Windows (Git Bash), as WinUI needs makepri.exe.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
app="$root/src/companion"
out="$root/dist/LegionLightingProfiles"
dotnet="${DOTNET:-dotnet}"

version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$app/Directory.Build.props")"
manifest_version="$(sed -n 's:.*Version="\([0-9.]*\)".*ProcessorArchitecture.*:\1:p;/<Identity/,/\/>/s:^ *Version="\([0-9.]*\)".*:\1:p' "$app/Package/AppxManifest.xml" | head -n1)"
if [[ "$manifest_version" != "$version.0" ]]; then
    echo "Version mismatch: Directory.Build.props has $version, Package/AppxManifest.xml has $manifest_version (expected $version.0)" >&2
    exit 1
fi

rm -rf "$out" "$out.zip" "$out.zip.sha256"
"$dotnet" publish "$app/App/App.csproj" -c Release -o "$out" --nologo -v quiet
rm -f "$out"/*.pdb

cp -r "$app/Package" "$out/Package"
# A sparse package's logos are read from the app's own folder (its external location),
# not from the package, so they go next to the exe as well.
cp -r "$app/Package/Assets" "$out/Assets"
cp "$root/LICENSE" "$root/LICENSE-EXCEPTION.md" "$root/THIRD_PARTY_NOTICES.md" "$out/"
for licence in WindowsAppSDK/license.txt WebView2/LICENSE.txt DotNet/LICENSE.TXT WindowsDesktop/LICENSE; do
    [[ -s "$out/licences/$licence" ]] || { echo "Missing licences/$licence" >&2; exit 1; }
done
cp "$root/scripts/Install-LegionLightingProfiles.ps1" "$root/scripts/Uninstall-LegionLightingProfiles.ps1" "$out/"

(cd "$out/.." && python3 -I -c '
import os, sys, zipfile
src, dst = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(dst, "w", zipfile.ZIP_DEFLATED) as z:
    for base, _, files in os.walk(src):
        for f in sorted(files):
            p = os.path.join(base, f)
            z.write(p, os.path.relpath(p, os.path.dirname(src)))
' LegionLightingProfiles LegionLightingProfiles.zip
 sha256sum LegionLightingProfiles.zip > LegionLightingProfiles.zip.sha256)

echo "Built Legion Lighting Profiles $version:"
(cd "$out" && find . -type f | sort | sed 's:^\./:  :')
cat "$out.zip.sha256"
