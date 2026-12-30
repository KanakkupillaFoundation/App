#!/usr/bin/env bash
set -euo pipefail

base_branch="${BASE_BRANCH:-main}"
branches=(play-internal play-alpha play-beta play-production)

git rev-parse --verify "refs/heads/$base_branch" >/dev/null

for branch in "${branches[@]}"; do
  if git show-ref --verify --quiet "refs/heads/$branch"; then
    echo "$branch already exists."
  else
    git branch "$branch" "$base_branch"
    echo "Created $branch from $base_branch."
  fi

  if [[ "${PUSH_BRANCHES:-0}" == "1" ]]; then
    git push -u origin "$branch"
  fi
done
