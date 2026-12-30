#!/usr/bin/env python3
"""Validate the release-relevant structure and license policy of an SPDX JSON SBOM."""

from __future__ import annotations

import argparse
import json
from pathlib import Path
import re
from typing import Any


PROHIBITED_LICENSES = {
    "AGPL-3.0-only",
    "AGPL-3.0-or-later",
    "GPL-2.0-only",
    "GPL-2.0-or-later",
    "GPL-3.0-only",
    "GPL-3.0-or-later",
    "SSPL-1.0",
}


def license_ids(expression: str) -> set[str]:
    return set(re.findall(r"[A-Za-z0-9.+-]+", expression))


def validate(document: dict[str, Any], raw: str) -> list[str]:
    errors: list[str] = []
    if document.get("spdxVersion") != "SPDX-2.3":
        errors.append("spdxVersion must be SPDX-2.3")
    if document.get("dataLicense") != "CC0-1.0":
        errors.append("dataLicense must be CC0-1.0")
    if document.get("SPDXID") != "SPDXRef-DOCUMENT":
        errors.append("document SPDXID must be SPDXRef-DOCUMENT")
    if not document.get("name") or not document.get("documentNamespace"):
        errors.append("document name and namespace are required")

    creation = document.get("creationInfo")
    if not isinstance(creation, dict) or not creation.get("created") or not creation.get("creators"):
        errors.append("creationInfo must include created and creators")

    packages = document.get("packages")
    if not isinstance(packages, list) or not packages:
        errors.append("at least one package is required")
        packages = []
    relationships = document.get("relationships")
    if not isinstance(relationships, list) or not relationships:
        errors.append("at least one relationship is required")

    for package in packages:
        if not isinstance(package, dict):
            errors.append("every package must be an object")
            continue
        for field in ("licenseConcluded", "licenseDeclared"):
            expression = str(package.get(field, "NOASSERTION"))
            prohibited = license_ids(expression) & PROHIBITED_LICENSES
            if prohibited:
                errors.append(
                    f"{package.get('name', 'unknown')} declares prohibited license(s): "
                    + ", ".join(sorted(prohibited))
                )

    if "/Users/" in raw or re.search(r"[A-Za-z]:\\\\Users\\\\", raw):
        errors.append("SBOM contains a private workstation user path")
    return errors


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("sbom", type=Path)
    args = parser.parse_args()

    raw = args.sbom.read_text(encoding="utf-8")
    document = json.loads(raw)
    errors = validate(document, raw)
    if errors:
        for error in errors:
            print(f"ERROR: {error}")
        return 1

    packages = document["packages"]
    no_assertion = sum(
        1 for package in packages if package.get("licenseConcluded") == "NOASSERTION"
    )
    print(
        f"SPDX validation passed: packages={len(packages)} "
        f"relationships={len(document['relationships'])} license_noassertion={no_assertion}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
