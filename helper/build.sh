#!/bin/sh
# Builds the glow helper for Apple silicon and Intel Macs, and puts it in the plugin resources.
set -e
cd "$(dirname "$0")"
OUT=../src/Resources/claudedeck-glow
swiftc -O -target arm64-apple-macos12 glow.swift -o "${TMPDIR:-/tmp}"/claudedeck-glow-arm64
swiftc -O -target x86_64-apple-macos12 glow.swift -o "${TMPDIR:-/tmp}"/claudedeck-glow-x86_64
lipo -create "${TMPDIR:-/tmp}"/claudedeck-glow-arm64 "${TMPDIR:-/tmp}"/claudedeck-glow-x86_64 -output "$OUT"
strip -x "$OUT"
codesign --force --sign - "$OUT"
rm -f "${TMPDIR:-/tmp}"/claudedeck-glow-arm64 "${TMPDIR:-/tmp}"/claudedeck-glow-x86_64
echo "built $OUT"
