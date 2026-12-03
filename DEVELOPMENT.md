# Developing JVT

`JVT.sln` contains the clip editor (`JVTWpf`) and a separate capture experiment (`JVTCap`). The editor is a C#/XAML WPF application targeting .NET Framework 4.7.2. It uses FFME.Windows 4.1.310 and FFmpeg.AutoGen 4.1.0.5 for in-process playback, GongSolutions WPF DragDrop for the clip list and the FFmpeg CLI for encoding and merging.

## Build the editor

On Windows, install Visual Studio with **.NET desktop development** and the **.NET Framework 4.7.2 targeting pack**. From a Developer PowerShell:

```powershell
nuget restore JVT.sln
msbuild JVTWpf/JVTWpf.csproj /p:Configuration=Release /p:Platform=AnyCPU
```

The solution configuration is named `AnyCPU`, but the editor is intentionally compiled for x86 to match JVT’s original 32-bit playback DLLs. Output is in `JVTWpf/bin/Release`. Place the two FFmpeg runtimes beside the executable as in the [user guide](README.md#ffmpeg-setup); local files under `JVTWpf/ffmpeg` are also copied during builds when present. The encoder runs in a separate process and can be 64-bit.

## Check a change

- Start the app from a different working directory to catch install-path regressions. Use `JVTWpf.exe --check-ffmpeg` for a non-interactive check of native playback loading and encoder-path resolution: exit code `0` means both passed; `2` means FFmpeg setup failed.
- Open a small local MP4, seek, mark two clips, and export them in software mode. Verify the individual clips and merged output open and have audio.
- Replace the playback folder with only newer shared DLLs. The app should show the setup error instead of opening with a broken player. Then put the original DLLs back, keep the newer standalone encoder, and retest.

Windows CI also exercises capped and unlimited exports, exact byte limits, retries, preservation of an existing output, and copying the selected output path.

## Research prototypes

- [Hybrid H.264 trimming study](research/HYBRID-RENDER.md): fixture-only investigation; not part of the app.
- [Playback backend and WPF modernization study](research/PLAYBACK-BACKEND.md): prototype and migration gates; the production backend is unchanged.
