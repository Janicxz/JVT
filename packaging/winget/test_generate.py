import copy
import hashlib
import struct
import unittest

from generate import generate, INSTALLER, LICENSE, REPO, SOURCE, SUMS


class GeneratorTests(unittest.TestCase):
    def setUp(self):
        self.version = "123.4.5"
        self.root = f"{REPO}/releases/download/v{self.version}/"
        exe = bytearray(80)
        exe[:2] = b"MZ"
        struct.pack_into("<I", exe, 0x3c, 64)
        exe[64:68] = b"PE\0\0"
        self.bytes = {INSTALLER: bytes(exe), SOURCE: b"fixture source"}
        self.bytes[SUMS] = f"{hashlib.sha256(exe).hexdigest()}  {INSTALLER}\n".encode()
        self.release = dict(tag_name="v" + self.version, draft=False, prerelease=False, assets=[])
        for name in self.bytes:
            self.release["assets"].append(self.asset(name))

    def asset(self, name):
        data = self.bytes[name]
        return dict(name=name, size=len(data), digest="sha256:" + hashlib.sha256(data).hexdigest(),
                    browser_download_url=self.root + name)

    def draft(self, release):
        def read(url, limit):
            self.assertTrue(url.startswith(self.root))
            return self.bytes[url[len(self.root):]][:limit]
        return generate(release, self.version, read)

    def test_only_exact_verified_stable_release_generates_manifests(self):
        manifests = self.draft(self.release)
        self.assertEqual(len(manifests), 3)
        setup = manifests["Janicxz.JVT.installer.yaml"]
        self.assertEqual(setup["Scope"], "user")
        self.assertEqual(setup["Installers"][0]["InstallerUrl"], self.root + INSTALLER)
        self.assertEqual(setup["Installers"][0]["InstallerSha256"], hashlib.sha256(self.bytes[INSTALLER]).hexdigest().upper())

        locale = manifests["Janicxz.JVT.locale.en-US.yaml"]
        self.assertEqual(locale["License"], LICENSE)
        self.assertEqual(locale["LicenseUrl"], f"{REPO}/blob/v{self.version}/LICENSING.md")

    def test_rejects_pre_gpl_release_without_source_asset(self):
        older = {**self.release, "assets": [a for a in self.release["assets"] if a["name"] != SOURCE]}
        with self.assertRaises(ValueError):
            self.draft(older)

    def test_rejects_draft_prerelease_wrong_version_and_missing_asset(self):
        for update in (dict(draft=True), dict(prerelease=True), dict(tag_name="v1.0.0"), dict(assets=[])):
            with self.subTest(update=update), self.assertRaises(ValueError):
                self.draft({**self.release, **update})

    def test_rejects_another_host_and_changed_bytes(self):
        wrong = copy.deepcopy(self.release)
        wrong["assets"][0]["browser_download_url"] = "https://example.com/" + INSTALLER
        with self.assertRaises(ValueError):
            self.draft(wrong)
        self.bytes[INSTALLER] += b"tampered"
        with self.assertRaises(ValueError):
            self.draft(self.release)

    def test_rejects_mismatched_sha_manifest_even_with_valid_asset_metadata(self):
        self.bytes[SUMS] = f"{'0' * 64}  {INSTALLER}\n".encode()
        self.release["assets"] = [self.asset(name) for name in self.bytes]
        with self.assertRaises(ValueError):
            self.draft(self.release)


if __name__ == "__main__":
    unittest.main()
