#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright 2026 Kanakkupilla contributors.
"""Read-only routing to the shared source inspector; it grants no recovery."""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from export_public_tree import SOURCE_ROOT, load_public_owner


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("destination")
    options = parser.parse_args()
    try:
        owner = load_public_owner()
        result = owner.inspect(SOURCE_ROOT, options.destination)
    except (Exception, MemoryError):
        print("Public source inspection stopped; no recovery action was performed.", file=sys.stderr)
        return 2
    print(json.dumps(result, sort_keys=True, separators=(",", ":")))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
