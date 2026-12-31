# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only

import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SigningLine = tuple[tuple[str, ...], str]


def signing_lines(script: str) -> list[SigningLine]:
    """Return active lines in Sign-AppFile with their enclosing block headers."""
    quoted = r"""('[^']*'|"(?:`.|[^"`])*")"""
    script = active_script(script)
    function = re.search(
        r"(?im)^\s*function\s+Sign-AppFile\s*(?:\([^)]*\))?\s*\{", script
    )
    if not function:
        raise AssertionError("Missing Sign-AppFile")

    parts = re.compile(rf"""[{{}}]|(?:[^{{}}'"\n]|{quoted})+""")
    blocks: list[str] = []
    lines: list[SigningLine] = []
    header = ""
    for match in parts.finditer(script, function.end()):
        part = match.group().strip()
        if part == "{":
            blocks.append(header)
            header = ""
        elif part == "}":
            if not blocks:
                return lines
            blocks.pop()
            header = ""
        elif part:
            lines.append((tuple(blocks), part))
            header = part
    raise AssertionError("Unclosed Sign-AppFile")


def active_script(script: str) -> str:
    """Strip comments while leaving quoted strings intact."""
    quoted = r"""('[^']*'|"(?:`.|[^"`])*")"""
    return re.sub(
        rf"{quoted}|#.*|(?s:<#.*?#>)",
        lambda match: match.group(1) or " ",
        script,
    )


class SignScriptTests(unittest.TestCase):
    def setUp(self):
        self.script = (ROOT / "scripts" / "sign-windows.ps1").read_text(
            encoding="utf-8"
        )

    def command_containing(self, marker: str) -> str:
        return next(line for _, line in signing_lines(self.script) if marker in line)

    def assert_signing_commands(self, script: str) -> None:
        lines = signing_lines(script)
        timestamps = [(blocks, line) for blocks, line in lines if "'/tr'" in line]
        self.assertTrue(timestamps, "Missing active /tr in Sign-AppFile")
        for blocks, line in timestamps:
            # Both CI and release builds must use the same unconditional option.
            self.assertFalse(blocks, "/tr must be outside conditional blocks")
            self.assertNotIn("$testbuild", line.lower())
            self.assertRegex(line, r"^\$options\s*\+=\s*@\(")
            self.assertIn("'/tr', 'http://timestamp.digicert.com'", line)
        sign = "& $signtool.FullName @options $Path"
        verify = "& $signtool.FullName verify /pa /tw $Path"
        calls = [(blocks, line) for blocks, line in lines if line.startswith("& $signtool.FullName ")]
        self.assertIn(verify, [line for _, line in calls], "Missing active verify /pa /tw in Sign-AppFile")
        self.assertEqual(
            calls, [((), sign), (("if (!$testBuild)",), verify)],
            "Sign once in all builds and verify once on release builds only",
        )
        failure = "if ($LASTEXITCODE -ne 0)"
        for blocks, command in calls:
            start = lines.index((blocks, command)) + 1
            following = lines[start:start + 2]
            message = f"{command} must throw on a nonzero exit code"
            self.assertEqual(len(following), 2, message)
            self.assertEqual(following[0], (blocks, failure), message)
            throw_blocks, statement = following[1]
            self.assertEqual(throw_blocks, (*blocks, failure), message)
            self.assertRegex(statement, r"^throw(?:\s|$)", message)

    def test_every_signing_path_timestamps_and_release_signing_verifies(self):
        self.assert_signing_commands(self.script)

    def test_signing_and_verification_must_throw_on_failure(self):
        checks = [line for line in self.script.splitlines() if "if ($LASTEXITCODE -ne 0)" in line]
        self.assertEqual(len(checks), 2)
        for check in checks:
            for change, replacement in (
                ("missing check", ""),
                ("inverted check", check.replace("-ne", "-eq")),
                ("missing throw", check.replace("throw", "Write-Warning")),
            ):
                with (
                    self.subTest(check=check.strip(), change=change),
                    self.assertRaisesRegex(AssertionError, "must throw"),
                ):
                    self.assert_signing_commands(self.script.replace(check, replacement, 1))

    def test_verification_requires_the_release_guard(self):
        verify = self.command_containing("verify /pa /tw")
        for case, script in (
            ("flipped", self.script.replace("if (!$testBuild)", "if ($testBuild)")),
            ("nested", self.script.replace(verify, f"if ($testBuild) {{ {verify} }}")),
            ("always", self.script.replace("if (!$testBuild)", "if ($true)")),
        ):
            with self.subTest(case=case), self.assertRaisesRegex(AssertionError, "release"):
                self.assert_signing_commands(script)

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

    def test_script_signs_the_msix_and_the_portable_exe(self):
        active = active_script(self.script)
        self.assertIn('Sign-AppFile "$outputBase.msix"', active)
        self.assertIn('Sign-AppFile "$portable/TermOrganize.App.exe"', active)

    def test_unexpected_signer_throws_after_the_thumbprint_check(self):
        match = re.search(
            r"if \(\$signature\.SignerCertificate\.Thumbprint -ne \$cert\.Thumbprint\) \{\s*"
            r'throw "Unexpected signer on \$Path\."\s*\}',
            active_script(self.script),
        )
        self.assertIsNotNone(match, "Thumbprint comparison must be followed by a throw")
