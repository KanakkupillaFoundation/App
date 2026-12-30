#!/usr/bin/env python3
"""Read Android publication defaults from Directory.Build.props."""

from __future__ import annotations

import argparse
import json
import pathlib
import sys
import xml.etree.ElementTree as ET


def read_version(props_path: pathlib.Path) -> dict[str, str | int]:
    if not props_path.exists():
        raise FileNotFoundError(f"Version props file not found: {props_path}")

    root = ET.parse(props_path).getroot()
    display_version = root.findtext(".//AppDisplayVersion")
    version_code_text = root.findtext(".//AppVersionCode")

    if not display_version:
        raise ValueError("AppDisplayVersion is missing from Directory.Build.props")
    if not version_code_text:
        raise ValueError("AppVersionCode is missing from Directory.Build.props")

    try:
        version_code = int(version_code_text)
    except ValueError as exc:
        raise ValueError(f"AppVersionCode must be an integer: {version_code_text}") from exc

    return {
        "app_display_version": display_version,
        "app_version_code": version_code,
    }


def write_github_output(values: dict[str, str | int], output_path: str | None) -> None:
    if not output_path:
        return

    with open(output_path, "a", encoding="utf-8") as output:
        for key, value in values.items():
            output.write(f"{key}={value}\n")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument(
        "--props",
        default="Directory.Build.props",
        help="Path to Directory.Build.props, relative to the current directory by default.",
    )
    parser.add_argument("--json", action="store_true", help="Print all values as JSON.")
    parser.add_argument(
        "--field",
        choices=("app_display_version", "app_version_code"),
        help="Print a single value.",
    )
    parser.add_argument(
        "--github-output",
        action="store_true",
        help="Append values to the GITHUB_OUTPUT file.",
    )
    args = parser.parse_args()

    values = read_version(pathlib.Path(args.props))

    if args.github_output:
        import os

        write_github_output(values, os.environ.get("GITHUB_OUTPUT"))

    if args.field:
        print(values[args.field])
    elif args.json:
        print(json.dumps(values, sort_keys=True))
    elif not args.github_output:
        for key, value in values.items():
            print(f"{key}={value}")

    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as ex:
        print(f"read-version failed: {ex}", file=sys.stderr)
        raise SystemExit(1)
