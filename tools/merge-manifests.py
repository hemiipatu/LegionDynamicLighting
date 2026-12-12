#!/usr/bin/env -S python3 -I
"""Merges application manifests, standing in for the Windows SDK's mt.exe so the editor builds on Linux.

Takes the same arguments the Windows App SDK build passes to mt.exe:
    merge-manifests.py -nologo -manifest a.manifest [b.manifest ...] -out:merged.manifest
"""
import sys
import xml.etree.ElementTree as ET

inputs, output, reading = [], None, False
for arg in sys.argv[1:]:
    if arg.startswith("-out:"):
        output, reading = arg[5:], False
    elif arg == "-manifest":
        reading = True
    elif arg.startswith("-"):
        reading = False
    elif reading:
        inputs.append(arg)
if not inputs or not output:
    sys.exit("usage: merge-manifests.py -manifest <in>... -out:<out>")

root = ET.parse(inputs[0]).getroot()
for path in inputs[1:]:
    for child in ET.parse(path).getroot():
        root.append(child)
# Windows requires the root element in the default namespace.
ET.register_namespace("", "urn:schemas-microsoft-com:asm.v1")
ET.ElementTree(root).write(output, encoding="utf-8", xml_declaration=True)
