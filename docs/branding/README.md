# JVT app icon

The play triangle sits between two trim markers. The editable source is
[`JVT.svg`](../../JVTWpf/Assets/JVT.svg); Windows consumes the generated
[`JVT.ico`](../../JVTWpf/Assets/JVT.ico).

To regenerate the ICO after editing the SVG, install Inkscape and Pillow, put
`inkscape` on PATH, then run `python docs/branding/generate-icon.py` from the
repository. The normal .NET build uses the committed ICO and needs neither
design tool. The Windows smoke test verifies the extracted release executable's
default icon resources at 16, 24, 32, 48, 64, 128 and 256 px.
