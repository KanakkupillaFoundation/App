#!/usr/bin/env python3
"""Require the complete reviewed distribution notices in a host artifact."""

import argparse
import hashlib
from pathlib import Path
import stat
import sys
import zipfile


APP_ROOT = Path(__file__).resolve().parents[2]
SOURCE_NOTICE = APP_ROOT / "packaging/licenses/THIRD-PARTY-NOTICES.txt"
NOTICE_PATHS = {
    "macos": "Contents/Resources/dependency-licenses/THIRD-PARTY-NOTICES.txt",
    "ios": "dependency-licenses/THIRD-PARTY-NOTICES.txt",
    "desktop": "dependency-licenses/THIRD-PARTY-NOTICES.txt",
    "android-apk": "assets/dependency-licenses/THIRD-PARTY-NOTICES.txt",
    "android-aab": "base/assets/dependency-licenses/THIRD-PARTY-NOTICES.txt",
}


def read_source_notice():
    if SOURCE_NOTICE.is_symlink():
        raise ValueError("The source distribution notice must be a regular file.")
    content = SOURCE_NOTICE.read_bytes()
    if not content.strip():
        raise ValueError("The source distribution notice is empty.")
    return content


def read_directory_notice(artifact, relative_path):
    if not artifact.is_dir():
        raise ValueError("The host artifact must be a directory.")
    notice = artifact
    for component in relative_path.split("/"):
        notice = notice / component
        if notice.is_symlink():
            raise ValueError("The packaged distribution notice must not use symlinks.")
    return notice.read_bytes()


def read_archive_notice(artifact, entry_name, expected_size):
    with zipfile.ZipFile(artifact) as archive:
        entries = [
            entry
            for entry in archive.infolist()
            if entry.filename.casefold() == entry_name.casefold()
        ]
        if len(entries) != 1 or entries[0].filename != entry_name:
            raise ValueError("The archive must contain exactly one canonical notice entry.")
        entry = entries[0]
        if stat.S_ISLNK(entry.external_attr >> 16):
            raise ValueError("The packaged distribution notice must not be a symlink.")
        if entry.file_size != expected_size:
            raise ValueError("The packaged distribution notice has a different byte length.")
        return archive.read(entry)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--layout", required=True, choices=NOTICE_PATHS)
    parser.add_argument("artifact", type=Path)
    arguments = parser.parse_args()
    try:
        expected = read_source_notice()
        relative_path = NOTICE_PATHS[arguments.layout]
        if arguments.layout.startswith("android-"):
            actual = read_archive_notice(arguments.artifact, relative_path, len(expected))
        else:
            actual = read_directory_notice(arguments.artifact, relative_path)
        if not actual.strip() or actual != expected:
            raise ValueError("The packaged distribution notice differs from reviewed source.")
    except (OSError, ValueError, RuntimeError, zipfile.BadZipFile) as error:
        print(f"Distribution notice validation failed: {error}", file=sys.stderr)
        return 1
    print(
        f"Distribution notices verified: layout={arguments.layout} "
        f"bytes={len(actual)} SHA256={hashlib.sha256(actual).hexdigest()}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
