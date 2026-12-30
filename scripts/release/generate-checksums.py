#!/usr/bin/env python3
"""Write a deterministic SHA-256 checksum manifest for release files."""

from __future__ import annotations

import argparse
import hashlib
import os
from pathlib import Path
import tempfile


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def build_manifest(output: Path, inputs: list[Path]) -> str:
    resolved_output = output.resolve()
    resolved_inputs = [path.resolve() for path in inputs]
    if resolved_output in resolved_inputs:
        raise ValueError("the checksum manifest cannot checksum itself")
    if any(not path.is_file() for path in resolved_inputs):
        missing = next(path for path in resolved_inputs if not path.is_file())
        raise FileNotFoundError(missing)
    if any(path.parent != resolved_output.parent for path in resolved_inputs):
        raise ValueError("all release files must share the checksum manifest directory")

    names = [path.name for path in resolved_inputs]
    if len(names) != len(set(names)):
        raise ValueError("release filenames must be unique")

    return "".join(
        f"{sha256(path)}  {path.name}\n"
        for path in sorted(resolved_inputs, key=lambda item: item.name)
    )


def write_atomic(output: Path, contents: str) -> None:
    output.parent.mkdir(parents=True, exist_ok=True)
    descriptor, temporary_name = tempfile.mkstemp(prefix=f".{output.name}.", dir=output.parent)
    temporary = Path(temporary_name)
    try:
        with os.fdopen(descriptor, "w", encoding="ascii", newline="\n") as destination:
            destination.write(contents)
            destination.flush()
            os.fsync(destination.fileno())
        os.replace(temporary, output)
    finally:
        temporary.unlink(missing_ok=True)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("files", nargs="+", type=Path)
    args = parser.parse_args()

    manifest = build_manifest(args.output, args.files)
    write_atomic(args.output, manifest)
    print(f"Wrote {len(args.files)} SHA-256 checksum(s) to {args.output}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
