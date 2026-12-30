#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright 2026 Kanakkupilla contributors.
# App-owned policy only. The shared owner authenticates and materializes the tree.
set -euo pipefail
umask 077

if [ "$#" -gt 1 ]; then
  echo "Usage: $0 [tree-root]" >&2
  exit 2
fi
cd "${1:-.}"
shopt -s nocasematch

required=(LICENSE README.md CONTRIBUTING.md CODE_OF_CONDUCT.md SECURITY.md
  PRIVACY.md SUPPORT.md GOVERNANCE.md MAINTAINERS.md .github/CODEOWNERS
  .github/workflows/security.yml scripts/public-source.json
  scripts/export_public_tree.py scripts/inspect_public_export.py
  scripts/check-public-tree.sh scripts/check-sensitive-content.sh
  eng/PublicSourceReadiness.json docs/contributing/public-source.md)
failed=0
reported=0
report() {
  failed=1
  if [ "$reported" -lt 80 ]; then
    printf '%s: %s\n' "$1" "$2"
    reported=$((reported + 1))
  fi
}
for path in "${required[@]}"; do
  if [ ! -f "$path" ] || [ -L "$path" ]; then
    report "$path" "required ordinary public source file is missing"
  fi
done

inventory="$(mktemp "${TMPDIR:-/tmp}/kanakkupilla-public-tree.XXXXXXXX")"
trap 'rm -f -- "$inventory"' EXIT
if ! find . -mindepth 1 -print0 > "$inventory"; then
  echo "Public tree inventory failed; no clean result is available." >&2
  exit 2
fi
printf '\0' >> "$inventory"
entries=0
complete=0
while IFS= read -r -d '' path; do
  if [ -z "$path" ]; then complete=1; break; fi
  entries=$((entries + 1))
  if [ "$entries" -gt 40000 ]; then
    echo "Public tree exceeds the declared source entry limit." >&2
    exit 2
  fi
  base="${path##*/}"
  if [ -L "$path" ] || { [ ! -d "$path" ] && [ ! -f "$path" ]; }; then
    report "$path" "aliases or special entries must not ship"
  fi
  case "$base" in
    .git|.codex|.agents|.claude|.aws|.vs|.idea|node_modules|artifacts|TestResults|bin|obj|dist|.toolchains|.dotnet)
      report "$path" "private configuration or generated output must not ship" ;;
    .mcp.json|.env|.env.*|.DS_Store|*.pem|*.p12|*.pfx|*.p8|*.key|*.jks|*.keystore|*.mobileprovision|*.user|*.suo|*.nupkg|*.snupkg|*.eml|*.emlx|*.mbox|*.db|*.db-shm|*.db-wal|*.sqlite|*.sqlite3|*.kpbackup)
      report "$path" "credentials, local data or generated packages must not ship" ;;
  esac
  case "$path" in
    ./Server|./Website|./Tools|./Requirements)
      report "$path" "private repository boundaries must not ship" ;;
    ./docs/release/evidence/images|./docs/release/evidence/images/*)
      report "$path" "historical platform images require separate publication review" ;;
  esac
done < "$inventory"
if [ "$complete" -ne 1 ]; then
  echo "Public tree inventory could not be read completely." >&2
  exit 2
fi
if [ "$failed" -ne 0 ]; then
  echo "Public tree policy failed; findings are capped at 80 entries."
  exit 1
fi
echo "Kanakkupilla public tree policy passed."
