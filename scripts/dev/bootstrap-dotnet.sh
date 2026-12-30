#!/usr/bin/env bash
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
global_json="$repository_root/global.json"
if [[ $# -ne 2 || ${1:-} != --install-dir || ${2:-} != /* ]]; then
  printf 'Usage: %s --install-dir /absolute/user-selected/dotnet\n' "$0" >&2
  printf 'This opt-in provisioner installs the pinned SDK and restores workloads in that directory.\n' >&2
  exit 2
fi
install_directory="$2"

read_global_json() {
  python3 - "$global_json" "$1" <<'PY'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as stream:
    document = json.load(stream)
print(document["sdk"][sys.argv[2]])
PY
}

sdk_version="$(read_global_json version)"
dotnet="$install_directory/dotnet"
installer_commit="da3ce11ba63f3dbb0fb835d41bda2665d5c48e84"
installer_sha256="082f7685e156738a1b2e2ed8381a621870d4ce8e8c59278034556f05c186eb2e"

if [[ ! -x "$dotnet" ]] || [[ "$("$dotnet" --version 2>/dev/null || true)" != "$sdk_version" ]]; then
  installer="$(mktemp "${TMPDIR:-/tmp}/dotnet-install.XXXXXX.sh")"
  trap 'rm -f "$installer"' EXIT

  curl --proto '=https' --tlsv1.2 --fail --show-error --silent \
    --location "https://raw.githubusercontent.com/dotnet/install-scripts/$installer_commit/src/dotnet-install.sh" \
    --output "$installer"

  actual_installer_sha256="$(shasum -a 256 "$installer" | awk '{ print $1 }')"
  if [[ "$actual_installer_sha256" != "$installer_sha256" ]]; then
    printf 'dotnet-install.sh checksum mismatch: expected %s, found %s\n' \
      "$installer_sha256" \
      "$actual_installer_sha256" >&2
    exit 1
  fi

  bash "$installer" \
    --version "$sdk_version" \
    --install-dir "$install_directory" \
    --no-path
fi

export DOTNET_ROOT="$install_directory"
export PATH="$install_directory:$PATH"

"$dotnet" workload restore \
  "$repository_root/src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj"

if [[ "$(uname -s)" == "Darwin" ]]; then
  "$dotnet" workload restore \
    "$repository_root/src/Kanakkupilla.Platform.Apple/Kanakkupilla.Platform.Apple.csproj"
  "$dotnet" workload restore \
    "$repository_root/src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj"
fi

printf 'Kanakkupilla .NET SDK %s is ready at %s\n' "$sdk_version" "$dotnet"
printf 'For this shell, run:\n  export DOTNET_ROOT=%q\n  export PATH=%q:$PATH\n' \
  "$install_directory" \
  "$install_directory"
