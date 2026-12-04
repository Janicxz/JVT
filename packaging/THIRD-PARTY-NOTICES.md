# Portable package notices

The application ZIP includes these managed dependencies and their notices in the licenses folder:

- [FFME.Windows 4.1.310](https://www.nuget.org/packages/FFME.Windows/4.1.310): Microsoft Public License and bundled upstream notices.
- [FFmpeg.AutoGen 4.1.0.5](https://www.nuget.org/packages/FFmpeg.AutoGen/4.1.0.5): LGPL 3.0 (with GPL 3.0 terms). Its corresponding upstream source ZIP, pinned to the 4.1.0.5 release commit, is included. The DLL is loaded separately and can be replaced with a compatible build.
- [GongSolutions.WPF.DragDrop 2.0.6](https://www.nuget.org/packages/gong-wpf-dragdrop/2.0.6): BSD 3-Clause.

The ZIP does not distribute native FFmpeg DLLs, ffmpeg.exe, or ffprobe.exe. Obtain separate builds from their providers and keep their license notices. See the [FFmpeg licensing page](https://ffmpeg.org/legal.html) for build-specific obligations if you redistribute native binaries. The Windows test runner uses test-only dependencies that are not copied into the ZIP.


Optional setup downloads the standalone Gyan.dev FFmpeg 9.1 Essentials build directly from its provider after user confirmation. Its own README identifies GPL v3 and the FFmpeg source revision `74e4393595`. JVT keeps the provider README and license beside the installed executables and does not include them in this ZIP. They run as a separate process; this entry is not a licensing conclusion about in-process playback. See `research/DEPENDENCY-CATALOG.md` in the repository.
