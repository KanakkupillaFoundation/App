#!/usr/bin/env bash
set -euo pipefail

if [[ "$#" -lt 1 ]] || [[ "$#" -gt 2 ]]; then
  printf 'Usage: %s <path-to-app-bundle> [screenshot-path]\n' "$0" >&2
  exit 2
fi

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
app_bundle="$1"
screenshot_path="${2:-}"
toolchain_json="$repository_root/eng/apple-toolchain.json"
plist="$app_bundle/Info.plist"
device_udid=""

read_json() {
  python3 - "$toolchain_json" "$1" <<'PY'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as stream:
    value = json.load(stream)
for segment in sys.argv[2].split("."):
    value = value[segment]
print(value)
PY
}

cleanup() {
  if [[ -n "$device_udid" ]]; then
    xcrun simctl shutdown "$device_udid" >/dev/null 2>&1 || true
    xcrun simctl delete "$device_udid" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

if [[ ! -d "$app_bundle" ]] || [[ ! -f "$plist" ]]; then
  printf 'Invalid simulator app bundle: %s\n' "$app_bundle" >&2
  exit 1
fi

bundle_id="$(plutil -extract CFBundleIdentifier raw -o - "$plist")"
executable_name="$(plutil -extract CFBundleExecutable raw -o - "$plist")"
runtime_version="$(read_json iosSimulatorRuntimeVersion)"
runtime_build="$(read_json iosSimulatorRuntimeBuild)"
device_type="$(read_json iosSmokeDeviceType)"
runtime_identifier="$(xcrun simctl list runtimes --json | python3 -c '
import json
import sys

expected_version = sys.argv[1]
expected_build = sys.argv[2]
runtimes = json.load(sys.stdin)["runtimes"]
matches = [runtime for runtime in runtimes if runtime["name"] == f"iOS {expected_version}" and runtime.get("buildversion") == expected_build and runtime.get("isAvailable", False)]
if len(matches) != 1:
    raise SystemExit(f"Expected one available iOS {expected_version} ({expected_build}) simulator runtime, found {len(matches)}")
print(matches[0]["identifier"])
' "$runtime_version" "$runtime_build")"

device_name="Kanakkupilla Release Smoke $$"
device_udid="$(xcrun simctl create "$device_name" "$device_type" "$runtime_identifier")"
xcrun simctl boot "$device_udid"
xcrun simctl bootstatus "$device_udid" -b
xcrun simctl install "$device_udid" "$app_bundle"

launch_output="$(xcrun simctl launch --terminate-running-process "$device_udid" "$bundle_id")"
process_id="${launch_output##*: }"
if [[ ! "$process_id" =~ ^[0-9]+$ ]]; then
  printf 'Simulator smoke failed: could not parse process ID from: %s\n' "$launch_output" >&2
  exit 1
fi

sleep "${APPLE_SIMULATOR_SMOKE_SETTLE_SECONDS:-8}"
if ! ps -p "$process_id" -o pid= >/dev/null; then
  printf 'Simulator smoke failed: %s exited during launch stabilization.\n' "$bundle_id" >&2
  xcrun simctl spawn "$device_udid" log show \
    --style compact \
    --last 2m \
    --predicate "process == '$executable_name' OR composedMessage CONTAINS[c] '$bundle_id'" \
    2>/dev/null | tail -200 >&2 || true
  exit 1
fi

if [[ -n "$screenshot_path" ]]; then
  mkdir -p "$(dirname "$screenshot_path")"
  xcrun simctl io "$device_udid" screenshot "$screenshot_path"
fi

xcrun simctl terminate "$device_udid" "$bundle_id"
printf 'Apple simulator launch smoke passed: runtime=iOS %s (%s) device=%s bundle=%s pid=%s\n' \
  "$runtime_version" \
  "$runtime_build" \
  "$device_type" \
  "$bundle_id" \
  "$process_id"
