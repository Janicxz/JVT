# JVT Windows installer

This folder builds the per-user Windows x64 installer for the same self-contained
.NET application shipped in the portable ZIP. It does not publish releases or
build a different application binary.

## Install, upgrade and remove

- Run `JVT-Windows-Setup.exe` on x64 Windows. It installs just for the current
  account without requesting administrator access. The default destination is
  `%LOCALAPPDATA%\Programs\JVT`. For a new installation, select an empty directory
  on a local drive. Do not select an existing portable JVT folder.
- Setup adds **JVT** to Start and Windows Installed apps. A desktop shortcut is
  optional. You can start JVT from the final page or the Start menu.
- On first launch, follow JVT's dependency setup for FFmpeg. The installer does
  not include FFmpeg binaries. JVT's own first-launch prompts and verification
  are unchanged. JVT saves settings under `%LOCALAPPDATA%\JVT`, outside the
  program directory.
- To upgrade, close all running JVT windows and run the new installer over the
  registered installation. You can leave a separate portable copy where it is.
- Use **Settings → Apps → Installed apps → JVT → Uninstall**. Setup removes the
  current application's packaged files and its own shortcuts and registration.
  It does not remove recordings, clips, exports, projects, settings, or any
  separately installed FFmpeg binaries. The installation folder may remain if
  it still contains other files. Files no longer present in a newer package are
  left alone rather than guessing ownership.
- Unless the release explicitly says otherwise, the installer is unsigned.
  Windows may display a SmartScreen warning. Use the official release and
  compare the download with the corresponding entry in its `SHA256SUMS.txt`.

### Unattended use

Run the following examples from a Windows Command Prompt as the current user:

```bat
JVT-Windows-Setup.exe /S
JVT-Windows-Setup.exe /S /D=C:\Users\Me\Apps\JVT Editor
"%LOCALAPPDATA%\Programs\JVT\Uninstall.exe" /S
```

With NSIS, `/D=` must be the last argument and its value is not wrapped in
quotes, even when it contains spaces. On an upgrade, omit `/D` to use the
registered folder. Silent setup does not launch JVT; open it yourself when
you are ready to run the dependency wizard. Setup returns a nonzero exit code
for rejected or failed operations.

## Build locally

1. Check out the release's source. Build and validate the clean Windows x64
   publish payload using the Windows workflow, or extract the verified portable
   ZIP produced by that run. Use the ZIP rather than a working app folder that
   has already downloaded FFmpeg or accumulated user data.
2. Get the same pinned NSIS version as the Windows workflow from its official
   distribution. Have PowerShell 7 available. Run from the repository root:

```powershell
pwsh -NoProfile -File ./packaging/installer/Build-Installer.ps1 `
  -PublishDir C:\work\jvt-publish `
  -OutputFile C:\work\JVT-Windows-Setup.exe `
  -Version 2.2.0 `
  -MakeNsisPath 'C:\Program Files (x86)\NSIS\makensis.exe'
```

   Use the intended version without the leading `v`. The output path must
   be outside the input directory. The input must contain `JVT-BUILD.txt`
   pointing at the tested commit, JVT's Windows x64 executable and runtime,
   the license notices, and the FFmpeg setup text files.
3. Validate install, launch, upgrade and uninstall in an expendable Windows x64
   user account. Run the existing portable smoke checks independently and
   compare the exact source marker shipped in both packages.

The script omits the portable marker, rejects unexpected native FFmpeg files,
and generates a per-file ownership allowlist. It never uses recursive removal
inside the installed application directory.
