#!/usr/bin/env python3
"""Non-destructive Wave 43 iOS simulator host smoke verification for Coordinator execution."""

from __future__ import annotations

import argparse
import json
from pathlib import Path
import subprocess
import sys
import time


RELEASE_BUNDLE = "com.kanakkupilla.kanakkupilla"
DEBUG_BUNDLE = "com.kanakkupilla.kanakkupilla.development"


def run(cmd: list[str], *, check: bool = True) -> subprocess.CompletedProcess[str]:
    print("+", " ".join(cmd), flush=True)
    return subprocess.run(cmd, check=check, text=True, capture_output=True)


def simctl(*args: str, check: bool = True) -> subprocess.CompletedProcess[str]:
    return run(["xcrun", "simctl", *args], check=check)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--udid", required=True)
    parser.add_argument("--release-app", required=True, type=Path)
    parser.add_argument("--debug-app", required=True, type=Path)
    parser.add_argument("--out-dir", required=True, type=Path)
    args = parser.parse_args()

    out_dir: Path = args.out_dir
    out_dir.mkdir(parents=True, exist_ok=True)

    booted = json.loads(simctl("list", "devices", "booted", "-j").stdout)
    udids = {d["udid"].upper() for devs in booted.get("devices", {}).values() for d in devs}
    if args.udid.upper() not in udids:
        simctl("boot", args.udid)
        simctl("bootstatus", args.udid, "-b")

    # Non-destructive Debug + Release coexistence check (`G064.02.07.02`)
    simctl("install", args.udid, str(args.debug_app))
    dbg = simctl("launch", "--terminate-running-process", args.udid, DEBUG_BUNDLE)
    print("IOS_DEBUG_LAUNCH:", dbg.stdout.strip(), flush=True)
    time.sleep(5)
    simctl("terminate", args.udid, DEBUG_BUNDLE, check=False)

    # Grant notifications on simulator if supported, then install & launch Release
    simctl("privacy", args.udid, "grant", "notifications", RELEASE_BUNDLE, check=False)
    simctl("install", args.udid, str(args.release_app))
    rel = simctl("launch", "--terminate-running-process", args.udid, RELEASE_BUNDLE)
    print("IOS_RELEASE_LAUNCH:", rel.stdout.strip(), flush=True)
    time.sleep(6)

    dbg_container = simctl("get_app_container", args.udid, DEBUG_BUNDLE, "data").stdout.strip()
    rel_container = simctl("get_app_container", args.udid, RELEASE_BUNDLE, "data").stdout.strip()
    print(f"IOS_CONTAINERS_DISTINCT={dbg_container != rel_container}", flush=True)
    print(f"IOS_DEBUG_DATA={dbg_container}", flush=True)
    print(f"IOS_RELEASE_DATA={rel_container}", flush=True)

    shot = out_dir / "kanakkupilla-wave43-ios-launch.png"
    simctl("io", args.udid, "screenshot", str(shot))
    print(f"IOS_PNG_SAVED={shot} ({shot.stat().st_size} B)", flush=True)

    # Recent UNUserNotificationCenter / startup logs
    logs = simctl(
        "spawn", args.udid, "log", "show", "--style", "compact", "--last", "2m",
        "--predicate", f"composedMessage CONTAINS[c] '{RELEASE_BUNDLE}' OR composedMessage CONTAINS[c] 'Kanakkupilla'",
        check=False,
    ).stdout
    print("\n".join(logs.splitlines()[-30:]), flush=True)
    simctl("terminate", args.udid, RELEASE_BUNDLE, check=False)
    return 0


if __name__ == "__main__":
    sys.exit(main())
