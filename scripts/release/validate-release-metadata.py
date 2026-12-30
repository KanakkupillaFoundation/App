#!/usr/bin/env python3
"""Validate shared App version, package identity, support, and changelog metadata."""

from __future__ import annotations

import argparse
from dataclasses import dataclass
from datetime import date
from pathlib import Path
import plistlib
import re
import sys
import xml.etree.ElementTree as ET


APPLE_IDENTIFIER = "com.kanakkupilla.kanakkupilla"
WINDOWS_IDENTITY = "Kanakkupilla.Kanakkupilla"
VERSION_PATTERN = re.compile(r"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$")


@dataclass(frozen=True)
class VersionMetadata:
    display_version: str
    build_version: int


def read_xml(path: Path) -> ET.Element:
    return ET.parse(path).getroot()


def find_local(root: ET.Element, name: str) -> ET.Element | None:
    return next((element for element in root.iter() if element.tag.split("}")[-1] == name), None)


def read_version(root: Path) -> VersionMetadata:
    props = read_xml(root / "Directory.Build.props")
    display = find_local(props, "AppDisplayVersion")
    build = find_local(props, "AppVersionCode")
    if display is None or not display.text:
        raise ValueError("AppDisplayVersion is missing")
    if build is None or not build.text:
        raise ValueError("AppVersionCode is missing")
    if VERSION_PATTERN.fullmatch(display.text) is None:
        raise ValueError("AppDisplayVersion must contain three numeric SemVer components")
    components = [int(component) for component in display.text.split(".")]
    if any(component > 65535 for component in components):
        raise ValueError("AppDisplayVersion components must fit the MSIX 0-65535 range")
    try:
        build_version = int(build.text)
    except ValueError as error:
        raise ValueError("AppVersionCode must be an integer") from error
    if not 1 <= build_version <= 2_100_000_000:
        raise ValueError("AppVersionCode must fit the Google Play version-code range")
    return VersionMetadata(display.text, build_version)


def changelog_errors(changelog: str, version: VersionMetadata, require_release: bool) -> list[str]:
    errors: list[str] = []
    marker = (
        f"Current development version: `{version.display_version}` "
        f"(build `{version.build_version}`)."
    )
    if marker not in changelog:
        errors.append("CHANGELOG.md development version/build marker does not match shared metadata")
    if "## [Unreleased]" not in changelog:
        errors.append("CHANGELOG.md must contain an [Unreleased] section")
    if require_release:
        release_heading = re.compile(
            rf"^## \[{re.escape(version.display_version)}\] - (?P<date>\d{{4}}-\d{{2}}-\d{{2}})$",
            re.MULTILINE,
        )
        match = release_heading.search(changelog)
        if match is None:
            errors.append(
                f"release requires a dated CHANGELOG.md section for {version.display_version}"
            )
        else:
            try:
                date.fromisoformat(match.group("date"))
            except ValueError:
                errors.append("release changelog date is not a valid calendar date")
    return errors


def require_text(errors: list[str], source: str, expected: str, label: str) -> None:
    if expected not in source:
        errors.append(f"{label} must contain {expected!r}")


def validate_repository(root: Path, require_release: bool = False) -> list[str]:
    errors: list[str] = []
    try:
        version = read_version(root)
    except (OSError, ET.ParseError, ValueError) as error:
        return [str(error)]

    changelog = (root / "CHANGELOG.md").read_text(encoding="utf-8")
    errors.extend(changelog_errors(changelog, version, require_release))

    android_project = (root / "src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj").read_text(encoding="utf-8")
    ios_project = (root / "src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj").read_text(encoding="utf-8")
    desktop_project = (root / "src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj").read_text(encoding="utf-8")
    require_text(errors, android_project, f"<ApplicationId>{APPLE_IDENTIFIER}</ApplicationId>", "Android project")
    require_text(errors, android_project, "<ApplicationVersion>$(AppVersionCode)</ApplicationVersion>", "Android project")
    require_text(errors, android_project, "<ApplicationDisplayVersion>$(AppDisplayVersion)</ApplicationDisplayVersion>", "Android project")
    require_text(errors, ios_project, "<ApplicationVersion>$(AppVersionCode)</ApplicationVersion>", "iOS project")
    require_text(errors, ios_project, "<ApplicationDisplayVersion>$(AppDisplayVersion)</ApplicationDisplayVersion>", "iOS project")
    require_text(errors, desktop_project, "<Version>$(AppDisplayVersion)</Version>", "Desktop project")

    with (root / "src/Kanakkupilla.Platform.iOS/Info.plist").open("rb") as source:
        ios_plist = plistlib.load(source)
    if ios_plist.get("CFBundleIdentifier") != APPLE_IDENTIFIER:
        errors.append("iOS bundle identifier does not match the canonical Apple/Android identifier")
    if ios_plist.get("MinimumOSVersion") != "18.0":
        errors.append("iOS minimum OS must be 18.0")
    if set(ios_plist.get("UIDeviceFamily", [])) != {1, 2}:
        errors.append("iOS host must declare both iPhone and iPad device families")

    with (root / "packaging/macos/Info.plist").open("rb") as source:
        macos_plist = plistlib.load(source)
    expected_macos = {
        "CFBundleIdentifier": APPLE_IDENTIFIER,
        "CFBundleShortVersionString": "0.0.0",
        "CFBundleVersion": "0",
        "LSMinimumSystemVersion": "14.0",
    }
    for key, expected in expected_macos.items():
        if macos_plist.get(key) != expected:
            errors.append(f"macOS template {key} must be {expected!r}")

    windows = read_xml(root / "packaging/windows/Package.appxmanifest")
    identity = find_local(windows, "Identity")
    target = find_local(windows, "TargetDeviceFamily")
    if identity is None:
        errors.append("Windows package identity is missing")
    else:
        if identity.get("Name") != WINDOWS_IDENTITY:
            errors.append("Windows package identity name is inconsistent")
        if identity.get("Version") != "0.0.0.0":
            errors.append("Windows package template version must remain 0.0.0.0")
    if target is None or target.get("MinVersion") != "10.0.19045.0":
        errors.append("Windows minimum OS must be Windows 10 22H2 build 19045")

    macos_builder = (root / "scripts/release/desktop/build-macos-app.sh").read_text(encoding="utf-8")
    windows_builder = (root / "scripts/release/desktop/build-msix.ps1").read_text(encoding="utf-8")
    require_text(errors, macos_builder, "read_build_property AppDisplayVersion", "macOS builder")
    require_text(errors, macos_builder, "read_build_property AppVersionCode", "macOS builder")
    require_text(errors, windows_builder, "$packageVersion = \"$displayVersion.0\"", "Windows builder")

    support = (root / "docs/platforms/support-matrix.md").read_text(encoding="utf-8")
    for baseline in (
        "Android 12 / API 31",
        "iOS 18",
        "iPadOS 18",
        "Windows 10 22H2",
        "macOS 14 Sonoma",
    ):
        require_text(errors, support, baseline, "support matrix")
    return errors


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument(
        "--release",
        action="store_true",
        help="Require a dated changelog section for the shared display version.",
    )
    args = parser.parse_args()

    errors = validate_repository(args.root.resolve(), args.release)
    if errors:
        for error in errors:
            print(f"ERROR: {error}", file=sys.stderr)
        return 1
    version = read_version(args.root.resolve())
    mode = "release" if args.release else "development"
    print(
        f"Release metadata passed: mode={mode} "
        f"version={version.display_version} build={version.build_version}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
