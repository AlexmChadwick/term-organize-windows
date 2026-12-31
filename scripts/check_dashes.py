#!/usr/bin/env python3
# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only
"""Fail when a tracked text file gains U+2013, U+2014, or U+2212.

Characters that were already in the tree are counted per file in
dash-baseline.txt. A file may stay at or under its count, never over it.
Files that are not listed must have none. Tracked file names are checked too.
Escapes such as \\u2013 are plain ASCII and pass.
"""

import subprocess
import sys
from pathlib import Path

PROHIBITED = {"\u2013": "U+2013", "\u2014": "U+2014", "\u2212": "U+2212"}
BASELINE = "scripts/dash-baseline.txt"


def decode(data):
    """Text of a file, or None when it is binary. Git uses the same NUL test."""
    if data.startswith((b"\xff\xfe", b"\xfe\xff")):
        return data.decode("utf-16", errors="replace")
    if b"\0" in data[:8000]:
        return None
    return data.decode("utf-8", errors="replace")


def find(text):
    """(line number, code point, line) for each prohibited character."""
    return [
        (number, PROHIBITED[char], line.strip())
        for number, line in enumerate(text.split("\n"), 1)
        for char in line
        if char in PROHIBITED
    ]


def read_baseline(path):
    allowed: dict[str, int] = {}
    if not path.exists():
        return allowed
    for line in path.read_text(encoding="utf-8").splitlines():
        if line.strip() and not line.startswith("#"):
            count, name = line.split(maxsplit=1)
            allowed[name] = int(count)
    return allowed


def check(root):
    """Returns (errors, notes) for the files git tracks under root."""
    listed = subprocess.run(
        ["git", "ls-files", "-z"], cwd=root, check=True, stdout=subprocess.PIPE
    ).stdout
    names = [
        name for name in listed.decode("utf-8", "surrogateescape").split("\0") if name
    ]
    allowed = read_baseline(root / BASELINE)
    errors, notes, counts = [], [], {}
    for name in names:
        if find(name):
            errors.append(f"{name!a}: the file name has a prohibited character")
        path = root / name
        if path.is_symlink() or not path.is_file():
            continue
        text = decode(path.read_bytes())
        if text is None:
            continue
        hits = find(text)
        counts[name] = len(hits)
        limit = allowed.get(name, 0)
        if len(hits) > limit:
            errors.append(f"{name!a}: {len(hits)} prohibited, {limit} allowed")
            errors.extend(
                f"  line {number}: {code} in {line[:120]!a}"
                for number, code, line in hits
            )
    for name, limit in allowed.items():
        if counts.get(name, 0) < limit:
            notes.append(
                f"{name}: baseline is {limit}, found {counts.get(name, 0)}. Lower it in {BASELINE}."
            )
    return errors, notes


def main():
    errors, notes = check(Path(__file__).resolve().parent.parent)
    for note in notes:
        print("note: " + note)
    if errors:
        print("\n".join(errors))
        print(
            "Use a plain hyphen, a comma, or the word 'to'. In code, use an escape such as \\u2013."
        )
        return 1
    print("No new U+2013, U+2014, or U+2212 characters.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
