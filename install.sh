#!/usr/bin/env bash
# Build and install the full project for the desktop user (not as root).
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
exec python3 "$ROOT/studio/MS06_setup.py" install --from-source --renderer-dir "$ROOT" "$@"
