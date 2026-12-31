# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only

import subprocess
import tempfile
import unittest
from pathlib import Path

import check_dashes


class CheckDashesTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        subprocess.run(["git", "init", "-q"], cwd=self.root, check=True)

    def check(self, files):
        for name, data in files.items():
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(data if isinstance(data, bytes) else data.encode("utf-8"))
        subprocess.run(["git", "add", "-A"], cwd=self.root, check=True)
        return check_dashes.check(self.root)

    def test_each_character_fails(self):
        for char in check_dashes.PROHIBITED:
            errors, _ = self.check({"a.md": f"one\ntwo {char} three\n"})
            self.assertIn("'a.md': 1 prohibited, 0 allowed", errors)
            self.assertIn("line 2", errors[1])

    def test_hyphen_and_escapes_pass(self):
        self.assertEqual(
            ([], []), self.check({"a.cs": 'var a = "1 - 2 \\u2013 \\u2014 \\u2212";\n'})
        )

    def test_baseline_allows_old_characters_but_not_new_ones(self):
        files = {
            check_dashes.BASELINE: "# note\n1 src/a file.cs\n",
            "src/a file.cs": "x \u2013 y\n",
        }
        self.assertEqual(([], []), self.check(files))
        files["src/a file.cs"] += "z \u2014\n"
        self.assertEqual(
            "'src/a file.cs': 2 prohibited, 1 allowed", self.check(files)[0][0]
        )

    def test_removed_character_only_notes_the_baseline(self):
        errors, notes = self.check(
            {check_dashes.BASELINE: "2 a.cs\n1 gone.cs\n", "a.cs": "x \u2013\n"}
        )
        self.assertEqual([], errors)
        self.assertEqual(2, len(notes))

    def test_binary_is_skipped_and_utf16_is_read(self):
        errors, _ = self.check(
            {
                "a.gz": b"\x1f\x8b\0" + "\u2013".encode("utf-8"),
                "b.txt": "x \u2212\n".encode("utf-16"),
            }
        )
        self.assertEqual(["'b.txt': 1 prohibited, 0 allowed"], errors[:1])

    def test_file_name_fails(self):
        errors, _ = self.check({"a\u2013b.txt": "ok\n"})
        self.assertEqual(1, len(errors))


if __name__ == "__main__":
    unittest.main()
