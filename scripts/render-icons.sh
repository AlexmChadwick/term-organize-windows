#!/usr/bin/env bash
# Copyright (C) 2026 Term Organize contributors.
# SPDX-License-Identifier: AGPL-3.0-only
# Regenerate the checked-in assets with an FFmpeg build that includes librsvg.
set -euo pipefail
cd "$(dirname "$0")/../src/TermOrganize.App/Assets"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

render_icon() {
    ffmpeg -nostdin -loglevel error -y -width "$1" -height "$2" -keep_ar 0 \
        -i TermOrganize.svg -frames:v 1 -pix_fmt rgba -threads 1 "$3"
}

render_icon 44 44 Square44x44Logo.png
render_icon 150 150 Square150x150Logo.png
render_icon 50 50 StoreLogo.png
render_icon 310 150 Wide310x150Logo.png
render_icon 620 300 SplashScreen.png
render_icon 32 32 tray.png

inputs=()
maps=()
sizes=(16 20 24 32 40 48 64 96 128 256)
for index in "${!sizes[@]}"; do
    size=${sizes[index]}
    render_icon "$size" "$size" "$work/$size.png"
    inputs+=(-i "$work/$size.png")
    maps+=(-map "$index:v")
done
ffmpeg -nostdin -loglevel error -y "${inputs[@]}" "${maps[@]}" -c:v copy TermOrganize.ico
