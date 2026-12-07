# Windows package notices

The installer and portable ZIP include the [JVT app license](https://github.com/Janicxz/JVT/blob/master/LICENSING.md) and these independently licensed dependencies. See the included `LICENSE`, `JVT-SOURCE.txt` and `licenses/` folder.

- [FlyleafLib 3.11.18](https://www.nuget.org/packages/FlyleafLib/3.11.18): LGPL-3.0-or-later. The matching JVT release source download includes the FlyleafLib library source and build files. See also the [exact upstream source revision](https://github.com/SuRGeoNix/Flyleaf/archive/7ae33108ef766e2a5e9652e09b1685098ee366ef.zip).
- [Flyleaf.FFmpeg.ABI 9.0.0](https://www.nuget.org/packages/Flyleaf.FFmpeg.ABI/9.0.0): MIT. See the [package source revision](https://github.com/SuRGeoNix/Flyleaf.FFmpeg.ABI/tree/764b7ee584695691675038ef67ab28b09cad81a2) and the included upstream MIT notice.
- [GongSolutions.WPF.DragDrop 2.0.6](https://www.nuget.org/packages/gong-wpf-dragdrop/2.0.6): BSD 3-Clause; [source revision](https://github.com/punker76/gong-wpf-dragdrop/tree/bf73cb4bae0debd46fd88ffc19c95b69b195ca75).

The LGPL and referenced GPL license texts are in `licenses/`. The Flyleaf components are unmodified and ship as separate managed DLLs. You can replace them with compatible builds; no single-file packaging or assembly merging is used. Close JVT before replacing the DLLs, keep a backup and use a build with compatible APIs/ABI. There is no restriction in JVT’s terms on reverse engineering to debug modifications to the LGPL components.

- [Vortice.Windows 3.8.3](https://github.com/amerkoleci/Vortice.Windows/tree/9e609cb9439c9872aa1b339f177e40ec96f77239) (D3DCompiler, Direct2D1, Direct3D11, DirectComposition, DirectX, DXGI, MediaFoundation and XAudio2) and [Vortice.Mathematics 2.1.1](https://github.com/amerkoleci/Vortice.Mathematics/tree/30ddc18a29aba0ae3a4590a3a84cfd6df683cd64): MIT.
- [SharpGen.Runtime and SharpGen.Runtime.COM 2.4.2-beta](https://github.com/SharpGenTools/SharpGenTools/tree/6990bcafe124a4c22515ad19cee5a081da8db67b): MIT.
- [.NET Core, Windows Desktop and app host runtime 10.0.15](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7): MIT plus upstream third-party notices, including WPF and WinForms notices alongside the Core runtime notices.
- The installer/uninstaller uses [NSIS 3.13](https://github.com/kichik/nsis/tree/v313). Its original stub, plugin and compression notices are included separately.

The ZIP does not distribute native FFmpeg DLLs, ffmpeg.exe, or ffprobe.exe. Obtain separate builds from their providers and keep their license notices. See the [FFmpeg licensing page](https://ffmpeg.org/legal.html) for build-specific obligations if you redistribute native binaries. The Windows test runner uses test-only dependencies that are not copied into the ZIP.

Optional setup downloads the standalone Gyan.dev FFmpeg 9.1 Essentials build directly from its provider after user confirmation. Its own README identifies GPL v3 and the FFmpeg source revision `74e4393595`. JVT keeps the provider README and license beside the installed executables and does not include them in this ZIP. They run as a separate process; this entry is not a licensing conclusion about in-process playback. See `research/DEPENDENCY-CATALOG.md` in the repository.

The optional playback installer downloads [Flyleaf-patched LGPL shared FFmpeg](https://github.com/SuRGeoNix/FFmpeg/releases/tag/flyleaf-20261122) directly after user confirmation. Its [source revision](https://github.com/SuRGeoNix/FFmpeg/commit/53b08558ea), checksum, and original license notice are recorded alongside the installed DLLs. These DLLs are used in process, are not part of this ZIP, and may be replaced by compatible independently obtained builds. See the catalog for exact package details.
