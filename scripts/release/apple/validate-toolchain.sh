#!/usr/bin/env bash
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
global_json="$repository_root/global.json"
toolchain_json="$repository_root/eng/apple-toolchain.json"

dotnet="${DOTNET:-${DOTNET_EXE:-$(command -v dotnet)}}"

read_json() {
  python3 - "$1" "$2" <<'PY'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as stream:
    value = json.load(stream)
for segment in sys.argv[2].split("."):
    value = value[segment]
print(value)
PY
}

assert_equal() {
  local name="$1"
  local expected="$2"
  local actual="$3"

  if [[ "$actual" != "$expected" ]]; then
    printf 'Toolchain mismatch: %s expected %s, found %s\n' "$name" "$expected" "$actual" >&2
    exit 1
  fi
}

if [[ "$(uname -s)" != "Darwin" ]]; then
  printf 'Apple toolchain validation requires macOS.\n' >&2
  exit 1
fi

expected_sdk="$(read_json "$global_json" sdk.version)"
expected_workload_set="$(read_json "$global_json" sdk.workloadVersion)"
expected_xcode="$(read_json "$toolchain_json" xcode.version)"
expected_xcode_build="$(read_json "$toolchain_json" xcode.build)"
expected_ios_sdk_build="$(read_json "$toolchain_json" iosSimulatorSdkBuild)"
expected_ios_runtime="$(read_json "$toolchain_json" iosSimulatorRuntimeVersion)"
expected_ios_runtime_build="$(read_json "$toolchain_json" iosSimulatorRuntimeBuild)"
expected_smoke_device_type="$(read_json "$toolchain_json" iosSmokeDeviceType)"
expected_ios_manifest="$(read_json "$toolchain_json" dotnetIosManifest)"
expected_macos_manifest="$(read_json "$toolchain_json" dotnetMacosManifest)"

actual_sdk="$($dotnet --version)"
actual_workload_set="$($dotnet workload --version | tr -d '[:space:]')"
actual_ios_manifest="$($dotnet workload list | awk '$1 == "ios" { split($2, version, "/"); print version[1] }')"
actual_macos_manifest="$($dotnet workload list | awk '$1 == "macos" { split($2, version, "/"); print version[1] }')"
actual_xcode="$(xcodebuild -version | awk 'NR == 1 { print $2 }')"
actual_xcode_build="$(xcodebuild -version | awk 'NR == 2 { print $3 }')"
actual_ios_sdk_build="$(xcrun --sdk iphonesimulator --show-sdk-build-version)"
actual_ios_runtime="$(xcrun simctl list runtimes --json | python3 -c '
import json
import sys

expected_version = sys.argv[1]
expected_build = sys.argv[2]
runtimes = json.load(sys.stdin)["runtimes"]
matches = [runtime for runtime in runtimes if runtime["name"] == f"iOS {expected_version}" and runtime.get("buildversion") == expected_build and runtime.get("isAvailable", False)]
if len(matches) != 1:
    raise SystemExit(f"Expected one available iOS {expected_version} ({expected_build}) simulator runtime, found {len(matches)}")
print("{}|{}".format(matches[0]["version"], matches[0]["buildversion"]))
' "$expected_ios_runtime" "$expected_ios_runtime_build")"
actual_smoke_device_type="$(xcrun simctl list devicetypes --json | python3 -c '
import json
import sys

expected = sys.argv[1]
device_types = json.load(sys.stdin)["devicetypes"]
matches = [device for device in device_types if device["identifier"] == expected]
if len(matches) != 1:
    raise SystemExit(f"Expected one simulator device type {expected}, found {len(matches)}")
print(matches[0]["identifier"])
' "$expected_smoke_device_type")"

assert_equal '.NET SDK' "$expected_sdk" "$actual_sdk"
assert_equal '.NET workload set' "$expected_workload_set" "$actual_workload_set"
assert_equal '.NET iOS manifest' "$expected_ios_manifest" "$actual_ios_manifest"
assert_equal '.NET macOS manifest' "$expected_macos_manifest" "$actual_macos_manifest"
assert_equal 'Xcode version' "$expected_xcode" "$actual_xcode"
assert_equal 'Xcode build' "$expected_xcode_build" "$actual_xcode_build"
assert_equal 'iOS simulator SDK build' "$expected_ios_sdk_build" "$actual_ios_sdk_build"
assert_equal 'iOS simulator runtime' "$expected_ios_runtime|$expected_ios_runtime_build" "$actual_ios_runtime"
assert_equal 'iOS smoke device type' "$expected_smoke_device_type" "$actual_smoke_device_type"

printf 'Apple toolchain verified: .NET %s, workload set %s, iOS manifest %s, macOS manifest %s, Xcode %s (%s), simulator SDK %s, runtime iOS %s, smoke device %s\n' \
  "$actual_sdk" \
  "$actual_workload_set" \
  "$actual_ios_manifest" \
  "$actual_macos_manifest" \
  "$actual_xcode" \
  "$actual_xcode_build" \
  "$actual_ios_sdk_build" \
  "$actual_ios_runtime" \
  "$actual_smoke_device_type"
