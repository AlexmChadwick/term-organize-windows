#!/usr/bin/env python3
# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only
"""Validate the stable release tag and checksum only the expected signed outputs."""

import argparse
import hashlib
import re
import shutil
from pathlib import Path
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
VERSION = ET.parse(ROOT / "src/TermOrganize.App/TermOrganize.App.csproj").findtext(".//Version", "")
ARCHES = ("x64", "arm64")


def check_tag(tag: str) -> None:
    if not re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+", tag) or tag != f"v{VERSION}":
        raise ValueError(f"Expected the stable tag v{VERSION}")


def release_files(tag: str) -> set[str]:
    check_tag(tag)
    return {
        name
        for arch in ARCHES
        for name in (
            f"TermOrganize-{tag}-win-{arch}.msix",
            f"TermOrganize-{tag}-win-{arch}.zip",
            f"Microsoft.WindowsAppRuntime.1.8-win-{arch}.msix",
        )
    }


def stage_files(tag: str, folder: Path) -> None:
    expected = release_files(tag)
    if {p.name for p in folder.iterdir()} != expected:
        raise ValueError("Expected only two app MSIX files, two runtime MSIX files and two portable ZIPs")
    for name in ("LICENSE", "NOTICE.md"):
        shutil.copyfile(ROOT / name, folder / name)
    lines = []
    for path in sorted(folder.iterdir()):
        if path.is_symlink() or not path.is_file() or not path.stat().st_size:
            raise ValueError(f"Invalid or empty release file: {path}")
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        lines.append(f"{digest}  {path.name}\n")
    (folder / "SHA256SUMS").write_text("".join(lines), encoding="ascii", newline="\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag")
    parser.add_argument("--stage", type=Path, help="Verified signed outputs from both architectures")
    args = parser.parse_args()
    check_tag(args.tag)
    if args.stage:
        stage_files(args.tag, args.stage)
