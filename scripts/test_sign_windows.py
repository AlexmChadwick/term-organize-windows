# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only

import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


class SignScriptTests(unittest.TestCase):
    def setUp(self):
        self.script = (ROOT / "scripts" / "sign-windows.ps1").read_text(encoding="utf-8")

    def test_timestamp_url_is_the_documented_http_endpoint(self):
        self.assertIn("'/tr', 'http://timestamp.digicert.com'", self.script)
        self.assertNotIn("https://timestamp.digicert.com", self.script)
        self.assertNotIn("http://timestamp.sectigo.com", self.script)

    def test_every_signing_path_timestamps_so_ci_exercises_the_url_before_a_tag(self):
        lines = [line for line in self.script.splitlines() if "'/tr'" in line]
        self.assertTrue(lines, "sign-windows.ps1 must pass a timestamp URL to SignTool")
        for line in lines:
            with self.subTest(line=line.strip()):
                self.assertIn("http://timestamp.digicert.com", line)
                self.assertNotIn("$testBuild", line)

    def test_release_signing_still_verifies_the_signature_and_timestamp(self):
        self.assertIn("verify /pa /tw", self.script)
