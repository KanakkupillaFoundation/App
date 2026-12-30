#!/usr/bin/env bash
set -euo pipefail

export DOTNET_EXE="${DOTNET_EXE:-$(command -v dotnet)}"
# Preserve the former implicit Debug configuration and per-head native operands.
python3 scripts/build/framework-sdk-phase.py build \
  --project Kanakkupilla.slnx --configuration Debug
