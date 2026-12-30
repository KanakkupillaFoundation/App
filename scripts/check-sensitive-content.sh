#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright 2026 Kanakkupilla contributors.
# Current-tree signal check; the existing full-history TruffleHog gate is separate.
set -euo pipefail
umask 077

if [ "$#" -gt 1 ]; then
  echo "Usage: $0 [tree-root]" >&2
  exit 2
fi
cd "${1:-.}"
shopt -s nocasematch
inventory="$(mktemp "${TMPDIR:-/tmp}/kanakkupilla-sensitive-tree.XXXXXXXX")"
trap 'rm -f -- "$inventory"' EXIT
if ! find . -mindepth 1 -print0 > "$inventory"; then
  echo "Sensitive-content inventory failed; no clean result is available." >&2
  exit 2
fi
printf '\0' >> "$inventory"
entries=0
findings=0
complete=0
while IFS= read -r -d '' file; do
  if [ -z "$file" ]; then complete=1; break; fi
  entries=$((entries + 1))
  if [ "$entries" -gt 40000 ]; then
    echo "Sensitive-content tree exceeds the declared source entry limit." >&2
    exit 2
  fi
  if [ -L "$file" ] || { [ ! -d "$file" ] && [ ! -f "$file" ]; }; then
    echo "Sensitive-content tree contains an alias or special entry." >&2
    exit 2
  fi
  [ -f "$file" ] || continue
  case "${file##*/}" in
    *.cs|*.axaml|*.csproj|*.props|*.targets|*.slnx|*.json|*.md|*.yml|*.yaml|*.sh|*.py|*.ps1|*.ts|*.tsx|*.js|*.mjs|*.cjs|*.jxa|*.xml|*.config|*.toml|*.sql|*.html|*.txt|*.license|*.env|.env|.npmrc|.gitignore|.gitattributes|Dockerfile) ;;
    *) continue ;;
  esac
  # Print only location/category, never the matched credential or source line.
  # Exit 1 means a finding; any scan error fails closed instead of being hidden.
  if finding="$(LC_ALL=C awk '
    BEGIN {
      label[1]="private key block"; pattern[1]="-----BEGIN (RSA |DSA |EC |OPENSSH |PGP )?PRIVATE KEY-----"
      label[2]="AWS access key"; pattern[2]="(A3T[A-Z0-9]|AKIA|ASIA)[A-Z0-9]{16}"
      label[3]="GitHub token"; pattern[3]="gh[pousr]_[A-Za-z0-9_]{30,}"
      label[4]="OpenAI API key"; pattern[4]="sk-(proj-)?[A-Za-z0-9_-]{32,}"
      label[5]="Google API key"; pattern[5]="AIza[0-9A-Za-z_-]{35}"
      label[6]="Slack token"; pattern[6]="xox[baprs]-[A-Za-z0-9-]{20,}"
      label[7]="Stripe secret key"; pattern[7]="(sk|rk)_(live|test)_[0-9A-Za-z]{24,}"
      label[8]="JWT bearer token"; pattern[8]="eyJ[A-Za-z0-9_-]{20,}\\.[A-Za-z0-9_-]{20,}\\.[A-Za-z0-9_-]{20,}"
      label[9]="Azure storage account key"; pattern[9]="AccountKey=[A-Za-z0-9+/=]{40,}"
      label[10]="literal credential assignment"; pattern[10]="(access[_-]?token|refresh[_-]?token|client[_-]?secret|api[_-]?key|password|secret)[[:space:]]*[:=][[:space:]]*[\"\047]?[A-Za-z0-9_./+=-]{24,}"
    }
    {
      for (rule=1; rule<=10; rule++) {
        if ((rule == 10 ? tolower($0) : $0) ~ pattern[rule]) {
          printf "%s:%d: %s\n", FILENAME, FNR, label[rule]
          found=1
          exit
        }
      }
    }
    END { if (found) exit 1 }
  ' "$file")"; then
    continue
  else
    status=$?
    if [ "$status" -ne 1 ] || [ -z "$finding" ]; then
      echo "Sensitive-content scan failed; no clean result is available." >&2
      exit 2
    fi
    findings=$((findings + 1))
    if [ "$findings" -le 80 ]; then printf '%s\n' "$finding"; fi
  fi
done < "$inventory"
if [ "$complete" -ne 1 ]; then
  echo "Sensitive-content inventory could not be read completely." >&2
  exit 2
fi
if [ "$findings" -ne 0 ]; then
  echo "Sensitive-content policy failed; locations are capped at 80 files."
  exit 1
fi
echo "Kanakkupilla current-tree sensitive-content policy passed."
