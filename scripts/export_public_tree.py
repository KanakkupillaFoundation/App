#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
# Copyright 2026 Kanakkupilla contributors.
"""Kanakkupilla policy and thin routing to the shared source delivery owner."""
from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import stat
import sys

SOURCE_ROOT = Path(__file__).resolve().parent.parent
_BOOTSTRAP_ATTEMPTED = False
_READINESS_KEYS = {
    "schemaVersion", "consumerId", "exporterProtocol", "codingComplete",
    "consumerControlSha256", "frameworkRepository", "publicationApproved",
}


def _read_source(path: Path, maximum: int) -> bytes:
    """Read one small ordinary App policy without following a final alias."""
    before = path.lstat()
    if not stat.S_ISREG(before.st_mode) or before.st_nlink != 1 or not 0 < before.st_size <= maximum:
        raise ValueError("Public source policy must be a small ordinary file")
    descriptor = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_CLOEXEC)
    try:
        opened = os.fstat(descriptor)
        with os.fdopen(descriptor, "rb", closefd=False) as source:
            data = source.read(maximum + 1)
        after = os.fstat(descriptor)
        def identity(value):
            return (value.st_dev, value.st_ino, value.st_mode, value.st_uid,
                    value.st_gid, value.st_nlink, value.st_size, value.st_mtime_ns,
                    value.st_ctime_ns, getattr(value, "st_flags", 0))
        if (identity(before) != identity(opened) or identity(opened) != identity(after)
                or identity(after) != identity(path.lstat()) or len(data) != opened.st_size):
            raise ValueError("Public source policy changed during admission")
        return data
    finally:
        os.close(descriptor)


def authorize_export(approved_readiness_sha256: str) -> None:
    """A prior accepted readiness digest is data, never permission to publish."""
    if re.fullmatch(r"[0-9a-f]{64}", approved_readiness_sha256) is None:
        raise ValueError("Supply the prior accepted Kanakkupilla readiness SHA-256")
    data = _read_source(SOURCE_ROOT / "eng/PublicSourceReadiness.json", 4096)
    if hashlib.sha256(data).hexdigest() != approved_readiness_sha256:
        raise ValueError("Kanakkupilla readiness differs from its prior accepted digest")
    def unique_object(pairs):
        document = {}
        for key, value in pairs:
            if key in document:
                raise ValueError("Repeated Kanakkupilla readiness field")
            document[key] = value
        return document
    readiness = json.loads(data.decode("ascii"), object_pairs_hook=unique_object)
    if (type(readiness) is not dict or set(readiness) != _READINESS_KEYS
            or type(readiness["schemaVersion"]) is not int or readiness["schemaVersion"] != 1
            or readiness["consumerId"] != "kanakkupilla"
            or type(readiness["exporterProtocol"]) is not int or readiness["exporterProtocol"] != 2
            or readiness["frameworkRepository"] is not None
            or readiness["publicationApproved"] is not False
            or readiness["codingComplete"] is not True):
        raise ValueError("Kanakkupilla public source coding readiness is held or unsupported")
    control = _read_source(SOURCE_ROOT / "scripts/public-source.json", 65536)
    if hashlib.sha256(control).hexdigest() != readiness["consumerControlSha256"]:
        raise ValueError("Kanakkupilla readiness names a different consumer source control")


def load_initial_bootstrap():
    """Enter the reviewed installed selector once, under its required name."""
    global _BOOTSTRAP_ATTEMPTED
    if _BOOTSTRAP_ATTEMPTED or "framework_root" in sys.modules:
        raise ValueError("A previous selector namespace or bootstrap attempt prevents reuse")
    # Record refusal of any replay before a loader factory can partially succeed.
    _BOOTSTRAP_ATTEMPTED = True
    sys.dont_write_bytecode = True
    portable_root = SOURCE_ROOT.parent / "Dependencies/InnvtFramework"
    try:
        portable_root.lstat()
        installed_root = portable_root
    except FileNotFoundError:
        if len(SOURCE_ROOT.parents) < 3:
            raise ValueError("This layout has no reviewed installed selector pair")
        installed_root = SOURCE_ROOT.parents[2] / "Framework"
    # The fixed installed pair is reviewed before invocation. The environment
    # supplies source DATA later; it never selects executable bootstrap code.
    selector_file = installed_root / "scripts/framework_root.py"
    selector_stat = selector_file.lstat()
    if (not stat.S_ISDIR(installed_root.lstat().st_mode)
            or not stat.S_ISREG(selector_stat.st_mode) or selector_stat.st_nlink != 1):
        raise ValueError("The installed selector pair is not ordinary")
    spec = importlib.util.spec_from_file_location("framework_root", selector_file)
    if spec is None or spec.loader is None:
        raise ValueError("The installed selector cannot be loaded")
    selector = importlib.util.module_from_spec(spec)
    sys.modules["framework_root"] = selector
    # A failed partial module stays retained; there is no deletion or reimport.
    spec.loader.exec_module(selector)
    return selector


def load_public_owner():
    if sys.platform not in {"linux", "darwin"} or sys.maxsize != 9223372036854775807:
        raise ValueError("Source delivery requires the admitted retained POSIX owner")
    selector = load_initial_bootstrap()
    included = SOURCE_ROOT.parent / "Dependencies/InnvtFramework"
    fallback = (SOURCE_ROOT.parents[2] / "Framework"
                if len(SOURCE_ROOT.parents) >= 3 else None)
    return selector.bootstrap_git_source(SOURCE_ROOT,
        explicit_framework_root=os.environ.get("INNVT_FRAMEWORK_ROOT"),
        included_roots=(included,), fallback_root=fallback)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--approved-readiness-sha256", required=True,
                        help="Prior independently accepted Kanakkupilla coding-readiness digest")
    parser.add_argument("destination", help="New name within an existing empty private parent")
    options = parser.parse_args()
    try:
        if sys.platform not in {"linux", "darwin"}:
            raise ValueError("Source delivery requires the admitted retained POSIX owner")
        authorize_export(options.approved_readiness_sha256)
        owner = load_public_owner()
        result = owner.export(options.destination)
    except (Exception, MemoryError):
        print("Public source export stopped. Readiness must be accepted; inspect any retained artifacts before retrying.",
              file=sys.stderr)
        return 2
    print(json.dumps(result, sort_keys=True, separators=(",", ":")))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
