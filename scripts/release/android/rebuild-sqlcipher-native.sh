#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# Supply the canonical producer's explicit pinned sources/tools and fresh --output.
# This entrypoint fixes Android; it never fetches sources or installs live assets.
exec python3 "$script_dir/../../native/framework_sqlcipher_entrypoint.py" android "$@"
