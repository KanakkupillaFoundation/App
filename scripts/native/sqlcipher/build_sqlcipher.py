#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
"""Compatibility entrypoint for the shared SQLCipher producer; no local build policy."""
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from framework_sqlcipher_entrypoint import main

if __name__ == "__main__":
    main("producer")
