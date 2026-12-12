#!/usr/bin/env -S python3 -I
"""Merges WinUI's resource indexes into the resources.pri an unpackaged app loads.

    merge-resources.py <makepri.exe> <work folder> <output.pri> <input.pri>...

makepri.exe comes from the Windows SDK build tools NuGet package. It is a Windows program,
so on Linux this needs WSL, and the work folder has to be on a Windows drive.
"""
import pathlib
import shutil
import subprocess
import sys

CONFIG = """<?xml version="1.0" encoding="utf-8"?>
<resources targetOsVersion="10.0.0" majorVersion="1">
  <index root="\\" startIndexAt="pri.resfiles">
    <default>
      <qualifier name="Language" value="en-GB"/>
      <qualifier name="Contrast" value="standard"/>
      <qualifier name="Scale" value="200"/>
      <qualifier name="HomeRegion" value="001"/>
      <qualifier name="TargetSize" value="256"/>
      <qualifier name="LayoutDirection" value="LTR"/>
      <qualifier name="DXFeatureLevel" value="DX9"/>
      <qualifier name="Configuration" value=""/>
      <qualifier name="AlternateForm" value=""/>
      <qualifier name="Platform" value="UAP"/>
    </default>
    <indexer-config type="RESFILES" qualifierDelimiter="."/>
    <indexer-config type="PRI"/>
  </index>
</resources>
"""


def windows(path):
    if sys.platform == "win32":
        return str(path)
    return subprocess.run(["wslpath", "-w", str(path)], check=True, capture_output=True, text=True).stdout.strip()


if len(sys.argv) < 5:
    sys.exit(__doc__)
makepri, work, output = sys.argv[1], pathlib.Path(sys.argv[2]).resolve(), pathlib.Path(sys.argv[3]).resolve()
shutil.rmtree(work, ignore_errors=True)
(work / "in").mkdir(parents=True)
for name in sys.argv[4:]:
    shutil.copy(name, work / "in")
names = sorted(pathlib.Path(p).name for p in sys.argv[4:])
(work / "in" / "pri.resfiles").write_text("".join(n + "\r\n" for n in names), newline="")
(work / "priconfig.xml").write_text(CONFIG)
output.unlink(missing_ok=True)
result = subprocess.run([makepri, "new", "/pr", windows(work / "in"), "/cf", windows(work / "priconfig.xml"),
                         "/of", windows(work) + "\\" + output.name, "/in", "LegionLightingEditor", "/o"], capture_output=True)
merged = work / output.name
# An empty index is about 700 bytes and only fails later, when the app starts.
if result.returncode != 0 or not merged.exists() or merged.stat().st_size < 100_000:
    sys.exit("makepri did not merge the indexes:\n" + result.stdout.decode("utf-16-le", "replace") + result.stderr.decode("utf-16-le", "replace"))
shutil.move(merged, output)
