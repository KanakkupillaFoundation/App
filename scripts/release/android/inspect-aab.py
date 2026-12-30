#!/usr/bin/env python3
"""Read publication metadata from an Android App Bundle.

The AAB manifest is stored as a compiled protobuf at
base/manifest/AndroidManifest.xml. This parser only understands the small
XmlNode/XmlElement/XmlAttribute subset needed for release validation, so it
does not require bundletool or generated protobuf classes.
"""

from __future__ import annotations

import pathlib
import sys
import zipfile
from dataclasses import dataclass, field
from typing import Iterator


@dataclass
class Element:
    name: str = ""
    attributes: dict[str, str] = field(default_factory=dict)
    children: list["Element"] = field(default_factory=list)


def read_varint(data: bytes, offset: int) -> tuple[int, int]:
    shift = 0
    value = 0
    while offset < len(data):
        byte = data[offset]
        offset += 1
        value |= (byte & 0x7F) << shift
        if not byte & 0x80:
            return value, offset
        shift += 7
    raise ValueError("Truncated protobuf varint")


def fields(data: bytes) -> Iterator[tuple[int, int, int | bytes]]:
    offset = 0
    while offset < len(data):
        tag, offset = read_varint(data, offset)
        field_number = tag >> 3
        wire_type = tag & 0x07

        if wire_type == 0:
            value, offset = read_varint(data, offset)
            yield field_number, wire_type, value
        elif wire_type == 1:
            value = data[offset : offset + 8]
            offset += 8
            yield field_number, wire_type, value
        elif wire_type == 2:
            length, offset = read_varint(data, offset)
            value = data[offset : offset + length]
            offset += length
            yield field_number, wire_type, value
        elif wire_type == 5:
            value = data[offset : offset + 4]
            offset += 4
            yield field_number, wire_type, value
        else:
            raise ValueError(f"Unsupported protobuf wire type: {wire_type}")


def text(value: int | bytes) -> str | None:
    if not isinstance(value, bytes):
        return None
    try:
        decoded = value.decode("utf-8")
    except UnicodeDecodeError:
        return None
    if all(ch in "\r\n\t" or ord(ch) >= 32 for ch in decoded):
        return decoded
    return None


def primitive_value(data: bytes) -> str | None:
    for _, wire_type, value in fields(data):
        if wire_type == 0:
            return str(value)
        if wire_type == 2 and isinstance(value, bytes):
            nested = primitive_value(value)
            if nested is not None:
                return nested
    return None


def parse_attribute(data: bytes) -> tuple[str, str] | None:
    name = ""
    string_value: str | None = None
    compiled_value: str | None = None

    for field_number, wire_type, value in fields(data):
        if wire_type != 2 or not isinstance(value, bytes):
            continue
        if field_number == 2:
            name = text(value) or ""
        elif field_number == 3:
            string_value = text(value)
        elif field_number == 6:
            compiled_value = primitive_value(value)

    if not name:
        return None
    return name, string_value if string_value not in (None, "") else (compiled_value or "")


def parse_node(data: bytes) -> Element:
    for field_number, wire_type, value in fields(data):
        if field_number == 1 and wire_type == 2 and isinstance(value, bytes):
            return parse_element(value)
    return Element()


def parse_element(data: bytes) -> Element:
    element = Element()
    for field_number, wire_type, value in fields(data):
        if wire_type != 2 or not isinstance(value, bytes):
            continue
        if field_number == 3:
            element.name = text(value) or ""
        elif field_number == 4:
            attribute = parse_attribute(value)
            if attribute is not None:
                key, attr_value = attribute
                element.attributes[key] = attr_value
        elif field_number == 5:
            child = parse_node(value)
            if child.name:
                element.children.append(child)
    return element


def child_named(element: Element, name: str) -> Element | None:
    for child in element.children:
        if child.name == name:
            return child
    return None


def inspect_aab(path: pathlib.Path) -> dict[str, str]:
    with zipfile.ZipFile(path) as bundle:
        manifest_bytes = bundle.read("base/manifest/AndroidManifest.xml")

    manifest = parse_node(manifest_bytes)
    uses_sdk = child_named(manifest, "uses-sdk")
    if uses_sdk is None:
        raise ValueError("AAB manifest is missing uses-sdk")
    application = child_named(manifest, "application")
    if application is None:
        raise ValueError("AAB manifest is missing application")

    values = {
        "package_name": manifest.attributes.get("package", ""),
        "version_code": manifest.attributes.get("versionCode", ""),
        "version_name": manifest.attributes.get("versionName", ""),
        "target_sdk": uses_sdk.attributes.get("targetSdkVersion", ""),
        "predictive_back_enabled": application.attributes.get(
            "enableOnBackInvokedCallback", ""
        ),
    }
    missing = [key for key, value in values.items() if not value]
    if missing:
        raise ValueError(f"AAB manifest is missing: {', '.join(missing)}")
    return values


def main() -> int:
    if len(sys.argv) != 2:
        print("Usage: inspect-aab.py <path-to-aab>", file=sys.stderr)
        return 2

    values = inspect_aab(pathlib.Path(sys.argv[1]))
    for key in (
        "package_name",
        "version_code",
        "version_name",
        "target_sdk",
        "predictive_back_enabled",
    ):
        print(f"{key}={values[key]}")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        print(f"inspect-aab failed: {exc}", file=sys.stderr)
        raise SystemExit(1)
