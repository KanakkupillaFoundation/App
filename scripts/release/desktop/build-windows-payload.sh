#!/usr/bin/env bash
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
runtime_identifier="${1:-win-arm64}"

case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*) ;;
  *)
    printf 'The production Windows payload uses Windows App SDK native build tools and must be built on Windows.\n' >&2
    printf 'Run scripts/release/desktop/build-windows-payload.ps1 -RuntimeIdentifier %s on a pinned Windows builder.\n' \
      "$runtime_identifier" >&2
    exit 2
    ;;
esac

# Remaining arguments supply explicit admitted Framework/native/tool paths.
if (( $# > 0 )); then shift; fi
powershell.exe -NoProfile -ExecutionPolicy Bypass \
  -File "$repository_root/scripts/release/desktop/build-windows-payload.ps1" \
  -RuntimeIdentifier "$runtime_identifier" "$@"
