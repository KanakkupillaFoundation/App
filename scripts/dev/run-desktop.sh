#!/usr/bin/env bash
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repository_root"
: "${KANAKKUPILLA_HOST_RID:?Supply the admitted current desktop host RID.}"
: "${KANAKKUPILLA_DEVELOPMENT_HOME:?Supply the explicit development data home.}"
export KANAKKUPILLA_DEVELOPMENT_HOME
export DOTNET_EXE="${DOTNET_EXE:-$(command -v dotnet)}"
exec python3 scripts/build/framework-sdk-phase.py run-desktop \
  --project src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj \
  --configuration Debug --target-framework net10.0 \
  --runtime-identifier "$KANAKKUPILLA_HOST_RID"
