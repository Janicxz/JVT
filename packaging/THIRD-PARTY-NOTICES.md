# Portable package notices

The application ZIP includes these managed dependencies and their notices in the licenses folder:

- [FlyleafLib 3.11.3](https://www.nuget.org/packages/FlyleafLib/3.11.3): LGPL-3.0-or-later. Download the [corresponding Flyleaf source](https://github.com/SuRGeoNix/Flyleaf/archive/6f68a695bac7c5b6cf56af34189bdcbb4193193d.zip).
- [Flyleaf.FFmpeg.Bindings 9.0.0](https://www.nuget.org/packages/Flyleaf.FFmpeg.Bindings/9.0.0): LGPL-3.0-or-later. Download the [corresponding bindings and generator source](https://github.com/SuRGeoNix/Flyleaf.FFmpeg.Generator/archive/e4233d8e251cce033a37b3bed7f07f1a6b390d0a.zip).
- [GongSolutions.WPF.DragDrop 2.0.6](https://www.nuget.org/packages/gong-wpf-dragdrop/2.0.6): BSD 3-Clause.

The LGPL and referenced GPL license texts are in `licenses/`. The Flyleaf components are unmodified and ship as separate managed DLLs. You can replace them with compatible builds; no single-file packaging or assembly merging is used.

The portable editor includes the .NET Desktop Runtime and Flyleaf’s managed DirectX dependencies. See the included runtime notices.

The ZIP does not distribute native FFmpeg DLLs, ffmpeg.exe, or ffprobe.exe. Obtain separate builds from their providers and keep their license notices. See the [FFmpeg licensing page](https://ffmpeg.org/legal.html) for build-specific obligations if you redistribute native binaries. The Windows test runner uses test-only dependencies that are not copied into the ZIP.

Optional setup downloads the standalone Gyan.dev FFmpeg 9.1 Essentials build directly from its provider after user confirmation. Its own README identifies GPL v3 and the FFmpeg source revision `74e4393595`. JVT keeps the provider README and license beside the installed executables and does not include them in this ZIP. They run as a separate process; this entry is not a licensing conclusion about in-process playback. See `research/DEPENDENCY-CATALOG.md` in the repository.

The optional playback installer downloads [FFmpeg-Builds LGPL shared FFmpeg 9.1](https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/tag/autobuild-2026-11-30-12-45) directly after user confirmation. Its [source revision](https://github.com/FFmpeg/FFmpeg/commit/b19b76de55), checksum, and original license notice are recorded alongside the installed DLLs. These DLLs are used in process, are not part of this ZIP, and may be replaced by compatible independently obtained builds. See the catalog for exact package details.
