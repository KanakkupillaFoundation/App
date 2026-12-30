#!/usr/bin/env python3
"""Check first-party symbols/workspace paths and qualify vendor HOME-only hits."""

import argparse
import json
import os
from pathlib import Path
import stat
import struct
import sys


APP_ROOT = Path(__file__).resolve().parents[3]
FIRST_PARTY_DLLS = frozenset(
    f"Kanakkupilla.{name}.dll"
    for name in (
        "Application", "Domain", "Infrastructure", "Platform.Apple", "Platform.iOS", "UI"
    )
)
CHUNK_BYTES = 64 * 1024


class ValidationError(Exception):
    """The bundle cannot satisfy the release symbol/path contract."""


def producer_markers():
    candidates = [("checkout", str(APP_ROOT), False)]
    temporary = os.environ.get("TMPDIR")
    if temporary:
        candidates.append(("temporary directory", temporary, False))
    candidates.extend(
        [("private task", "/private/tmp/kanakkupilla-", True), ("private task", "/tmp/kanakkupilla-", True)]
    )
    candidates.append(("home", str(Path.home()), False))
    markers = {}
    for label, value, prefix in candidates:
        for spelling in (value, os.path.realpath(value)):
            spelling = spelling.rstrip("/")
            if len(spelling) < 8:
                raise ValidationError(f"producer {label} path is too broad to scan safely")
            for encoding in ("utf-8", "utf-16-le", "utf-16-be"):
                value = spelling.encode(encoding)
                boundaries = tuple(character.encode(encoding) for character in "/\\\0\"' \t\r\n")
                markers.setdefault(value, (value, label, encoding, prefix, boundaries))
    return list(markers.values())


def open_regular(path):
    before = path.lstat()
    if not stat.S_ISREG(before.st_mode):
        raise ValidationError("bundle entry is not a regular file")
    descriptor = os.open(path, os.O_RDONLY | os.O_NOFOLLOW)
    stream = os.fdopen(descriptor, "rb")
    after = os.fstat(stream.fileno())
    if not stat.S_ISREG(after.st_mode) or (before.st_dev, before.st_ino) != (
        after.st_dev, after.st_ino
    ):
        stream.close()
        raise ValidationError("bundle file changed while opening")
    return stream, after


def scan_paths(stream, file_size, markers, qualify_home):
    overlap = max(len(marker[0]) for marker in markers) + 2
    tail = b""
    remaining = file_size
    home_encodings = set()
    while True:
        chunk = stream.read(min(CHUNK_BYTES, remaining))
        if remaining and not chunk:
            raise ValidationError("bundle file became truncated while scanning")
        remaining -= len(chunk)
        final = remaining == 0
        content = tail + chunk
        for marker, label, encoding, prefix, boundaries in markers:
            position = content.find(marker)
            while position != -1:
                end = position + len(marker)
                boundary = any(content[end:end + len(value)] == value for value in boundaries)
                if prefix or boundary or (final and end == len(content)):
                    if label != "home" or not qualify_home:
                        raise ValidationError(f"contains a current producer {label} path")
                    home_encodings.add(encoding)
                position = content.find(marker, position + 1)
        if final:
            return home_encodings
        tail = content[-overlap:]


def is_vendor_binary(relative):
    parts = relative.parts
    if len(parts) == 1:
        return not relative.name.lower().startswith("kanakkupilla") and relative.suffix.lower() in (
            ".dll", ".dylib"
        )
    if len(parts) == 3 and parts[0] == "Frameworks" and parts[1].endswith(".framework"):
        name = parts[1][:-len(".framework")]
        return parts[2] == name and not name.lower().startswith("kanakkupilla")
    return False


def verify_pe_debug_records(stream, file_size):
    def read_at(offset, length):
        if offset < 0 or length < 0 or offset + length > file_size:
            raise ValidationError("truncated PE data")
        stream.seek(offset)
        data = stream.read(length)
        if len(data) != length:
            raise ValidationError("truncated PE read")
        return data

    dos = read_at(0, 64)
    if dos[:2] != b"MZ":
        raise ValidationError("first-party DLL lacks a DOS header")
    pe_offset = struct.unpack_from("<I", dos, 60)[0]
    if pe_offset < 64:
        raise ValidationError("invalid PE header offset")
    coff = read_at(pe_offset, 24)
    if coff[:4] != b"PE\0\0":
        raise ValidationError("first-party DLL lacks a PE signature")
    section_count = struct.unpack_from("<H", coff, 6)[0]
    optional_size = struct.unpack_from("<H", coff, 20)[0]
    if section_count == 0:
        raise ValidationError("PE has no sections")
    optional = read_at(pe_offset + 24, optional_size)
    if optional_size < 2:
        raise ValidationError("truncated PE optional header")
    magic = struct.unpack_from("<H", optional)[0]
    if magic == 0x10B:
        count_offset, directories_offset = 92, 96
    elif magic == 0x20B:
        count_offset, directories_offset = 108, 112
    else:
        raise ValidationError("unsupported PE optional header")
    if optional_size < directories_offset:
        raise ValidationError("truncated PE optional header")
    directory_count = struct.unpack_from("<I", optional, count_offset)[0]
    if directory_count * 8 > optional_size - directories_offset:
        raise ValidationError("truncated PE data directories")
    section_offset = pe_offset + 24 + optional_size
    section_bytes = read_at(section_offset, section_count * 40)
    headers_size = struct.unpack_from("<I", optional, 60)[0]
    if not section_offset + len(section_bytes) <= headers_size <= file_size:
        raise ValidationError("invalid PE header extent")
    sections = []
    for offset in range(0, len(section_bytes), 40):
        _, address, size, pointer = struct.unpack_from("<IIII", section_bytes, offset + 8)
        if size and (pointer < headers_size or pointer + size > file_size):
            raise ValidationError("invalid PE section extent")
        sections.append((address, size, pointer))

    def rva_offset(address, length):
        matches = []
        if address < headers_size and address + length <= headers_size:
            matches.append(address)
        for section_address, size, pointer in sections:
            if section_address <= address and address + length <= section_address + size:
                matches.append(pointer + address - section_address)
        if len(matches) != 1:
            raise ValidationError("unmapped or ambiguous PE debug data")
        return matches[0]

    if directory_count <= 6:
        return
    debug_address, debug_size = struct.unpack_from("<II", optional, directories_offset + 48)
    if not debug_address and not debug_size:
        return
    if not debug_address or not debug_size or debug_size % 28:
        raise ValidationError("invalid PE debug directory extent")
    debug_offset = rva_offset(debug_address, debug_size)
    for offset in range(0, debug_size, 28):
        _, _, _, _, debug_type, size, address, pointer = struct.unpack_from(
            "<IIHHIIII", read_at(debug_offset + offset, 28)
        )
        if size:
            if pointer + size > file_size:
                raise ValidationError("truncated PE debug payload")
            if address and rva_offset(address, size) != pointer:
                raise ValidationError("inconsistent PE debug payload offsets")
        if debug_type in (2, 17):
            kind = "CodeView" if debug_type == 2 else "embedded PDB"
            raise ValidationError(f"first-party DLL contains a {kind} debug record")


def verify_bundle(bundle):
    if not stat.S_ISDIR(bundle.lstat().st_mode):
        raise ValidationError("bundle must be a directory, not a symlink")
    markers = producer_markers()
    first_party = set()
    file_count = 0
    qualifications = []

    def walk_error(error):
        raise error

    for directory, directories, filenames in os.walk(bundle, followlinks=False, onerror=walk_error):
        for name in directories:
            if not stat.S_ISDIR((Path(directory) / name).lstat().st_mode):
                raise ValidationError("bundle contains a symlink or non-directory entry")
        for name in filenames:
            path = Path(directory) / name
            relative = path.relative_to(bundle)
            try:
                if path.suffix.lower() == ".pdb":
                    raise ValidationError("bundle contains a PDB file")
                stream, before = open_regular(path)
                with stream:
                    home_encodings = scan_paths(stream, before.st_size, markers, is_vendor_binary(relative))
                    if home_encodings:
                        qualifications.append({"path": relative.as_posix(), "encodings": sorted(home_encodings)})
                    if path.parent == bundle and name.lower().startswith("kanakkupilla") and (
                        path.suffix.lower() == ".dll"
                    ):
                        first_party.add(name)
                        verify_pe_debug_records(stream, before.st_size)
                    after = os.fstat(stream.fileno())
                    if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
                        raise ValidationError("bundle file changed during validation")
                file_count += 1
            except (OSError, ValidationError) as error:
                raise ValidationError(f"{relative}: {error}") from error
    if first_party != FIRST_PARTY_DLLS:
        missing = sorted(FIRST_PARTY_DLLS - first_party)
        unexpected = sorted(first_party - FIRST_PARTY_DLLS)
        raise ValidationError(f"first-party DLL set differs: missing={missing}, unexpected={unexpected}")
    return file_count, sorted(qualifications, key=lambda item: item["path"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bundle", type=Path)
    arguments = parser.parse_args()
    try:
        count, qualifications = verify_bundle(Path(os.path.abspath(arguments.bundle)))
    except (OSError, ValidationError) as error:
        print(f"App symbol validation failed: {error}", file=sys.stderr)
        return 1
    print(f"Apple simulator symbols/workspace paths verified: firstPartyDLLs={len(FIRST_PARTY_DLLS)} files={count} vendorHomeOnlyFiles={len(qualifications)}")
    if qualifications:
        print("Qualified vendor HOME-only findings require independent SDK provenance review: " + json.dumps(qualifications, sort_keys=True))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
