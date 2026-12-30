# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only

import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


def signing_lines(script: str) -> list[tuple[int, str]]:
    """Return active lines in Sign-AppFile with their block depth."""
    # Match strings first so comment markers and braces inside them stay literal.
    quoted = r"""('[^']*'|"(?:`.|[^"`])*")"""
    script = re.sub(
        rf"{quoted}|#.*|(?s:<#.*?#>)",
        lambda match: match.group(1) or " ",
        script,
    )
    function = re.search(
        r"(?im)^\s*function\s+Sign-AppFile\s*(?:\([^)]*\))?\s*\{", script
    )
    if not function:
        raise AssertionError("Missing Sign-AppFile")

    parts = re.compile(rf"""[{{}}]|(?:[^{{}}'"\n]|{quoted})+""")
    depth = 1
    lines: list[tuple[int, str]] = []
    for match in parts.finditer(script, function.end()):
        part = match.group().strip()
        if part == "{":
            depth += 1
        elif part == "}":
            depth -= 1
            if depth == 0:
                return lines
        elif part:
            lines.append((depth, part))
    raise AssertionError("Unclosed Sign-AppFile")


class SignScriptTests(unittest.TestCase):
    def setUp(self):
        self.script = (ROOT / "scripts" / "sign-windows.ps1").read_text(
            encoding="utf-8"
        )

    def command_containing(self, marker: str) -> str:
        return next(line for _, line in signing_lines(self.script) if marker in line)

    def assert_signing_commands(self, script: str) -> None:
        lines = signing_lines(script)
        timestamps = [(depth, line) for depth, line in lines if "'/tr'" in line]
        self.assertTrue(timestamps, "Missing active /tr in Sign-AppFile")
        for depth, line in timestamps:
            # Both CI and release builds must use the same unconditional option.
            self.assertEqual(depth, 1, "/tr must be outside conditional blocks")
            self.assertNotIn("$testbuild", line.lower())
            self.assertRegex(line, r"^\$options\s*\+=\s*@\(")
            self.assertIn("'/tr', 'http://timestamp.digicert.com'", line)
        self.assertIn(
            "& $signtool.FullName verify /pa /tw $Path",
            [line for _, line in lines],
            "Missing active verify /pa /tw in Sign-AppFile",
        )

    def test_every_signing_path_timestamps_and_release_signing_verifies(self):
        self.assert_signing_commands(self.script)

    def test_timestamp_url_is_the_documented_http_endpoint(self):
        for _, line in signing_lines(self.script):
            self.assertNotIn("https://timestamp.digicert.com", line)
            self.assertNotIn("http://timestamp.sectigo.com", line)

    def test_commented_or_misplaced_commands_do_not_count(self):
        for marker in ("/tr", "verify /pa /tw"):
            command = self.command_containing(marker)
            for location, script in (
                ("line comment", self.script.replace(command, f"# {command}")),
                ("block comment", self.script.replace(command, f"<#\n{command}\n#>")),
                ("outside", self.script.replace(command, "") + "\n" + command),
            ):
                with (
                    self.subTest(marker=marker, location=location),
                    self.assertRaisesRegex(
                        AssertionError, f"Missing active {marker} in Sign-AppFile$"
                    ),
                ):
                    self.assert_signing_commands(script)

    def test_quoted_block_comment_markers_are_literal(self):
        option = self.command_containing("'/tr'")
        for quote in ("'", '"'):
            with self.subTest(quote=quote):
                active = (
                    f"Write-Verbose {quote}<#{quote}\n"
                    f"{option}\n"
                    f"Write-Verbose {quote}#>{quote}"
                )
                self.assert_signing_commands(self.script.replace(option, active))

    def test_block_commented_function_does_not_count(self):
        with self.assertRaisesRegex(AssertionError, "Missing Sign-AppFile"):
            signing_lines(f"<#\n{self.script}\n#>")

    def test_timestamp_cannot_depend_on_test_build(self):
        option = self.command_containing("'/tr'")
        for guarded in (
            f"if (!$testBuild) {{ {option} }}",
            f"if (!$testBuild) {{\n{option}\n}}",
            f"if ($testBuild) {{\n{option}\n}}",
            f"if ($testBuild) {{ }} else {{\n{option}\n}}",
        ):
            with (
                self.subTest(guarded=guarded),
                self.assertRaisesRegex(AssertionError, "outside"),
            ):
                self.assert_signing_commands(self.script.replace(option, guarded))
