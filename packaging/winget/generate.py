"""Generate WinGet manifests only from a released and verified JVT installer."""
import argparse
import hashlib
import json
import re
import struct
from pathlib import Path
from urllib.parse import urlsplit
from urllib.request import urlopen

REPO = "https://github.com/Janicxz/JVT"
API = "https://api.github.com/repos/Janicxz/JVT/releases/latest"
PACKAGE_ID = "Janicxz.JVT"
INSTALLER = "JVT-Windows-Setup.exe"
SUMS = "SHA256SUMS.txt"
SCHEMA = "1.6.0"


def generate(release, version, license_name, license_url, fetch):
    if (not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version)
            or release.get("tag_name") != "v" + version
            or release.get("draft") is not False or release.get("prerelease") is not False):
        raise ValueError("Require the matching published stable JVT release")
    terms = urlsplit(license_url)
    if not license_name.strip() or terms.scheme != "https" or not terms.hostname or terms.username:
        raise ValueError("Supply the confirmed JVT application license and an HTTPS URL for its terms")
    base_url = f"{REPO}/releases/download/v{version}/"

    def checked(name, cap):
        assets = [a for a in release.get("assets", []) if a.get("name") == name]
        if len(assets) != 1:
            raise ValueError(f"Missing or duplicate release asset: {name}")
        asset = assets[0]
        size, digest = asset.get("size", 0), asset.get("digest", "") or ""
        if (asset.get("browser_download_url") != base_url + name
                or type(size) is not int or not 0 < size <= cap
                or not re.fullmatch(r"sha256:[a-f0-9]{64}", digest)):
            raise ValueError(f"Invalid release asset metadata: {name}")
        data = fetch(base_url + name, size + 1)
        sha = hashlib.sha256(data).hexdigest()
        if len(data) != size or "sha256:" + sha != digest:
            raise ValueError(f"Release asset size or checksum changed: {name}")
        return data, sha

    sums, _ = checked(SUMS, 16384)
    installer, sha = checked(INSTALLER, 256 * 1024 * 1024)
    matches = re.findall(r"^([a-fA-F0-9]{64})[ \t]+\*?" + re.escape(INSTALLER) + r"\r?$",
                         sums.decode("ascii"), re.M)
    if len(matches) != 1 or matches[0].lower() != sha or len(installer) < 64 or installer[:2] != b"MZ":
        raise ValueError("Installer does not match the official checksum manifest")
    pe = struct.unpack_from("<I", installer, 0x3c)[0]
    if pe < 64 or installer[pe:pe + 4] != b"PE\0\0":
        raise ValueError("Installer is not a Windows PE executable")
    base = dict(PackageIdentifier=PACKAGE_ID, PackageVersion=version, ManifestVersion=SCHEMA)
    return {
        PACKAGE_ID + ".yaml": dict(base, ManifestType="version", DefaultLocale="en-US"),
        PACKAGE_ID + ".installer.yaml": dict(base, ManifestType="installer", InstallerType="nullsoft", Scope="user",
            AppsAndFeaturesEntries=[dict(DisplayName="JVT", Publisher="Janicxz", ProductCode=PACKAGE_ID)],
            Installers=[dict(Architecture="x64", InstallerUrl=base_url + INSTALLER, InstallerSha256=sha.upper())]),
        PACKAGE_ID + ".locale.en-US.yaml": dict(base, ManifestType="defaultLocale", PackageLocale="en-US",
            PackageName="JVT", Publisher="Janicxz", PublisherUrl="https://github.com/Janicxz",
            PackageUrl="https://janicxz.github.io/JVT/", License=license_name, LicenseUrl=license_url,
            ShortDescription="Windows video editor for gameplay clips and highlight reels."),
    }


def fetch(url, limit):
    with urlopen(url, timeout=60) as response:
        return response.read(limit)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--license", required=True, help="Publisher-confirmed JVT application license")
    parser.add_argument("--license-url", required=True, help="HTTPS link to the JVT application terms")
    parser.add_argument("--output", required=True, type=Path, help="Output directory (e.g. a winget-pkgs checkout)")
    args = parser.parse_args()
    version = Path(__file__).resolve().parents[1].joinpath("installer", "VERSION").read_text().strip()
    manifests = generate(json.loads(fetch(API, 1024 * 1024)), version, args.license, args.license_url, fetch)
    out = args.output / "manifests" / "j" / "Janicxz" / "JVT" / version
    out.mkdir(parents=True, exist_ok=False)
    for name, manifest in manifests.items():
        # JSON-quoted values and flow collections are valid YAML 1.2.
        body = "".join(f"{key}: {json.dumps(value, ensure_ascii=False)}\n" for key, value in manifest.items())
        (out / name).write_text(body, encoding="utf-8")
    print(out)


if __name__ == "__main__":
    main()
