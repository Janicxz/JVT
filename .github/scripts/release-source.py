#!/usr/bin/env python3
"""Archive the exact tested JVT source and the shipped LGPL Flyleaf source."""
import hashlib
import io
import re
import subprocess
import sys
import zipfile
from pathlib import Path
from urllib.request import urlopen

FLYLEAF = "7ae33108ef766e2a5e9652e09b1685098ee366ef"
FLYLEAF_SHA256 = "e9e9c9aaf1151783cfa842cce94c1b8a1a4de921f23925d2d690d3e63c00a274"
CAP = 50 * 1024 * 1024


def make_source(repository, commit, flyleaf, output):
    if not re.fullmatch(r"[a-f0-9]{40}", commit) or hashlib.sha256(flyleaf).hexdigest() != FLYLEAF_SHA256:
        raise ValueError("Invalid JVT commit or Flyleaf archive digest")
    # Site/demo media is not needed to build/install JVT and may depict third-party material.
    archive = subprocess.check_output([
        "git", "-C", str(repository), "archive", "--format=zip", f"--prefix=JVT-{commit}/", commit,
        ".", ":(exclude)docs/media/**", ":(exclude)docs/demo.gif", ":(exclude)docs/demo-poster.webp",
    ])
    output.write_bytes(archive)
    with zipfile.ZipFile(io.BytesIO(flyleaf)) as upstream, zipfile.ZipFile(output, "a", compression=zipfile.ZIP_DEFLATED) as result:
        for entry in upstream.infolist():
            if entry.is_dir():
                continue
            root, sep, relative = entry.filename.partition("/")
            if root != "Flyleaf-" + FLYLEAF or not sep or ".." in relative.split("/"):
                raise ValueError("Unexpected Flyleaf archive path")
            if relative.startswith("FlyleafLib/") or relative in {
                "Directory.Build.targets", "LICENSE.txt", "README.md", "Images/Flyleaf.png",
            }:
                if Path(relative).suffix.lower() in {".dll", ".exe", ".so", ".dylib", ".lib", ".mp4"}:
                    raise ValueError("Flyleaf source contains an unexpected binary")
                result.writestr(f"third-party/Flyleaf-{FLYLEAF}/{relative}", upstream.read(entry))
        top = f"JVT-{commit}/"
        for required in ("LICENSE", "LICENSING.md", "JVTWpf/JVTWpf.csproj", "JVTWpf/packages.lock.json",
                         ".github/workflows/windows-build.yml", "packaging/installer/JVT.nsi",
                         "packaging/installer/Build-Installer.ps1", "packaging/THIRD-PARTY-NOTICES.md"):
            if top + required not in result.namelist():
                raise ValueError("Missing source file: " + required)
        for required in ("FlyleafLib/FlyleafLib.csproj", "LICENSE.txt", "Directory.Build.targets"):
            if f"third-party/Flyleaf-{FLYLEAF}/{required}" not in result.namelist():
                raise ValueError("Missing Flyleaf source file: " + required)
        result.writestr("SOURCE-README.txt",
            f"JVT source commit: {commit}\n"
            f"FlyleafLib 3.11.18 source revision: {FLYLEAF}\n"
            "Only the shipped FlyleafLib library source and its build files/assets are included; not its demo apps, plugins or native FFmpeg.\n"
            "The pinned Flyleaf checkout has the preceding package version in its project file; pass -p:Version=3.11.18 when rebuilding it.\n"
            "The JVT snapshot excludes website demo/screenshot media not needed to build the app.\n"
            "See LICENSING.md, DEVELOPMENT.md and packaging/THIRD-PARTY-NOTICES.md inside the JVT source folder.\n")
        if result.testzip() is not None:
            raise ValueError("Source archive CRC check failed")


if __name__ == "__main__":
    repository, commit, destination = sys.argv[1:]
    with urlopen(f"https://codeload.github.com/SuRGeoNix/Flyleaf/zip/{FLYLEAF}", timeout=90) as response:
        payload = response.read(CAP + 1)
    if len(payload) > CAP:
        raise ValueError("Flyleaf source archive exceeded its size cap")
    make_source(Path(repository), commit, payload, Path(destination))
