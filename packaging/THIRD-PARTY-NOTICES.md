# Portable package notices

The application ZIP includes these managed dependencies and their notices in the licenses folder:

- [FlyleafLib 3.11.18](https://www.nuget.org/packages/FlyleafLib/3.11.18): LGPL-3.0-or-later. Download the [corresponding Flyleaf source](https://github.com/SuRGeoNix/Flyleaf/archive/7ae33108ef766e2a5e9652e09b1685098ee366ef.zip).
- [Flyleaf.FFmpeg.ABI 9.0.0](https://www.nuget.org/packages/Flyleaf.FFmpeg.ABI/9.0.0): MIT. See the [package source revision](https://github.com/SuRGeoNix/Flyleaf.FFmpeg.ABI/tree/764b7ee584695691675038ef67ab28b09cad81a2) and the included upstream MIT notice.
- [GongSolutions.WPF.DragDrop 2.0.6](https://www.nuget.org/packages/gong-wpf-dragdrop/2.0.6): BSD 3-Clause.

The LGPL and referenced GPL license texts are in `licenses/`. The Flyleaf components are unmodified and ship as separate managed DLLs. You can replace them with compatible builds; no single-file packaging or assembly merging is used.

The portable editor includes the .NET Desktop Runtime and Flyleaf’s managed DirectX dependencies. See the included runtime notices.

The ZIP does not distribute native FFmpeg DLLs, ffmpeg.exe, or ffprobe.exe. Obtain separate builds from their providers and keep their license notices. See the [FFmpeg licensing page](https://ffmpeg.org/legal.html) for build-specific obligations if you redistribute native binaries. The Windows test runner uses test-only dependencies that are not copied into the ZIP.

Optional setup downloads the standalone Gyan.dev FFmpeg 9.1 Essentials build directly from its provider after user confirmation. Its own README identifies GPL v3 and the FFmpeg source revision `74e4393595`. JVT keeps the provider README and license beside the installed executables and does not include them in this ZIP. They run as a separate process; this entry is not a licensing conclusion about in-process playback. See `research/DEPENDENCY-CATALOG.md` in the repository.

The optional playback installer downloads [Flyleaf-patched LGPL shared FFmpeg](https://github.com/SuRGeoNix/FFmpeg/releases/tag/flyleaf-20261122) directly after user confirmation. Its [source revision](https://github.com/SuRGeoNix/FFmpeg/commit/53b08558ea), checksum, and original license notice are recorded alongside the installed DLLs. These DLLs are used in process, are not part of this ZIP, and may be replaced by compatible independently obtained builds. See the catalog for exact package details.
