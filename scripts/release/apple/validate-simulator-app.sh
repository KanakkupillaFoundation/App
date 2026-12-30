#!/usr/bin/env bash
set -euo pipefail

if [[ "$#" -ne 1 ]]; then
  printf 'Usage: %s <path-to-app-bundle>\n' "$0" >&2
  exit 2
fi

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
app_bundle="$1"
plist="$app_bundle/Info.plist"
runtime_config="$repository_root/artifacts/framework-build/Kanakkupilla/bin/Kanakkupilla.Platform.iOS/Release/net10.0-ios/iossimulator-arm64/Kanakkupilla.Platform.iOS.runtimeconfig.json"
if [[ ! -f "$runtime_config" ]]; then
  runtime_config="$repository_root/src/Kanakkupilla.Platform.iOS/bin/Release/net10.0-ios/iossimulator-arm64/Kanakkupilla.Platform.iOS.runtimeconfig.json"
fi

if [[ ! -d "$app_bundle" ]] || [[ ! -f "$plist" ]]; then
  printf 'Invalid simulator app bundle: %s\n' "$app_bundle" >&2
  exit 1
fi

if [[ ! -f "$runtime_config" ]]; then
  printf 'Missing generated iOS runtime configuration: %s\n' "$runtime_config" >&2
  exit 1
fi

python3 "$repository_root/scripts/release/verify-distribution-notices.py" --layout ios "$app_bundle"
python3 "$repository_root/scripts/release/apple/verify-simulator-symbols.py" "$app_bundle"

read_plist() {
  plutil -extract "$1" raw -o - "$plist"
}

read_build_property() {
  xmllint --xpath "string(/Project/PropertyGroup/$1)" "$repository_root/Directory.Build.props"
}

assert_equal() {
  local name="$1"
  local expected="$2"
  local actual="$3"

  if [[ "$actual" != "$expected" ]]; then
    printf 'App validation failed: %s expected %s, found %s\n' "$name" "$expected" "$actual" >&2
    exit 1
  fi
}

bundle_id="$(read_plist CFBundleIdentifier)"
display_version="$(read_plist CFBundleShortVersionString)"
build_version="$(read_plist CFBundleVersion)"
minimum_os="$(read_plist MinimumOSVersion)"
executable_name="$(read_plist CFBundleExecutable)"
supported_platform="$(plutil -extract CFBundleSupportedPlatforms.0 raw -o - "$plist")"
executable="$app_bundle/$executable_name"

assert_equal 'bundle identifier' 'com.kanakkupilla.kanakkupilla' "$bundle_id"
assert_equal 'display version' "$(read_build_property AppDisplayVersion)" "$display_version"
assert_equal 'build version' "$(read_build_property AppVersionCode)" "$build_version"
assert_equal 'minimum iOS version' '18.0' "$minimum_os"
assert_equal 'supported platform' 'iPhoneSimulator' "$supported_platform"

python3 - "$runtime_config" <<'PY'
import json
import sys

with open(sys.argv[1], encoding="utf-8") as stream:
    properties = json.load(stream)["runtimeOptions"]["configProperties"]

disabled_features = (
    "System.Resources.ResourceManager.AllowCustomResourceTypes",
    "System.Runtime.InteropServices.EnableConsumingManagedCodeFromNativeHosting",
)
for feature in disabled_features:
    if properties.get(feature) is not False:
        raise SystemExit(f"App validation failed: runtime feature must be disabled: {feature}")
PY

find "$app_bundle" -type f -print0 | while IFS= read -r -d '' native_file; do
  if ! native_type="$(file -E -b "$native_file")"; then
    printf 'App validation failed: cannot identify native file type: %s\n' "${native_file#"$app_bundle"/}" >&2
    exit 1
  fi

  if [[ "$native_type" != *'Mach-O'* ]]; then
    continue
  fi

  if ! native_architectures="$(lipo -archs "$native_file")"; then
    printf 'App validation failed: cannot read native architectures: %s\n' "${native_file#"$app_bundle"/}" >&2
    exit 1
  fi
  if [[ "$native_architectures" != 'arm64' ]]; then
    printf 'App validation failed: native file must contain exactly arm64: %s\n' "${native_file#"$app_bundle"/}" >&2
    exit 1
  fi

  if ! codesign --verify --strict --all-architectures --verbose=2 "$native_file"; then
    printf 'App validation failed: invalid native code signature: %s\n' "${native_file#"$app_bundle"/}" >&2
    exit 1
  fi
done

codesign --verify --deep --strict --verbose=2 "$app_bundle"

if ! executable_architectures="$(lipo -archs "$executable")"; then
  printf 'App validation failed: cannot read executable architectures: %s\n' "$executable" >&2
  exit 1
fi
if [[ "$executable_architectures" != 'arm64' ]]; then
  printf 'App validation failed: executable must contain exactly arm64: %s\n' "$executable" >&2
  exit 1
fi

executable_hash="$(shasum -a 256 "$executable" | awk '{ print $1 }')"
bundle_size="$(du -sh "$app_bundle" | awk '{ print $1 }')"

printf 'Apple simulator app verified: bundle=%s version=%s build=%s minimumOS=%s platform=%s size=%s executableSHA256=%s\n' \
  "$bundle_id" \
  "$display_version" \
  "$build_version" \
  "$minimum_os" \
  "$supported_platform" \
  "$bundle_size" \
  "$executable_hash"
