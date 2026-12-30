#!/usr/bin/env python3
"""Build and launch Debug packages on explicitly selected, supported targets."""

import argparse
import json
import os
from pathlib import Path
import plistlib
import re
import shlex
import subprocess
import sys
import tempfile
import uuid

BUNDLE_ID = "com.kanakkupilla.kanakkupilla.development"
# Exact existing shared-pool runtime policy; the app deployment minimum remains 18.
IOS_SIMULATOR_RUNTIME_ID = "com.apple.CoreSimulator.SimRuntime.iOS-27-2"


def run(command, *, capture=False, input_text=None, output=None):
    if capture and output is not None:
        raise ValueError("Select captured output or a retained stream, not both.")
    print("+ " + shlex.join(map(str, command)), flush=True)
    return subprocess.run(
        list(map(str, command)),
        check=True,
        text=True,
        input=input_text,
        stdout=output if output is not None else subprocess.PIPE if capture else None,
    )


def build_artifact(workspace, framework_root, dotnet, platform):
    """Use this launched phase's evaluated output, never a guessed bin path."""
    android = platform == "Android"
    project = workspace / f"src/Kanakkupilla.Platform.{platform}/Kanakkupilla.Platform.{platform}.csproj"
    tfm = "net10.0-android" if android else "net10.0-ios"
    app_profile = "android-development" if android else "ios"
    profile, field, kind, suffix = (("android", "apk", "file", ".apk") if android
                                    else ("ios", "bundle", "directory", ".app"))
    command = [sys.executable, workspace / "scripts/build/framework-sdk-phase.py", "build",
               "--project", project, "--configuration", "Debug", "--target-framework", tfm,
               "--framework-root", framework_root, "--dotnet", dotnet,
               "--artifact-profile", app_profile]
    required = ["Configuration=Debug", f"TargetFramework={tfm}",
                f"InnvtSdkBuildArtifactProject={project}",
                f"KanakkupillaSdkBuildArtifactProfile={app_profile}"]
    if not android:
        command.extend(("--runtime-identifier", "iossimulator-arm64"))
        required.append("RuntimeIdentifier=iossimulator-arm64")
    directory = workspace / "artifacts/packages/selected-device-launches"
    directory.mkdir(parents=True, exist_ok=True)
    fd, name = tempfile.mkstemp(prefix=platform.lower() + "-", suffix=".sdk-receipt.json", dir=directory)
    receipt = Path(name)
    print(f"Selected launcher phase receipt: {receipt}", file=sys.stderr)
    # Keep success or failure output from this exact process. A successful exit
    # without its own valid capture still fails in the canonical reader below.
    with os.fdopen(fd, "w", encoding="utf-8") as stream:
        run(command, output=stream)
        stream.flush()
        os.fsync(stream.fileno())
    reader = [sys.executable, framework_root / "scripts/sdk-build-output.py",
              "--consumer-root", workspace, "--consumer-name", "Kanakkupilla",
              "--expect", f"{field}:{kind}:{suffix}"]
    for value in required:
        reader.extend(("--require-property", value))
    reader.extend((receipt, profile, field))
    lines = run(reader, capture=True).stdout.splitlines()
    if len(lines) != 1 or not lines[0] or "\x00" in lines[0]:
        raise ValueError("The canonical artifact reader did not return one actual artifact path.")
    artifact = Path(lines[0])
    if (not artifact.is_absolute() or artifact.suffix != suffix
            or not artifact.resolve(strict=True).is_relative_to(workspace)
            or not (artifact.is_file() if android else artifact.is_dir())):
        raise ValueError("The canonical artifact reader returned an unavailable or invalid consumer artifact.")
    return artifact


def selected_android(adb, serials):
    connected = {}
    for line in run([adb, "devices"], capture=True).stdout.splitlines()[1:]:
        fields = line.split()
        if len(fields) >= 2:
            connected[fields[0]] = fields[1]
    result = []
    for serial in dict.fromkeys(serials):
        if connected.get(serial) != "device":
            raise ValueError(f"Android target is unavailable or unauthorized: {serial}")
        api = run([adb, "-s", serial, "shell", "getprop", "ro.build.version.sdk"],
                  capture=True).stdout.strip()
        if not api.isdecimal() or int(api) < 31:
            raise ValueError(f"Android target {serial} requires API 31 or later; found {api!r}.")
        result.append(serial)
    return result


def selected_ios(udids):
    data = json.loads(run(["xcrun", "simctl", "list", "devices", "booted", "-j"],
                          capture=True).stdout)
    available = {}
    for runtime, devices in data.get("devices", {}).items():
        if runtime != IOS_SIMULATOR_RUNTIME_ID:
            continue
        for device in devices:
            if device.get("state") == "Booted" and device.get("isAvailable", True):
                available[device["udid"].upper()] = device["udid"]
    result = []
    selected = set()
    for target in dict.fromkeys(udids):
        canonical = str(uuid.UUID(target)).upper()
        if canonical not in available:
            raise ValueError(
                "Select a booted, available iOS 27.2 "
                f"simulator from the existing shared pool: {target}")
        if canonical in selected:
            continue
        selected.add(canonical)
        result.append(available[canonical])
    return result


def selected_aapt2(sdk, explicit=None):
    """Select an existing manifest reader, never install or select preview tools."""
    if explicit is not None:
        tool = explicit.expanduser()
    else:
        candidates = []
        tools = sdk / "build-tools"
        if tools.is_dir():
            for directory in tools.iterdir():
                if re.fullmatch(r"\d+\.\d+\.\d+", directory.name):
                    candidate = directory / ("aapt2.exe" if os.name == "nt" else "aapt2")
                    if candidate.is_file() and os.access(candidate, os.X_OK):
                        candidates.append((tuple(map(int, directory.name.split("."))), candidate))
        if not candidates:
            raise ValueError("An installed stable Android build-tools AAPT2 reader is required; select --aapt2 PATH.")
        tool = max(candidates, key=lambda candidate: candidate[0])[1]
    if not tool.is_file() or not os.access(tool, os.X_OK):
        raise ValueError(f"The selected AAPT2 manifest reader is unavailable: {tool}")
    return tool


def verify_android_development_identity(aapt2, apk):
    # Filenames are not package identity. Read the original compiled manifest
    # before any optional erase or install command reaches a selected target.
    output = run([aapt2, "dump", "badging", apk], capture=True).stdout
    packages = [line for line in output.splitlines() if line.startswith("package:")]
    match = re.match(r"package: name='([^']+)'(?:\s|$)", packages[0]) if len(packages) == 1 else None
    if match is None or match.group(1) != BUNDLE_ID:
        raise ValueError("The APK manifest does not declare the Kanakkupilla Development identity.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace", type=Path,
                        default=Path(__file__).resolve().parents[2])
    parser.add_argument("--android", action="append", default=[], metavar="SERIAL")
    parser.add_argument("--ios", action="append", default=[], metavar="SIMULATOR_UDID")
    parser.add_argument("--aapt2", type=Path, metavar="PATH",
                        help="existing Android AAPT2 manifest reader (default: newest installed stable build-tools)")
    parser.add_argument("--framework-root", type=Path, default=os.environ.get("InnvtFrameworkRoot"),
                        help="explicit admitted Framework checkout (default: InnvtFrameworkRoot)")
    parser.add_argument("--dotnet", type=Path, default=os.environ.get("DOTNET_EXE"),
                        help="selected absolute SDK executable (default: DOTNET_EXE)")
    parser.add_argument("--clean", action="store_true",
                        help="erase Development app data only on the explicitly selected targets")
    args = parser.parse_args()
    if not args.android and not args.ios:
        parser.error("select --android SERIAL and/or --ios SIMULATOR_UDID; targets are never inferred")

    workspace = args.workspace.resolve()
    if not (workspace / "Kanakkupilla.slnx").is_file():
        raise ValueError(f"App workspace not found: {workspace}")
    if args.framework_root is None or not args.framework_root.is_absolute():
        raise ValueError("Supply an explicit absolute InnvtFrameworkRoot or --framework-root.")
    if args.dotnet is None or not args.dotnet.is_absolute():
        raise ValueError("Supply the selected absolute DOTNET_EXE or --dotnet.")
    framework_root = args.framework_root.resolve(strict=True)
    os.chdir(workspace)
    sdk = Path(os.environ.get("ANDROID_HOME")
               or os.environ.get("ANDROID_SDK_ROOT")
               or str(Path.home() / "Library/Android/sdk"))
    adb = sdk / "platform-tools/adb"
    android = selected_android(adb, args.android) if args.android else []
    ios = selected_ios(args.ios) if args.ios else []

    # Complete every build and artifact check before an explicit clean removes data.
    if android:
        aapt2 = selected_aapt2(sdk, args.aapt2)
        apk = build_artifact(workspace, framework_root, args.dotnet, "Android")
        verify_android_development_identity(aapt2, apk)
    if ios:
        ios_app = build_artifact(workspace, framework_root, args.dotnet, "iOS")
        with (ios_app / "Info.plist").open("rb") as stream:
            bundle_id = plistlib.load(stream).get("CFBundleIdentifier")
        if bundle_id != BUNDLE_ID:
            raise ValueError(f"Unexpected iOS bundle identity: {bundle_id!r}")

    if args.clean:
        print("Erasing Kanakkupilla Development app data on selected targets: "
              + ", ".join(android + ios), flush=True)
    for serial in android:
        if args.clean:
            installed = run([adb, "-s", serial, "shell", "pm", "path", BUNDLE_ID],
                            capture=True).stdout.strip()
            if installed:
                run([adb, "-s", serial, "uninstall", BUNDLE_ID])
        run([adb, "-s", serial, "install", "-r", apk])
        run([adb, "-s", serial, "shell", "monkey", "-p", BUNDLE_ID,
             "-c", "android.intent.category.LAUNCHER", "1"])
    for udid in ios:
        if args.clean:
            applications = run(["xcrun", "simctl", "listapps", udid], capture=True).stdout
            installed = json.loads(run(["plutil", "-convert", "json", "-o", "-", "-"],
                                       capture=True, input_text=applications).stdout)
            if BUNDLE_ID in installed:
                run(["xcrun", "simctl", "uninstall", udid, BUNDLE_ID])
        run(["xcrun", "simctl", "install", udid, ios_app])
        run(["xcrun", "simctl", "launch", udid, BUNDLE_ID])


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        print(f"Launch failed: {error}", file=sys.stderr)
        sys.exit(1)
