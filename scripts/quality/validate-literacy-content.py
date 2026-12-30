#!/usr/bin/env python3
"""Validate the approved, offline financial-literacy content manifest."""

from __future__ import annotations

import argparse
from datetime import date
import json
from pathlib import Path
import re
from typing import Any
from urllib.parse import urlparse


REPOSITORY_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_MANIFEST = (
    REPOSITORY_ROOT
    / "src"
    / "Kanakkupilla.UI"
    / "Assets"
    / "Data"
    / "financial-literacy.en-IN.json"
)
ALLOWED_SOURCE_HOSTS = {"investor.sebi.gov.in", "rbi.org.in", "www.rbi.org.in"}
ALLOWED_CATEGORIES = {"budgeting", "saving", "emergency_fund", "debt"}
ALLOWED_CONTEXTS = {"account", "budget", "emi", "goal", "plan", "report"}
PROHIBITED_COPY = (
    re.compile(r"\b(?:buy|sell)\b", re.IGNORECASE),
    re.compile(r"\b(?:guaranteed?|assured?)\b", re.IGNORECASE),
    re.compile(r"\b(?:best|top)\s+(?:fund|stock|bank|insurer|investment|product)\b", re.IGNORECASE),
    re.compile(r"\b(?:expected|annual|monthly)\s+returns?\b", re.IGNORECASE),
    re.compile(r"\b(?:section\s+\d+|tax\s+deduction|tax\s+limit)\b", re.IGNORECASE),
    re.compile(r"(?:₹|\bRs\.?\s*|\bINR\s*)\d", re.IGNORECASE),
    re.compile(r"\b\d+(?:\.\d+)?\s*%"),
)


def parse_iso_date(value: Any, field: str, errors: list[str]) -> date | None:
    if not isinstance(value, str):
        errors.append(f"{field} must be an ISO date")
        return None
    try:
        return date.fromisoformat(value)
    except ValueError:
        errors.append(f"{field} must use yyyy-mm-dd")
        return None


def validate_manifest(document: Any, today: date | None = None) -> list[str]:
    today = today or date.today()
    errors: list[str] = []
    if not isinstance(document, dict):
        return ["manifest root must be an object"]

    if document.get("schemaVersion") != 1:
        errors.append("schemaVersion must be 1")
    if not re.fullmatch(r"[1-9]\d*\.\d+\.\d+", str(document.get("contentVersion", ""))):
        errors.append("contentVersion must be a numeric semantic version")
    if document.get("locale") != "en-IN":
        errors.append("locale must be en-IN")
    if document.get("status") != "approved":
        errors.append("status must be approved")

    reviewed_on = parse_iso_date(document.get("reviewedOn"), "reviewedOn", errors)
    if reviewed_on is not None:
        if reviewed_on > today:
            errors.append("reviewedOn cannot be in the future")
        if (today - reviewed_on).days > 365:
            errors.append("content review is older than 365 days")
    if not str(document.get("reviewOwner", "")).strip():
        errors.append("reviewOwner is required")
    boundary = str(document.get("adviceBoundary", "")).casefold()
    if "general financial education" not in boundary or "no personalized" not in boundary:
        errors.append("adviceBoundary must state the general-education/no-personalization limit")

    sources = document.get("sources")
    if not isinstance(sources, list) or not sources:
        errors.append("sources must be a non-empty array")
        sources = []
    source_ids: set[str] = set()
    for index, source in enumerate(sources):
        prefix = f"sources[{index}]"
        if not isinstance(source, dict):
            errors.append(f"{prefix} must be an object")
            continue
        source_id = str(source.get("id", "")).strip()
        if not source_id or source_id in source_ids:
            errors.append(f"{prefix}.id must be non-empty and unique")
        source_ids.add(source_id)
        if not str(source.get("publisher", "")).strip() or not str(source.get("title", "")).strip():
            errors.append(f"{prefix} requires publisher and title")
        url = urlparse(str(source.get("url", "")))
        if url.scheme != "https" or url.hostname not in ALLOWED_SOURCE_HOSTS:
            errors.append(f"{prefix}.url must be HTTPS on an approved official host")
        accessed_on = parse_iso_date(source.get("accessedOn"), f"{prefix}.accessedOn", errors)
        if accessed_on is not None and accessed_on > today:
            errors.append(f"{prefix}.accessedOn cannot be in the future")

    items = document.get("items")
    if not isinstance(items, list) or len(items) != 4:
        errors.append("first-release manifest must contain exactly four approved items")
        items = items if isinstance(items, list) else []
    item_ids: set[int] = set()
    for index, item in enumerate(items):
        prefix = f"items[{index}]"
        if not isinstance(item, dict):
            errors.append(f"{prefix} must be an object")
            continue
        item_id = item.get("id")
        if not isinstance(item_id, int) or isinstance(item_id, bool) or item_id <= 0 or item_id in item_ids:
            errors.append(f"{prefix}.id must be a positive unique integer")
        elif isinstance(item_id, int):
            item_ids.add(item_id)
        if item.get("category") not in ALLOWED_CATEGORIES:
            errors.append(f"{prefix}.category is not approved for the first release")
        title = str(item.get("title", "")).strip()
        content = str(item.get("content", "")).strip()
        if not title or len(title) > 200:
            errors.append(f"{prefix}.title must contain 1-200 characters")
        if not content or len(content) > 1000:
            errors.append(f"{prefix}.content must contain 1-1000 characters")
        for pattern in PROHIBITED_COPY:
            if pattern.search(f"{title} {content}"):
                errors.append(f"{prefix} contains prohibited recommendation or volatile-value copy")
                break
        references = item.get("sourceIds")
        if not isinstance(references, list) or not references or any(
            reference not in source_ids for reference in references
        ):
            errors.append(f"{prefix}.sourceIds must reference declared official sources")
        contexts = item.get("contextKeys")
        if not isinstance(contexts, list) or not contexts or any(
            context not in ALLOWED_CONTEXTS for context in contexts
        ):
            errors.append(f"{prefix}.contextKeys contains an unsupported delivery context")

    return errors


def validate_path(path: Path, today: date | None = None) -> list[str]:
    try:
        document = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, UnicodeError, json.JSONDecodeError) as error:
        return [f"manifest could not be read: {error}"]
    return validate_manifest(document, today)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("manifest", type=Path, nargs="?", default=DEFAULT_MANIFEST)
    args = parser.parse_args()

    errors = validate_path(args.manifest)
    if errors:
        for error in errors:
            print(f"ERROR: {error}")
        return 1

    document = json.loads(args.manifest.read_text(encoding="utf-8"))
    print(
        "Financial-literacy validation passed: "
        f"version={document['contentVersion']} locale={document['locale']} "
        f"items={len(document['items'])} sources={len(document['sources'])}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
