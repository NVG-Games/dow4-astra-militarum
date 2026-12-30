"""Packs the built plugin into a mod archive that DoW4 Mod Manager installs as is.

Usage: python tools/package.py [build dir] [out dir]
Layout of the archive:
  BepInEx/plugins/AstraMilitarum/AstraMilitarum.dll
  BepInEx/plugins/AstraMilitarum/manifest.json
  BepInEx/plugins/AstraMilitarum/content/*, lang/*   (when present)
  BepInEx/plugins/AstraMilitarum/LICENSE, README.md
Nothing from the game goes into the archive.
"""
import hashlib
import json
import os
import re
import sys
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PLUGIN = "BepInEx/plugins/AstraMilitarum"


def version():
    text = open(os.path.join(ROOT, "src", "AstraMilitarum", "Plugin.cs"), encoding="utf-8").read()
    return re.search(r'public const string Version = "([^"]+)"', text).group(1)


def supported_builds():
    text = open(os.path.join(ROOT, "src", "AstraMilitarum", "Plugin.cs"), encoding="utf-8").read()
    block = re.search(r"SupportedBuilds = \{([^}]*)\}", text).group(1)
    return re.findall(r'"([^"]+)"', block)


def content_files():
    for folder in ("content", "lang"):
        base = os.path.join(ROOT, folder)
        for dirpath, _, files in os.walk(base):
            for name in sorted(files):
                full = os.path.join(dirpath, name)
                yield full, f"{PLUGIN}/{os.path.relpath(full, ROOT).replace(os.sep, '/')}"


def main(build_dir, out_dir):
    ver = version()
    dll = os.path.join(build_dir, "AstraMilitarum.dll")
    if not os.path.exists(dll):
        sys.exit(f"{dll} not found: build the plugin first")
    files = [(dll, f"{PLUGIN}/AstraMilitarum.dll"),
             (os.path.join(ROOT, "LICENSE"), f"{PLUGIN}/LICENSE"),
             (os.path.join(ROOT, "README.md"), f"{PLUGIN}/README.md")] + list(content_files())

    # The content hash covers everything that can change the simulation; peers in a match must agree on it.
    h = hashlib.sha256()
    for src, dest in sorted(files, key=lambda f: f[1]):
        if dest.endswith(("README.md", "LICENSE")):
            continue
        h.update(dest.encode())
        h.update(open(src, "rb").read())
    manifest = {
        "id": "astra-militarum",
        "name": "Astra Militarum",
        "version": ver,
        "supportedGameBuilds": supported_builds(),
        "contentHash": h.hexdigest(),
        "generated": ["imported"],  # folders the plugin fills by itself; the manager deletes them with the mod
        "homepage": "https://github.com/NVG-Games/dow4-astra-militarum",
    }

    os.makedirs(out_dir, exist_ok=True)
    target = os.path.join(out_dir, f"AstraMilitarum-{ver}.zip")
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for src, dest in files:
            z.write(src, dest)
        z.writestr(f"{PLUGIN}/manifest.json", json.dumps(manifest, indent=2) + "\n")
    digest = hashlib.sha256(open(target, "rb").read()).hexdigest()
    with open(target + ".sha256", "w", encoding="ascii", newline="\n") as f:
        f.write(f"{digest}  {os.path.basename(target)}\n")
    print(f"{target}\n{digest}\ncontent hash {manifest['contentHash']}")


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "out", "plugin"),
         sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, "out"))
