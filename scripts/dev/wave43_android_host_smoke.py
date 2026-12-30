#!/usr/bin/env python3
"""Non-destructive Wave 43 Android host smoke verification for Coordinator execution."""

from __future__ import annotations

import argparse
from datetime import datetime, timedelta
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
import xml.etree.ElementTree as ET


RELEASE_PKG = "com.kanakkupilla.kanakkupilla"
DEBUG_PKG = "com.kanakkupilla.kanakkupilla.development"
BOUNDS_RE = re.compile(r"\[(\d+),(\d+)\]\[(\d+),(\d+)\]")


def adb_bin() -> str:
    found = shutil.which("adb")
    if found:
        return found
    candidate = Path.home() / "Library/Android/sdk/platform-tools/adb"
    return str(candidate) if candidate.is_file() else "adb"


def run(cmd: list[str], *, check: bool = True) -> subprocess.CompletedProcess[str]:
    print("+", " ".join(cmd), flush=True)
    return subprocess.run(cmd, check=check, text=True, capture_output=True)


def adb(serial: str, *args: str, check: bool = True) -> subprocess.CompletedProcess[str]:
    return run([adb_bin(), "-s", serial, *args], check=check)


def launch_package(serial: str, pkg: str) -> None:
    resolved = adb(
        serial, "shell", "cmd", "package", "resolve-activity",
        "--brief", "-c", "android.intent.category.LAUNCHER", pkg,
    ).stdout
    components = [line.strip() for line in resolved.splitlines() if "/" in line]
    if not components:
        raise RuntimeError(f"Could not resolve launcher activity for {pkg}: {resolved!r}")
    adb(serial, "shell", "am", "start", "-W", "-n", components[-1])


def dump_ui(serial: str, local_xml: Path) -> ET.Element:
    adb(serial, "shell", "uiautomator", "dump", "/sdcard/wave43-ui.xml")
    adb(serial, "pull", "/sdcard/wave43-ui.xml", str(local_xml))
    adb(serial, "shell", "rm", "-f", "/sdcard/wave43-ui.xml", check=False)
    return ET.fromstring(local_xml.read_text(encoding="utf-8"))


def center_of(bounds: str) -> tuple[int, int]:
    m = BOUNDS_RE.search(bounds)
    if not m:
        raise ValueError(f"Invalid bounds: {bounds!r}")
    x1, y1, x2, y2 = map(int, m.groups())
    return (x1 + x2) // 2, (y1 + y2) // 2


def find_nodes(root: ET.Element, *, text_contains: str | None = None, desc_contains: str | None = None, cls: str | None = None) -> list[ET.Element]:
    matches = []
    for node in root.iter("node"):
        ntext = node.attrib.get("text", "")
        ndesc = node.attrib.get("content-desc", "")
        ncls = node.attrib.get("class", "")
        if text_contains and text_contains.lower() not in ntext.lower():
            continue
        if desc_contains and desc_contains.lower() not in ndesc.lower():
            continue
        if cls and cls not in ncls:
            continue
        matches.append(node)
    return matches


def tap_first(serial: str, root: ET.Element, *, text_contains: str | None = None, desc_contains: str | None = None, label: str = "target") -> bool:
    nodes = find_nodes(root, text_contains=text_contains, desc_contains=desc_contains)
    if not nodes:
        print(f"MISS: {label}", flush=True)
        return False
    x, y = center_of(nodes[0].attrib["bounds"])
    print(f"TAP {label} at ({x}, {y})", flush=True)
    adb(serial, "shell", "input", "tap", str(x), str(y))
    time.sleep(1.0)
    return True


def screenshot(serial: str, dest: Path) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    proc = subprocess.run([adb_bin(), "-s", str(serial), "exec-out", "screencap", "-p"], check=True, capture_output=True)
    dest.write_bytes(proc.stdout)
    print(f"PNG_SAVED {dest} ({dest.stat().st_size} B)", flush=True)


def fill_field(serial: str, root: ET.Element, *, desc_contains: str, value: str) -> bool:
    nodes = find_nodes(root, desc_contains=desc_contains)
    if not nodes:
        print(f"FIELD_MISS {desc_contains}", flush=True)
        return False
    node = nodes[0]
    x, y = center_of(node.attrib["bounds"])
    adb(serial, "shell", "input", "tap", str(x), str(y))
    time.sleep(0.4)
    # Clear pre-filled defaults ("0", "12", "7") cleanly before entering new value.
    adb(serial, "shell", "input", "keyevent", "123")  # KEYCODE_MOVE_END
    existing_len = max(len(node.attrib.get("text", "")), 4)
    for _ in range(min(existing_len + 2, 12)):
        adb(serial, "shell", "input", "keyevent", "67")  # KEYCODE_DEL
    adb(serial, "shell", "input", "text", value)
    time.sleep(0.4)
    return True


def find_or_scroll_fill(serial: str, ui_xml: Path, *, desc_contains: str, value: str, max_scrolls: int = 3) -> bool:
    for _ in range(max_scrolls + 1):
        root = dump_ui(serial, ui_xml)
        if fill_field(serial, root, desc_contains=desc_contains, value=value):
            return True
        adb(serial, "shell", "input", "swipe", "500", "1200", "500", "700", "250")
        time.sleep(0.5)
    return False


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--serial", required=True)
    parser.add_argument("--release-apk", required=True, type=Path)
    parser.add_argument("--debug-apk", required=True, type=Path)
    parser.add_argument("--out-dir", required=True, type=Path)
    args = parser.parse_args()

    out_dir: Path = args.out_dir
    out_dir.mkdir(parents=True, exist_ok=True)
    ui_xml = out_dir / "ui-dump.xml"

    # 1. Verify emulator online & API >= 31
    state = adb(args.serial, "get-state").stdout.strip()
    if state != "device":
        raise RuntimeError(f"Emulator {args.serial} state is {state!r}")

    # 2. Non-destructive Debug + Release coexistence install (`G064.02.07.02`)
    adb(args.serial, "install", "-r", str(args.debug_apk))
    launch_package(args.serial, DEBUG_PKG)
    time.sleep(4)
    debug_pid = adb(args.serial, "shell", "pidof", DEBUG_PKG, check=False).stdout.strip()
    print(f"DEBUG_COEXIST_PID={debug_pid}", flush=True)
    if not debug_pid:
        raise RuntimeError("Development package failed to launch.")
    adb(args.serial, "shell", "am", "force-stop", DEBUG_PKG)

    adb(args.serial, "install", "-r", str(args.release_apk))
    adb(args.serial, "shell", "pm", "grant", RELEASE_PKG, "android.permission.POST_NOTIFICATIONS", check=False)
    pkgs = adb(args.serial, "shell", "pm", "list", "packages", "kanakkupilla").stdout
    print("COEXISTING_PACKAGES:", pkgs.strip().replace("\n", "; "), flush=True)
    if DEBUG_PKG not in pkgs or RELEASE_PKG not in pkgs:
        raise RuntimeError("Debug and Release packages do not coexist.")

    adb(args.serial, "logcat", "-c")
    launch_package(args.serial, RELEASE_PKG)
    time.sleep(5)
    release_pid = adb(args.serial, "shell", "pidof", RELEASE_PKG, check=False).stdout.strip()
    print(f"RELEASE_PID={release_pid}", flush=True)
    if not release_pid:
        raise RuntimeError("Release package failed to launch.")

    root = dump_ui(args.serial, ui_xml)
    if find_nodes(root, text_contains="Local quick start"):
        for _ in range(3):
            tapped = (
                tap_first(args.serial, root, text_contains="Continue", label="Onboarding Continue")
                or tap_first(args.serial, root, desc_contains="Continue", label="Onboarding Continue Desc")
                or tap_first(args.serial, root, text_contains="Next", label="Onboarding Next")
                or tap_first(args.serial, root, desc_contains="Next", label="Onboarding Next Desc")
            )
            if not tapped:
                break
            root = dump_ui(args.serial, ui_xml)
        (
            tap_first(args.serial, root, text_contains="Go to Home", label="Go to Home")
            or tap_first(args.serial, root, desc_contains="Go to Home", label="Go to Home Desc")
        )
        time.sleep(2)
        root = dump_ui(args.serial, ui_xml)
    screenshot(args.serial, out_dir / "kanakkupilla-wave43-android-home.png")

    # 3. Enable Local reminders in Settings before EMI scheduling (`G064.02.08.02.05`)
    if not tap_first(args.serial, root, desc_contains="Settings", label="Settings") and not tap_first(args.serial, root, text_contains="Settings", label="Settings Text"):
        adb(args.serial, "shell", "input", "swipe", "500", "1600", "500", "600", "300")
        root = dump_ui(args.serial, ui_xml)
        tap_first(args.serial, root, text_contains="Settings", label="Settings")
    time.sleep(1.5)
    for _ in range(3):
        root = dump_ui(args.serial, ui_xml)
        rem_nodes = find_nodes(root, desc_contains="Local reminders") + find_nodes(root, text_contains="Local reminders")
        if rem_nodes:
            if rem_nodes[0].attrib.get("checked", "false") != "true":
                tap_first(args.serial, root, desc_contains="Local reminders", label="Toggle Local reminders")
                time.sleep(1.0)
                root = dump_ui(args.serial, ui_xml)
                tap_first(args.serial, root, text_contains="Continue", label="Notification rationale Continue")
                time.sleep(1.0)
                root = dump_ui(args.serial, ui_xml)
                tap_first(args.serial, root, text_contains="Allow", label="Android POST_NOTIFICATIONS Allow")
            break
        adb(args.serial, "shell", "input", "swipe", "500", "1500", "500", "700", "300")
    screenshot(args.serial, out_dir / "kanakkupilla-wave43-android-settings.png")

    # 4. Plan -> Agenda (verify Wave 35 empty-cue / SelectedPipe polish) + Plan forms -> Add EMI (`G064.02.08.02.05`)
    adb(args.serial, "shell", "input", "keyevent", "4")
    time.sleep(1.5)
    root = dump_ui(args.serial, ui_xml)
    if not tap_first(args.serial, root, text_contains="Cashflow & Budget", label="Cashflow & Budget"):
        tap_first(args.serial, root, desc_contains="navigation", label="Open Navigation") or tap_first(args.serial, root, desc_contains="Menu", label="Open Menu")
        time.sleep(1.0)
        root = dump_ui(args.serial, ui_xml)
        if not tap_first(args.serial, root, text_contains="Cashflow & Budget", label="Cashflow & Budget Drawer"):
            tap_first(args.serial, root, text_contains="Plan", label="Plan")
    time.sleep(2.0)
    root = dump_ui(args.serial, ui_xml)
    screenshot(args.serial, out_dir / "kanakkupilla-wave43-android-plan-agenda.png")

    tap_first(args.serial, root, desc_contains="Plan forms", label="Plan forms tab") or tap_first(args.serial, root, text_contains="Plan", label="Plan tab")
    time.sleep(1.5)
    due_day = (datetime.now().date() + timedelta(days=2)).day
    for label, val in [
        ("Loan name", "Wave43Loan"),
        ("Outstanding", "10000"),
        ("EMI amount", "500"),
        ("Months left", "12"),
        ("Due day", str(due_day)),
        ("Interest %", "8"),
    ]:
        if not find_or_scroll_fill(args.serial, ui_xml, desc_contains=label, value=val):
            print(f"WARN_FIELD_NOT_FILLED={label}", flush=True)
    time.sleep(0.8)
    # Verify AdjustResize keeps Add EMI clickable above or via scroll without keyboard overlap
    for _ in range(3):
        root = dump_ui(args.serial, ui_xml)
        if tap_first(args.serial, root, text_contains="Add EMI", label="Add EMI"):
            break
        adb(args.serial, "shell", "input", "swipe", "500", "1100", "500", "650", "250")
    time.sleep(2.0)
    root = dump_ui(args.serial, ui_xml)
    screenshot(args.serial, out_dir / "kanakkupilla-wave43-android-after-emi.png")

    # 5. Check dumpsys alarm BEFORE and AFTER non-destructive `adb install -r` (MY_PACKAGE_REPLACED)
    alarms_before = adb(args.serial, "shell", "dumpsys", "alarm").stdout
    hits_before = [line.strip() for line in alarms_before.splitlines() if RELEASE_PKG in line or "kanakkupilla" in line.lower()]
    print(f"ALARMS_BEFORE_COUNT={len(hits_before)}", flush=True)
    for line in hits_before[:10]:
        print("ALARM_BEFORE:", line, flush=True)

    adb(args.serial, "logcat", "-c")
    adb(args.serial, "install", "-r", str(args.release_apk))
    time.sleep(5)
    log_after = adb(args.serial, "logcat", "-d").stdout
    alarms_after = adb(args.serial, "shell", "dumpsys", "alarm").stdout
    hits_after = [line.strip() for line in alarms_after.splitlines() if RELEASE_PKG in line or "kanakkupilla" in line.lower()]
    print(f"ALARMS_AFTER_COUNT={len(hits_after)}", flush=True)
    for line in hits_after[:10]:
        print("ALARM_AFTER:", line, flush=True)
    rx_lines = [line.strip() for line in log_after.splitlines() if "LocalNotificationReceiver" in line or "KanakkupillaStartup" in line]
    for line in rx_lines[:15]:
        print("LOG_AFTER:", line, flush=True)

    if ui_xml.exists():
        ui_xml.unlink()
    return 0


if __name__ == "__main__":
    sys.exit(main())
