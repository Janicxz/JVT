#!/usr/bin/env python3
"""Regenerate JVT.ico from the vector master (requires Inkscape and Pillow)."""
from pathlib import Path
import struct
import subprocess
import tempfile

from PIL import Image

ASSETS = Path(__file__).resolve().parents[2] / "JVTWpf" / "Assets"
SIZES = (16, 24, 32, 48, 64, 128, 256)


def main():
    directory = bytearray(struct.pack("<HHH", 0, 1, len(SIZES)))
    images = bytearray()
    start = len(directory) + 16 * len(SIZES)
    with tempfile.TemporaryDirectory() as work:
        for size in SIZES:
            png = Path(work) / f"{size}.png"
            subprocess.run(
                ["inkscape", str(ASSETS / "JVT.svg"), "--export-area-page",
                 f"--export-width={size}", f"--export-height={size}",
                 f"--export-filename={png}"],
                check=True,
            )
            # Use explicit PNG for all sizes. A 32-bit RGBA frame retains alpha.
            with Image.open(png) as render:
                render.convert("RGBA").save(png, format="PNG", optimize=True)
            data = png.read_bytes()
            directory.extend(struct.pack(
                "<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32,
                len(data), start + len(images)
            ))
            images.extend(data)
    (ASSETS / "JVT.ico").write_bytes(directory + images)


if __name__ == "__main__":
    main()
