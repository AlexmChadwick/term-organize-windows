# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only

import hashlib
import tempfile
import unittest
from pathlib import Path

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
