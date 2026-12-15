# WinGet maintainer checklist

JVT is not yet listed in the community WinGet source. Keep #135 open and keep
public installation instructions off the website and root README until Microsoft
has accepted the package and it is discoverable in the official source.

## First submission: 2.2.1

- [Public release](https://github.com/Janicxz/JVT/releases/tag/v2.2.1): installer,
  portable ZIP and corresponding source were downloaded and matched against
  SHA256SUMS.txt and GitHub asset digests. The checksum file itself matched its
  GitHub asset digest. License: GPL-3.0-or-later.
- Jani confirmed `Janicxz.JVT` as the permanent WinGet ID. It matches the
  existing NSIS uninstall product code. Neither candidate manifest path existed
  and searches for both spellings and the repository URL found no upstream PR.
- Submit **only** the three files under
  `submission/manifests/j/Janicxz/JVT/2.2.1/`, preserving the directory structure.
  The Windows check must pass first.
- Draft upstream PR title: **New package: Janicxz.JVT version 2.2.1**.
  Draft body: “Adds JVT, a local Windows video editor for gameplay clips and
  highlight reels. The manifest uses the official per-user x64 NSIS installer
  from JVT v2.2.1. Corresponding GPL-3.0-or-later source and checksums are linked
  from the release. Upstream tracker: Janicxz/JVT#135.”
- Recheck duplicate PRs and the ID immediately before submitting via
  [Microsoft's contribution process](https://github.com/microsoft/winget-pkgs/blob/master/CONTRIBUTING.md).
  After acceptance, check the exact ID and version against the official WinGet
  source before closing the issue or updating user-facing docs.

## Future stable releases

Run `python -m unittest discover -s packaging/winget -v`, then dispatch **JVT
WinGet submission checks** with the exact published version. Alternatively, run
`python packaging/winget/generate.py --version X.Y.Z --output <winget-pkgs-checkout>`.
The generator checks the tagged license, exact stable release, official download
URLs, asset SHA-256 digests and SHA256SUMS; it never submits a PR. The workflow
uploads the generated directory and runs native validation. For subsequent
releases also run an install, upgrade from the previous public installer, and
quiet uninstall in a disposable Windows profile, checking the Apps & Features
entry and verifying user data survives. The scripted release lifecycle currently
uses the pinned v2.2.0 → v2.2.1 pair.

Submit the verified directory manually. No upstream-write token is needed in JVT
CI. WinGet does not make an unsigned installer signed or remove SmartScreen.
