#!/usr/bin/env bash
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repository_root"

: "${InnvtFrameworkRoot:?Set InnvtFrameworkRoot to an absolute authenticated Framework checkout.}"
export InnvtFrameworkRoot
python3 "$repository_root/scripts/native/framework_sqlcipher_entrypoint.py" validate

python3 scripts/quality/validate-literacy-content.py
export DOTNET_EXE="${DOTNET_EXE:-$(command -v dotnet)}"
# Keep per-head inputs; never impose one host RID on Android/iOS.
# Coherent multi-head native input composition is an execution prerequisite.
python3 scripts/build/framework-sdk-phase.py solution-quality \
  --project Kanakkupilla.slnx --configuration Release

python3 -m unittest discover -s scripts/release/android/tests -v
python3 -m unittest discover -s scripts/build/tests -v
git diff --check
