#!/usr/bin/env bash
set -euo pipefail

# Compatibility entry point: explicit targets, preserving data unless --clean.
repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
if [[ "$#" -gt 0 ]] && [[ "$1" != --* ]]; then
  repository_root="$1"
  shift
fi
exec python3 "$repository_root/scripts/dev/run-selected.py" --workspace "$repository_root" "$@"
