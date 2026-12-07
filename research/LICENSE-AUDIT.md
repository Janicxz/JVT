# JVT licensing and release evidence

This is a provenance and packaging review, not a patent or legal opinion.

## Application and assets

- Reviewed the full default-branch Git author history through `e2302fb4a63b71c6b3a80de43058c89321d23763` (249 commits). The identities are Jani, Jani Luostarinen, Janicxz and Janizu99; the matching GitHub noreply identity, account aliases and original history identify this project as Jani's. The one JVTCap import is credited to Janicxz. Git history and a scan of in-tree notices/references do not establish authorship of every line; do not extend the grant to externally owned material. Original copyright is retained and third-party licenses are separate.
- JVTCap is historical .NET Framework source, not a second Windows release payload. It referenced SharpDX 4.2.0 packages from NuGet; their DLLs are not vendored, not part of the current application, and retain [SharpDX's MIT terms](https://github.com/sharpdx/SharpDX/blob/master/LICENSE). The current build packages only JVTWpf. Historical tags and binaries are unchanged.
- JVT's original app icon has an editable SVG and reproducible ICO generator (commit `c505b3a`). The website/demo screenshots and recordings can depict third-party games or marks. They are outside the grant, not used to build JVT, not shipped with either Windows package, and omitted from the dedicated source download. The Discord trademark disclaimer remains.
- New contributions stay under the project license without copyright assignment. Preserve other notices and attribution if any previously undocumented material is identified.

## Windows runtime dependency review

The Windows package CI locks the NuGet graph, checks it against the reviewed package/version list, and checks the notices in the portable and installed packages. The [package notices](../packaging/THIRD-PARTY-NOTICES.md) identify copyrights and source revisions.

| Shipped group | Reviewed evidence and handling |
| --- | --- |
| FlyleafLib 3.11.18 | LGPL-3.0-or-later. NuGet repository metadata and the DLL informational version both identify source commit `7ae33108ef766e2a5e9652e09b1685098ee366ef`. Its project file still says 3.11.17. Comparing all 108 files in its library subtree with upstream tag v3.11.18 found only the project file different. Build the pinned source with `-p:Version=3.11.18`. Preserve the exact library files and build target in the source download. The shipped DLL is separate, not modified or bound by a JVT signature/hash check. |
| Flyleaf.FFmpeg.ABI 9.0.0 | MIT. Separate managed DLL, upstream notice and exact source pointer. No native codec DLL is carried by this package in the JVT publish output. |
| GongSolutions.WPF.DragDrop 2.0.6 | BSD-3-Clause; original license extracted from the package with source revision in its metadata. |
| Vortice Windows 3.8.3, Vortice.Mathematics 2.1.1 and SharpGen Runtime/COM 2.4.2-beta | MIT; exact upstream notices, NuGet checksums in the lock file and links to the repository commits named in NuGet metadata. No DirectML or other unneeded native libraries from these source trees are shipped. |
| Microsoft .NET 10 Desktop and Core runtimes, Windows x64 | Self-contained Microsoft runtime packs (MIT plus upstream third-party notices). Include the pack texts (the app host and Core runtime notices are byte-identical), log the exact SDK and runtime-pack identities and provide upstream source pointers. No Windows system libraries copied from the OS. |

Flyleaf replacement: close JVT, make a backup, replace `FlyleafLib.dll` with an ABI-compatible modified build, and restart. Keep the matching managed binding and compatible native playback libraries. Use a user-writable portable folder or an installed folder you control. No single-file assembly merging is used, and JVT's terms do not restrict reverse engineering for debugging such modifications. Compatibility can still depend on the API and ABI. The release installer tests check that it uses the same payload and preserves the corresponding notices.

## Separate native tools

The pinned [FFmpeg catalog](DEPENDENCY-CATALOG.md) records package checksums, provider and corresponding source. Provider license notices are preserved where the user installs the tools, not replaced by JVT's license.

- **LGPL playback:** the opt-in Flyleaf-patched shared package is built with `--enable-version3 --enable-shared --disable-static`, without `--enable-gpl` or `--enable-nonfree`. Integrity checks on the auto-download do not prevent manually supplying ABI-compatible DLLs. No native playback DLL is packaged by JVT.
- **GPL encoder/ffprobe:** the pinned Gyan Essentials package identifies GPL v3 and its upstream FFmpeg source version. It is separately obtained from the provider, invoked as a subprocess, and not served or bundled in either JVT release binary. Preserve publisher notices if distributing it.
- **Optional GPL-enabled playback:** manually provided in-process native libraries may bring additional obligations when a combined configuration is redistributed. JVT ships no such combination. Do not copy upstream DLLs, bundled plugins or test media into the release. A separate dedicated audit is needed before offering any newly bundled native binaries.
- None of this determines codec patent coverage or grants a patent license beyond whatever the applicable upstream terms provide.
