#!/usr/bin/env python3
"""Non-destructive Wave 44 Android host smoke: fixed Welcome QA, Onboarding, Reminders, EMI & AlarmManager."""

from __future__ import annotations

import argparse
from datetime import datetime, timedelta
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
    adb(serial, "shell", "uiautomator", "dump", "/sdcard/wave44-ui.xml")
    adb(serial, "pull", "/sdcard/wave44-ui.xml", str(local_xml))
    adb(serial, "shell", "rm", "-f", "/sdcard/wave44-ui.xml", check=False)
    return ET.fromstring(local_xml.read_text(encoding="utf-8"))


def bounds_rect(bounds: str) -> tuple[int, int, int, int]:
    m = BOUNDS_RE.search(bounds)
    if not m:
        raise ValueError(f"Invalid bounds: {bounds!r}")
    x1, y1, x2, y2 = map(int, m.groups())
    return x1, y1, x2, y2


def center_of(bounds: str) -> tuple[int, int]:
    x1, y1, x2, y2 = bounds_rect(bounds)
    return (x1 + x2) // 2, (y1 + y2) // 2


def _is_interactive(node: ET.Element) -> bool:
    cls = node.attrib.get("class", "")
    return (
        node.attrib.get("clickable") == "true"
        or node.attrib.get("checkable") == "true"
        or node.attrib.get("focusable") == "true"
        or cls in ("Button", "RadioButton", "ToggleSwitch", "TextBox", "SecureTextBox", "TabItem", "EditText")
    )


def find_nodes(
    root: ET.Element,
    *,
    text_exact: str | None = None,
    desc_exact: str | None = None,
    text_contains: str | None = None,
    desc_contains: str | None = None,
    match_any_exact: str | None = None,
    match_any_contains: str | None = None,
    classes: tuple[str, ...] | None = None,
    prefer_interactive: bool = True,
) -> list[ET.Element]:
    matches = []
    for node in root.iter("node"):
        ntext = node.attrib.get("text", "")
        ndesc = node.attrib.get("content-desc", "")
        if classes is not None and node.attrib.get("class", "") not in classes:
            continue
        if text_exact is not None and ntext.strip() != text_exact:
            continue
        if desc_exact is not None and ndesc.strip() != desc_exact:
            continue
        if text_contains and text_contains.lower() not in ntext.lower():
            continue
        if desc_contains and desc_contains.lower() not in ndesc.lower():
            continue
        if match_any_exact is not None and ntext.strip() != match_any_exact and ndesc.strip() != match_any_exact:
            continue
        if match_any_contains and (
            match_any_contains.lower() not in ntext.lower()
            and match_any_contains.lower() not in ndesc.lower()
        ):
            continue
        matches.append(node)
    if prefer_interactive:
        matches.sort(key=lambda n: 0 if _is_interactive(n) else 1)
    return matches


def tap_first(
    serial: str,
    root: ET.Element,
    *,
    text_exact: str | None = None,
    desc_exact: str | None = None,
    text_contains: str | None = None,
    desc_contains: str | None = None,
    match_any_exact: str | None = None,
    match_any_contains: str | None = None,
    classes: tuple[str, ...] | None = None,
    label: str = "target",
) -> bool:
    nodes = find_nodes(
        root,
        text_exact=text_exact,
        desc_exact=desc_exact,
        text_contains=text_contains,
        desc_contains=desc_contains,
        match_any_exact=match_any_exact,
        match_any_contains=match_any_contains,
        classes=classes,
    )
    if not nodes:
        print(f"MISS: {label}", flush=True)
        return False
    x, y = center_of(nodes[0].attrib["bounds"])
    print(f"TAP {label} (class={nodes[0].attrib.get('class', '')}) at ({x}, {y})", flush=True)
    adb(serial, "shell", "input", "tap", str(x), str(y))
    time.sleep(1.0)
    return True


def tap_spatial_dock_item(serial: str, root: ET.Element, index: int, *, label: str) -> bool:
    candidates: list[tuple[int, int, ET.Element]] = []
    for node in root.iter("node"):
        if node.attrib.get("class") != "Button" or node.attrib.get("clickable") != "true":
            continue
        cx, cy = center_of(node.attrib["bounds"])
        if cy >= 1700:
            candidates.append((cx, cy, node))
    rows: list[list[tuple[int, int, ET.Element]]] = []
    for item in candidates:
        placed = False
        for row in rows:
            if abs(item[1] - row[0][1]) <= 50:
                row.append(item)
                placed = True
                break
        if not placed:
            rows.append([item])
    dock_rows = [sorted(r, key=lambda t: t[0]) for r in rows if len(r) >= 4]
    if not dock_rows:
        dock_rows = [sorted(r, key=lambda t: t[0]) for r in rows if len(r) >= 3]
    if not dock_rows:
        print(f"MISS: {label} (no bottom dock button row found)", flush=True)
        return False
    dock_rows.sort(key=lambda r: (len(r), r[0][1]), reverse=True)
    row = dock_rows[0]
    if index >= len(row):
        print(f"MISS: {label} (index={index} out of range {len(row)})", flush=True)
        return False
    x, y, _ = row[index]
    print(f"TAP {label} dock[{index}] at ({x}, {y})", flush=True)
    adb(serial, "shell", "input", "tap", str(x), str(y))
    time.sleep(1.5)
    return True


def screenshot(serial: str, dest: Path) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    proc = subprocess.run([adb_bin(), "-s", str(serial), "exec-out", "screencap", "-p"], check=True, capture_output=True)
    dest.write_bytes(proc.stdout)
    print(f"PNG_SAVED {dest} ({dest.stat().st_size} B)", flush=True)


def _find_input_below_label(root: ET.Element, label_text: str) -> ET.Element | None:
    label_nodes = [
        n
        for n in find_nodes(root, match_any_contains=label_text, prefer_interactive=False)
        if n.attrib.get("class") not in ("TextBox", "SecureTextBox", "EditText")
    ]
    input_nodes = find_nodes(root, classes=("TextBox", "SecureTextBox", "EditText"), prefer_interactive=False)
    candidates: list[tuple[int, ET.Element]] = []
    for lbl in label_nodes:
        lx1, ly1, lx2, ly2 = bounds_rect(lbl.attrib["bounds"])
        for box in input_nodes:
            bx1, by1, bx2, by2 = bounds_rect(box.attrib["bounds"])
            overlap_x = min(lx2, bx2) - max(lx1, bx1)
            gap_y = by1 - ly2
            if overlap_x > 20 and -8 <= gap_y <= 100:
                candidates.append((max(gap_y, 0), box))
    if not candidates:
        return None
    candidates.sort(key=lambda pair: pair[0])
    return candidates[0][1]


def is_ime_shown(serial: str) -> bool:
    ime = adb(serial, "shell", "dumpsys", "input_method", check=False).stdout
    return "mInputShown=true" in ime


def dismiss_ime(serial: str) -> None:
    if not is_ime_shown(serial):
        return
    adb(serial, "shell", "input", "keyevent", "4", check=False)
    time.sleep(0.4)


def fill_field(serial: str, root: ET.Element, *, desc_contains: str, value: str) -> bool:
    # Match TextBox by name/text first, then fall back to the TextBox sitting directly beneath its TextBlock label.
    nodes = find_nodes(root, classes=("TextBox", "SecureTextBox", "EditText"), match_any_contains=desc_contains)
    node: ET.Element | None = nodes[0] if nodes else _find_input_below_label(root, desc_contains)
    if node is None:
        fallback = [
            n
            for n in find_nodes(root, match_any_contains=desc_contains)
            if n.attrib.get("focusable") == "true" or n.attrib.get("clickable") == "true"
        ]
        node = fallback[0] if fallback else None
    if node is None:
        print(f"FIELD_MISS {desc_contains}", flush=True)
        return False
    x, y = center_of(node.attrib["bounds"])
    print(f"FILL {desc_contains} -> {value!r} at ({x}, {y})", flush=True)
    adb(serial, "shell", "input", "tap", str(x), str(y))
    time.sleep(0.4)
    adb(serial, "shell", "input", "keyevent", "123")  # KEYCODE_MOVE_END
    existing_len = max(len(node.attrib.get("text", "")), 4)
    for _ in range(min(existing_len + 2, 18)):
        adb(serial, "shell", "input", "keyevent", "67")  # KEYCODE_DEL
    adb(serial, "shell", "input", "text", value)
    time.sleep(0.4)
    dismiss_ime(serial)
    return True


def find_or_scroll_fill(serial: str, ui_xml: Path, *, desc_contains: str, value: str, max_scrolls: int = 4) -> bool:
    for _ in range(max_scrolls + 1):
        dismiss_ime(serial)
        root = dump_ui(serial, ui_xml)
        if fill_field(serial, root, desc_contains=desc_contains, value=value):
            return True
        adb(serial, "shell", "input", "swipe", "500", "1300", "500", "700", "250")
        time.sleep(0.5)
    return False


def wait_past_welcome(serial: str, ui_xml: Path, out_dir: Path, timeout_s: int = 45) -> ET.Element:
    deadline = time.monotonic() + timeout_s
    welcome_captured = False
    root = dump_ui(serial, ui_xml)
    while time.monotonic() < deadline:
        is_welcome = bool(
            find_nodes(root, text_contains="PRIVATE PERSONAL ACCOUNTANT")
            or find_nodes(root, text_contains="Preparing your local")
        )
        if is_welcome and not welcome_captured:
            screenshot(serial, out_dir / "kanakkupilla-wave44-android-welcome.png")
            welcome_captured = True
        if find_nodes(root, text_contains="Open Dashboard"):
            tap_first(serial, root, text_contains="Open Dashboard", label="Open Dashboard")
            time.sleep(1.5)
            root = dump_ui(serial, ui_xml)
            continue
        if (
            find_nodes(root, text_contains="Local quick start")
            or find_nodes(root, text_contains="Monthly Cashflow")
            or find_nodes(root, desc_exact="Settings")
        ):
            if not welcome_captured:
                screenshot(serial, out_dir / "kanakkupilla-wave44-android-welcome.png")
            return root
        time.sleep(2.0)
        root = dump_ui(serial, ui_xml)
    if not welcome_captured:
        screenshot(serial, out_dir / "kanakkupilla-wave44-android-welcome.png")
    return root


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

    state = adb(args.serial, "get-state").stdout.strip()
    if state != "device":
        raise RuntimeError(f"Emulator {args.serial} state is {state!r}")

    # 1. Debug + Release non-destructive coexistence check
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

    # 2. Launch Release, capture fixed Welcome screen, walk Local quick start -> Home
    adb(args.serial, "logcat", "-c")
    launch_package(args.serial, RELEASE_PKG)
    time.sleep(4)
    root = wait_past_welcome(args.serial, ui_xml, out_dir, timeout_s=45)

    for _ in range(10):
        if not find_nodes(root, text_contains="Local quick start"):
            break
        if find_nodes(root, match_any_exact="Go to Home"):
            tap_first(args.serial, root, match_any_exact="Go to Home", classes=("Button",), label="Go to Home") or tap_first(
                args.serial, root, match_any_exact="Go to Home", label="Go to Home Fallback"
            )
            time.sleep(2.5)
            root = dump_ui(args.serial, ui_xml)
            continue
        start_empty_radios = find_nodes(root, classes=("RadioButton",), match_any_contains="Start with an empty ledger")
        if start_empty_radios and start_empty_radios[0].attrib.get("checked", "false") != "true":
            tap_first(
                args.serial,
                root,
                classes=("RadioButton",),
                match_any_contains="Start with an empty ledger",
                label="Start empty Radio",
            )
            time.sleep(0.8)
            root = dump_ui(args.serial, ui_xml)
        elif find_nodes(root, match_any_contains="Choose how you want to begin") and find_nodes(
            root, match_any_contains="Start empty"
        ):
            tap_first(args.serial, root, match_any_contains="Start empty", label="Start empty Label Fallback")
            time.sleep(0.8)
            root = dump_ui(args.serial, ui_xml)
        tapped = (
            tap_first(args.serial, root, match_any_exact="Continue", classes=("Button",), label="Onboarding Continue")
            or tap_first(args.serial, root, match_any_exact="Continue", label="Onboarding Continue Fallback")
            or tap_first(args.serial, root, match_any_contains="Next", label="Onboarding Next")
        )
        if not tapped:
            adb(args.serial, "shell", "input", "swipe", "500", "1400", "500", "650", "250")
            time.sleep(0.5)
        time.sleep(1.0)
        root = dump_ui(args.serial, ui_xml)

    if find_nodes(root, text_contains="Local quick start"):
        raise RuntimeError("Onboarding Local quick start did not reach Home screen.")
    screenshot(args.serial, out_dir / "kanakkupilla-wave44-android-home.png")

    # 3. Open Settings -> enable Local reminders (`G064.02.08.02.05`)
    if not (
        tap_first(args.serial, root, match_any_exact="Settings", classes=("Button",), label="Settings Header Button")
        or tap_first(args.serial, root, match_any_exact="Settings", label="Settings Text")
        or tap_first(args.serial, root, match_any_contains="Settings", label="Settings Fallback")
    ):
        raise RuntimeError("Could not locate Settings trigger on Home screen.")
    time.sleep(1.5)

    reminders_enabled = False
    for _ in range(6):
        root = dump_ui(args.serial, ui_xml)
        rem_nodes = find_nodes(root, classes=("ToggleSwitch",), match_any_contains="Local reminders")
        if not rem_nodes:
            rem_nodes = [
                n
                for n in find_nodes(root, match_any_contains="Local reminders")
                if n.attrib.get("checkable") == "true" or n.attrib.get("clickable") == "true"
            ]
        if rem_nodes:
            if rem_nodes[0].attrib.get("checked", "false") != "true":
                tap_first(
                    args.serial,
                    root,
                    classes=("ToggleSwitch",),
                    match_any_contains="Local reminders",
                    label="Toggle Local reminders",
                ) or tap_first(
                    args.serial,
                    root,
                    match_any_contains="Local reminders",
                    label="Toggle Local reminders Fallback",
                )
                time.sleep(1.0)
                root = dump_ui(args.serial, ui_xml)
                (
                    tap_first(args.serial, root, match_any_contains="Continue to system permission", label="Notification Rationale Continue")
                    or tap_first(args.serial, root, match_any_contains="Continue", classes=("Button",), label="Rationale Continue Fallback")
                )
                time.sleep(1.0)
                root = dump_ui(args.serial, ui_xml)
                tap_first(args.serial, root, match_any_contains="Allow", label="Android POST_NOTIFICATIONS Allow")
                time.sleep(1.0)
            reminders_enabled = True
            break
        adb(args.serial, "shell", "input", "swipe", "500", "1500", "500", "650", "300")
    print(f"REMINDERS_STEP_REACHED={reminders_enabled}", flush=True)
    screenshot(args.serial, out_dir / "kanakkupilla-wave44-android-settings.png")

    # 4. Tap Cashflow & Budget directly on the Spatial Dock (no System Back from Settings) -> Agenda -> Plan -> Add EMI
    root = dump_ui(args.serial, ui_xml)
    if not (
        tap_first(args.serial, root, match_any_contains="Cashflow & Budget", label="Cashflow Dock Label")
        or tap_first(args.serial, root, match_any_contains="Cashflow", label="Cashflow Fallback")
        or tap_spatial_dock_item(args.serial, root, 2, label="Spatial Dock Cashflow")
    ):
        raise RuntimeError("Could not navigate to Cashflow & Budget from Spatial Dock.")
    time.sleep(2.0)
    root = dump_ui(args.serial, ui_xml)
    if not (find_nodes(root, match_any_contains="Plan") or find_nodes(root, match_any_contains="Agenda")):
        if tap_spatial_dock_item(args.serial, root, 0, label="Spatial Dock Overview Fallback"):
            root = dump_ui(args.serial, ui_xml)
            tap_first(args.serial, root, match_any_contains="Monthly Cashflow", label="Home Cashflow Card")
            time.sleep(2.0)
            root = dump_ui(args.serial, ui_xml)
    screenshot(args.serial, out_dir / "kanakkupilla-wave44-android-plan-agenda.png")

    if not (
        tap_first(args.serial, root, match_any_exact="Plan forms and projections", classes=("TabItem",), label="Plan Forms TabItem")
        or tap_first(args.serial, root, match_any_contains="Plan forms", label="Plan Forms Desc")
        or tap_first(args.serial, root, match_any_exact="Plan", classes=("TabItem", "Button"), label="Plan Tab Interactive")
        or tap_first(args.serial, root, match_any_exact="Plan", label="Plan Tab Exact")
    ):
        raise RuntimeError("Could not select Plan tab.")
    time.sleep(1.5)

    due_day = (datetime.now().date() + timedelta(days=3)).day

    def fill_and_submit_emi() -> tuple[ET.Element, str]:
        for label, val, optional in [
            ("Loan name", "Wave44Loan", False),
            ("Outstanding", "10000", False),
            ("EMI amount", "500", False),
            ("Months left", "12", False),
            ("Due day", str(due_day), False),
            ("Interest %", "8", True),  # already defaults to "0" if hidden
        ]:
            if not find_or_scroll_fill(args.serial, ui_xml, desc_contains=label, value=val) and not optional:
                raise RuntimeError(f"EMI input field missing: {label}")
        dismiss_ime(args.serial)
        time.sleep(0.8)

        adb(args.serial, "logcat", "-c", check=False)
        submitted = False
        for _ in range(6):
            cur = dump_ui(args.serial, ui_xml)
            if tap_first(args.serial, cur, match_any_exact="Add EMI", classes=("Button",), label="Add EMI Button") or tap_first(
                args.serial, cur, match_any_exact="Add EMI", label="Add EMI Exact"
            ):
                submitted = True
                break
            adb(args.serial, "shell", "input", "swipe", "500", "1200", "500", "650", "250")
        if not submitted:
            raise RuntimeError("Could not tap Add EMI submit button.")
        time.sleep(2.5)

        add_emi_log = adb(args.serial, "logcat", "-d", "-t", "120", check=False).stdout
        print("=== LOGCAT AFTER TAP Add EMI (-t 120) ===", flush=True)
        for line in add_emi_log.splitlines():
            if any(tok in line for tok in ("AndroidRuntime", "FATAL", "MonoDroid", "Exception", "Kanakkupilla", "kanakkupilla", "System.")):
                print("EMI_LOGCAT:", line, flush=True)
        print("=== END LOGCAT AFTER TAP Add EMI ===", flush=True)

        pid_after = adb(args.serial, "shell", "pidof", RELEASE_PKG, check=False).stdout.strip()
        print(f"ADD_EMI_PID={pid_after}", flush=True)
        if not pid_after:
            screenshot(args.serial, out_dir / "kanakkupilla-wave44-android-after-emi.png")
            raise RuntimeError("App exited/crashed after tapping Add EMI — see LOGCAT AFTER TAP Add EMI above.")
        return dump_ui(args.serial, ui_xml), pid_after

    root, _ = fill_and_submit_emi()
    if find_nodes(root, match_any_contains="Create an active account"):
        print("ZERO_ACCOUNT_GUARD_UI_OK: LoanStatus cleanly surfaced missing-account message without crashing.", flush=True)
        if not (
            tap_first(args.serial, root, match_any_contains="Accounts", classes=("Button",), label="Accounts Dock Label")
            or tap_spatial_dock_item(args.serial, root, 1, label="Spatial Dock Accounts")
        ):
            raise RuntimeError("Could not navigate to Accounts tab to create Wave44Checking.")
        time.sleep(1.5)
        root = dump_ui(args.serial, ui_xml)
        if not (
            tap_first(args.serial, root, match_any_exact="Add account", classes=("Button",), label="Add Account Button")
            or tap_first(args.serial, root, match_any_contains="Add account", label="Add Account Fallback")
        ):
            raise RuntimeError("Could not open Add account form.")
        time.sleep(1.5)
        for label, val in [
            ("Account Name", "Wave44Checking"),
            ("Initial Balance", "10000"),
        ]:
            if not find_or_scroll_fill(args.serial, ui_xml, desc_contains=label, value=val):
                raise RuntimeError(f"Account input field missing: {label}")
        dismiss_ime(args.serial)
        root = dump_ui(args.serial, ui_xml)
        if not (
            tap_first(args.serial, root, match_any_exact="Save", classes=("Button",), label="Save Account Button")
            or tap_first(args.serial, root, match_any_exact="Save", label="Save Account Fallback")
        ):
            raise RuntimeError("Could not tap Save on Add account form.")
        time.sleep(2.0)
        screenshot(args.serial, out_dir / "kanakkupilla-wave44-android-accounts.png")

        root = dump_ui(args.serial, ui_xml)
        if not (
            tap_first(args.serial, root, match_any_contains="Cashflow & Budget", label="Cashflow Dock After Account")
            or tap_first(args.serial, root, match_any_contains="Cashflow", label="Cashflow Fallback After Account")
            or tap_spatial_dock_item(args.serial, root, 2, label="Spatial Dock Cashflow After Account")
        ):
            raise RuntimeError("Could not return to Cashflow & Budget after creating account.")
        time.sleep(2.0)
        root = dump_ui(args.serial, ui_xml)
        if not (
            tap_first(args.serial, root, match_any_exact="Plan forms and projections", classes=("TabItem",), label="Plan Forms Tab Retry")
            or tap_first(args.serial, root, match_any_contains="Plan forms", label="Plan Forms Desc Retry")
            or tap_first(args.serial, root, match_any_exact="Plan", classes=("TabItem", "Button"), label="Plan Tab Retry")
        ):
            raise RuntimeError("Could not re-select Plan tab after creating account.")
        time.sleep(1.5)
        root, _ = fill_and_submit_emi()

    screenshot(args.serial, out_dir / "kanakkupilla-wave44-android-after-emi.png")

    # 5. Verify dumpsys alarm BEFORE and AFTER non-destructive `adb install -r` (MY_PACKAGE_REPLACED)
    alarms_before = adb(args.serial, "shell", "dumpsys", "alarm").stdout
    hits_before = [line.strip() for line in alarms_before.splitlines() if RELEASE_PKG in line or "kanakkupilla" in line.lower()]
    print(f"ALARMS_BEFORE_COUNT={len(hits_before)}", flush=True)
    for line in hits_before[:10]:
        print("ALARM_BEFORE:", line, flush=True)

    adb(args.serial, "logcat", "-c")
    adb(args.serial, "install", "-r", str(args.release_apk))
    time.sleep(6)
    log_after = adb(args.serial, "logcat", "-d").stdout
    alarms_after = adb(args.serial, "shell", "dumpsys", "alarm").stdout
    hits_after = [line.strip() for line in alarms_after.splitlines() if RELEASE_PKG in line or "kanakkupilla" in line.lower()]
    print(f"ALARMS_AFTER_COUNT={len(hits_after)}", flush=True)
    for line in hits_after[:10]:
        print("ALARM_AFTER:", line, flush=True)
    for line in log_after.splitlines():
        if "LocalNotificationReceiver" in line or "KanakkupillaStartup" in line:
            print("LOG_AFTER:", line.strip(), flush=True)

    if ui_xml.exists():
        ui_xml.unlink()
    if len(hits_before) == 0 or len(hits_after) == 0:
        raise RuntimeError(
            f"Expected scheduled alarms before & after reinstall, got before={len(hits_before)} after={len(hits_after)}"
        )
    return 0


if __name__ == "__main__":
    sys.exit(main())
