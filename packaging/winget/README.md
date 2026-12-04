# WinGet submission checklist

Do not publish install commands until the package is accepted and discoverable from the official source.

1. Publish the stable JVT release with the Windows setup EXE and SHA256SUMS. Run the clean Windows lifecycle tests, including non-admin install, silent upgrade and uninstall. Verify the public release downloads match the tested artifacts.
2. Confirm the application license and public terms link with the JVT maintainer. FFmpeg and Flyleaf license notices are not an application license. Recheck that the proposed package ID is available in winget-pkgs.
3. Run `python packaging/winget/generate.py --license "<approved application license>" --license-url "<public terms URL>" --output "<winget-pkgs checkout>"`. The current checkout's installer VERSION must match the latest stable release.
4. On Windows run `winget validate --manifest <version-directory>` and test the local manifest on a clean Windows user account. Exercise upgrade from the previous installer, and confirm uninstall leaves user projects and settings intact.
5. Submit the version directory through the [winget-pkgs contribution process](https://github.com/microsoft/winget-pkgs/blob/master/CONTRIBUTING.md). Once accepted, verify `winget show --exact --id Janiczx.JVT --source winget`, then document the public install and upgrade commands alongside the ZIP and installer. Do not promise that WinGet removes unsigned-installer warnings.
