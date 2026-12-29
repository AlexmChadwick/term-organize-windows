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
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
VERSION = ET.parse(ROOT / "src/TermOrganize.App/TermOrganize.App.csproj").findtext(".//Version", "")
ARCHES = ("x64", "arm64")
MANIFESTS = Path("manifests/a/AlexmChadwick/TermOrganize") / VERSION
PACKAGE_ID = "AlexmChadwick.TermOrganize"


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


def stage_files(tag: str, folder: Path) -> dict[str, str]:
    expected = release_files(tag)
    if {p.name for p in folder.iterdir()} != expected:
        raise ValueError("Expected only two app MSIX files, two runtime MSIX files and two portable ZIPs")
    for name in ("LICENSE", "NOTICE.md"):
        shutil.copyfile(ROOT / name, folder / name)
    hashes = {}
    for path in sorted(folder.iterdir()):
        if path.is_symlink() or not path.is_file() or not path.stat().st_size:
            raise ValueError(f"Invalid or empty release file: {path}")
        with path.open("rb") as stream:
            hashes[path.name] = hashlib.file_digest(stream, "sha256").hexdigest()
    lines = (f"{digest}  {name}\n" for name, digest in hashes.items())
    (folder / "SHA256SUMS").write_text("".join(lines), encoding="ascii", newline="\n")
    return hashes


def render_winget(tag: str, folder: Path, hashes: dict[str, str], output: Path) -> None:
    """Use the signed bytes, including the complete AppxSignature.p7x for WinGet."""
    check_tag(tag)
    templates = ROOT / "winget" / MANIFESTS
    installer = f"{PACKAGE_ID}.installer.yaml"
    text = (templates / installer).read_text(encoding="utf-8")
    for arch in ARCHES:
        name = f"TermOrganize-{tag}-win-{arch}.msix"
        with ZipFile(folder / name) as msix:
            signature = msix.read("AppxSignature.p7x")
        if not signature or f"/releases/download/{tag}/{name}" not in text:
            raise ValueError(f"Missing signature or incorrect WinGet URL for {arch}")
        for kind, digest in (
            ("INSTALLER", hashes[name]),
            ("SIGNATURE", hashlib.sha256(signature).hexdigest()),
        ):
            token = f"__{arch.upper()}_{kind}_SHA256__"
            if text.count(token) != 1:
                raise ValueError(f"Expected one {token} in {installer}")
            text = text.replace(token, digest.upper())
    destination = output / MANIFESTS
    destination.mkdir(parents=True)
    (destination / installer).write_text(text, encoding="utf-8")
    for name in (f"{PACKAGE_ID}.yaml", f"{PACKAGE_ID}.locale.en-US.yaml"):
        shutil.copyfile(templates / name, destination / name)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag")
    parser.add_argument("--stage", type=Path, help="Verified signed outputs from both architectures")
    parser.add_argument("--winget", type=Path, help="Write WinGet manifests alongside the staged outputs")
    args = parser.parse_args()
    check_tag(args.tag)
    if args.winget and not args.stage:
        parser.error("--winget requires --stage")
    if args.stage:
        checksums = stage_files(args.tag, args.stage)
        if args.winget:
            render_winget(args.tag, args.stage, checksums, args.winget)
