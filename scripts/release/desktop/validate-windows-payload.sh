#!/usr/bin/env bash
set -euo pipefail

if [[ "$#" -ne 2 ]]; then
  printf 'Usage: %s <publish-directory> <win-arm64|win-x64>\n' "$0" >&2
  exit 2
fi

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
publish_directory="$1"
runtime_identifier="$2"
executable="$publish_directory/Kanakkupilla.exe"

case "$runtime_identifier" in
  win-arm64) expected_architecture='Aarch64' ;;
  win-x64) expected_architecture='x86-64' ;;
  *)
    printf 'Unsupported Windows runtime identifier: %s\n' "$runtime_identifier" >&2
    exit 2
    ;;
esac

if [[ ! -d "$publish_directory" ]] || [[ ! -s "$executable" ]]; then
  printf 'Windows validation failed: publish directory or executable is missing.\n' >&2
  exit 1
fi

executable_description="$(file "$executable")"
if [[ "$executable_description" != *"$expected_architecture"* ]] \
  || [[ "$executable_description" != *"GUI"* ]]; then
  printf 'Windows validation failed: expected a %s GUI executable, found: %s\n' \
    "$expected_architecture" \
    "$executable_description" >&2
  exit 1
fi

for required_file in \
  Kanakkupilla.dll \
  Kanakkupilla.deps.json \
  Kanakkupilla.runtimeconfig.json \
  e_sqlcipher.dll \
  LICENSE.txt \
  THIRD-PARTY-NOTICES-DOTNET.txt; do
  if [[ ! -s "$publish_directory/$required_file" ]]; then
    printf 'Windows validation failed: required payload file is missing: %s\n' "$required_file" >&2
    exit 1
  fi
done

python3 "$repository_root/scripts/release/verify-distribution-notices.py" --layout desktop "$publish_directory"

if find "$publish_directory" -type f -name 'secure-storage.json' -print -quit | grep . >/dev/null; then
  printf 'Windows validation failed: plaintext secure storage was published.\n' >&2
  exit 1
fi

if find "$publish_directory" -type f -name '*.pdb' -print -quit | grep . >/dev/null; then
  printf 'Windows validation failed: release payload contains debug symbols.\n' >&2
  exit 1
fi

# Keep the consumer open until EOF so pipefail cannot convert a detected
# repository path into a false pass through upstream SIGPIPE.
if ! repository_paths="$(find "$publish_directory" -type f -print0 \
  | xargs -0 strings 2>/dev/null \
  | { grep -F "$repository_root" || [[ "$?" -eq 1 ]]; })"; then
  printf 'Windows validation failed: payload paths could not be fully inspected.\n' >&2
  exit 1
fi
if [[ -n "$repository_paths" ]]; then
  printf 'Windows validation failed: payload contains an absolute repository path.\n' >&2
  exit 1
fi

executable_hash="$(shasum -a 256 "$executable" | awk '{ print $1 }')"
payload_size="$(du -sh "$publish_directory" | awk '{ print $1 }')"
printf 'Windows payload verified: runtime=%s architecture=%s size=%s executableSHA256=%s\n' \
  "$runtime_identifier" \
  "$expected_architecture" \
  "$payload_size" \
  "$executable_hash"
