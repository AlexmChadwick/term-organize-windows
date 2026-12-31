# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only

import hashlib
import tempfile
import unittest
from pathlib import Path
from zipfile import ZipFile

import prepare_release as release


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = Path(folder.name)
        self.tag = "v" + release.VERSION
        for name in release.release_files(self.tag):
            (self.folder / name).write_bytes(name.encode())

    def test_stable_tag_must_match_version_exactly(self):
        release.check_tag(self.tag)
        for tag in (release.VERSION, "v0.0.0", self.tag + "-rc.2", self.tag + "\n", "v*", "v../../"):
            with self.subTest(tag=tag), self.assertRaises(ValueError):
                release.check_tag(tag)

    def test_release_and_store_copy_identify_the_unofficial_build(self):
        for filename in (
            "CHANGELOG.md",
            f"docs/RELEASE_NOTES_{release.VERSION}.md",
            "docs/MICROSOFT_STORE_LISTING.md",
        ):
            text = (release.ROOT / filename).read_text(encoding="utf-8")
            self.assertIn(release.VERSION, text)
            self.assertIn("unofficial", text.lower())
            self.assertIn("not affiliated with northeastern university or sandbox", text.lower())

    def test_final_download_uses_the_tag_from_the_repository_root(self):
        checklist = (release.ROOT / "docs/RELEASE_CHECKLIST.md").read_text(encoding="utf-8")
        draft = checklist.split("## 9 and 10.", 1)[1].split("\n## ", 1)[0]
        before, download, after = draft.partition(f"gh release download {self.tag} --dir artifacts/final")
        self.assertTrue(download, "Download the draft by its stable tag")
        self.assertNotIn("run id", before.lower())
        self.assertIn("repository root", before.lower())
        self.assertIn("`artifacts/final` does not exist", before)
        for arch in release.ARCHES:
            self.assertIn(f"python -B scripts/check_package.py {arch} artifacts/final", after)

    def test_winget_download_uses_the_signed_run_database_id(self):
        checklist = (release.ROOT / "docs/RELEASE_CHECKLIST.md").read_text(encoding="utf-8")
        winget = checklist.split("## 11. WinGet draft", 1)[1].split("\n## ", 1)[0]
        before, download, _ = winget.partition("gh run download $env:RELEASE_RUN_ID -n winget-draft")
        self.assertTrue(download, "WinGet download must select the approved run")
        self.assertNotIn("run number", before.lower())
        self.assertRegex(before, r"(?m)^\$env:RELEASE_RUN_ID\s*=.*\bdatabaseId\b")

    def test_hashes_exactly_the_two_distributions_and_notices(self):
        release.stage_files(self.tag, self.folder)
        lines = (self.folder / "SHA256SUMS").read_text().splitlines()
        self.assertEqual(len(lines), 8)
        names = set()
        for line in lines:
            digest, name = line.split("  ")
            names.add(name)
            self.assertEqual(digest, hashlib.sha256((self.folder / name).read_bytes()).hexdigest())
        self.assertEqual(names, release.release_files(self.tag) | {"LICENSE", "NOTICE.md"})

    def test_missing_empty_or_extra_files_block_staging(self):
        extra = self.folder / "unexpected.cer"
        extra.touch()
        with self.assertRaises(ValueError):
            release.stage_files(self.tag, self.folder)
        extra.unlink()
        required = self.folder / f"TermOrganize-{self.tag}-win-arm64.zip"
        required.unlink()
        with self.assertRaises(ValueError):
            release.stage_files(self.tag, self.folder)
        required.touch()
        with self.assertRaises(ValueError):
            release.stage_files(self.tag, self.folder)
        self.assertFalse((self.folder / "SHA256SUMS").exists())

    def test_winget_uses_each_signed_installer_and_its_own_signature(self):
        for arch in release.ARCHES:
            with ZipFile(self.folder / f"TermOrganize-{self.tag}-win-{arch}.msix", "w") as package:
                package.writestr("AppxSignature.p7x", arch.encode())
        hashes = release.stage_files(self.tag, self.folder)
        output = self.folder / "winget"
        release.render_winget(self.tag, self.folder, hashes, output)
        manifests = list((output / release.MANIFESTS).glob("*.yaml"))
        self.assertEqual(3, len(manifests))
        for path in manifests:
            text = path.read_text(encoding="utf-8")
            self.assertIn(f"PackageVersion: {release.VERSION}\n", text)
            self.assertIn(f"PackageIdentifier: {release.PACKAGE_ID}\n", text)
            if path.name.endswith(".installer.yaml"):
                self.assertNotIn("__", text)
                self.assertIn("PackageFamilyName: TermOrganize_wmazyzrpc95f0", text)
                for arch in release.ARCHES:
                    name = f"TermOrganize-{self.tag}-win-{arch}.msix"
                    signature = hashlib.sha256(arch.encode()).hexdigest().upper()
                    self.assertIn(
                        f"/download/{self.tag}/{name}\n"
                        f'  InstallerSha256: "{hashes[name].upper()}"\n'
                        f'  SignatureSha256: "{signature}"',
                        text,
                    )
            if ".locale." in path.name:
                self.assertIn("unofficial", text)
                self.assertIn("not affiliated with Northeastern University or Sandbox", text)
