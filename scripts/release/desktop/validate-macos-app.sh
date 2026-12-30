#!/usr/bin/env bash
set -euo pipefail

if [[ "$#" -lt 1 ]] || [[ "$#" -gt 2 ]]; then
  printf 'Usage: %s <path-to-app-bundle> [osx-arm64|osx-x64]\n' "$0" >&2
  exit 2
fi

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
app_bundle="$1"
runtime_identifier="${2:-osx-arm64}"
plist="$app_bundle/Contents/Info.plist"

case "$runtime_identifier" in
  osx-arm64) expected_architecture='arm64' ;;
  osx-x64) expected_architecture='x86_64' ;;
  *)
    printf 'Unsupported macOS runtime identifier: %s\n' "$runtime_identifier" >&2
    exit 2
    ;;
esac

if [[ ! -d "$app_bundle" ]] || [[ ! -f "$plist" ]]; then
  printf 'Invalid macOS app bundle: %s\n' "$app_bundle" >&2
  exit 1
fi

python3 "$repository_root/scripts/release/verify-distribution-notices.py" --layout macos "$app_bundle"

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
    printf 'macOS validation failed: %s expected %s, found %s\n' "$name" "$expected" "$actual" >&2
    exit 1
  fi
}

plutil -lint "$plist" >/dev/null
assert_equal 'bundle identifier' 'com.kanakkupilla.kanakkupilla' "$(read_plist CFBundleIdentifier)"
assert_equal 'display name' 'Kanakkupilla' "$(read_plist CFBundleDisplayName)"
assert_equal 'package type' 'APPL' "$(read_plist CFBundlePackageType)"
assert_equal 'display version' "$(read_build_property AppDisplayVersion)" "$(read_plist CFBundleShortVersionString)"
assert_equal 'build version' "$(read_build_property AppVersionCode)" "$(read_plist CFBundleVersion)"
assert_equal 'minimum macOS version' '14.0' "$(read_plist LSMinimumSystemVersion)"

executable_name="$(read_plist CFBundleExecutable)"
executable="$app_bundle/Contents/MacOS/$executable_name"
icon="$app_bundle/Contents/Resources/$(read_plist CFBundleIconFile)"

if [[ ! -x "$executable" ]]; then
  printf 'macOS validation failed: executable is missing or not executable: %s\n' "$executable" >&2
  exit 1
fi

if [[ ! -s "$icon" ]]; then
  printf 'macOS validation failed: application icon is missing: %s\n' "$icon" >&2
  exit 1
fi

if ! file "$executable" | grep "$expected_architecture" >/dev/null; then
  printf 'macOS validation failed: executable is not %s: %s\n' "$expected_architecture" "$executable" >&2
  exit 1
fi

if find "$app_bundle" -type f -name 'secure-storage.json' -print -quit | grep . >/dev/null; then
  printf 'macOS validation failed: plaintext secure storage was bundled.\n' >&2
  exit 1
fi

if ! non_macho_files="$(find "$app_bundle/Contents/MacOS" -type f -print0 \
  | xargs -0 file \
  | { grep -v 'Mach-O' || [[ "$?" -eq 1 ]]; })"; then
  printf 'macOS validation failed: executable content could not be fully inspected.\n' >&2
  exit 1
fi
if [[ -n "$non_macho_files" ]]; then
  printf 'macOS validation failed: Contents/MacOS contains a regular non-Mach-O file.\n' >&2
  exit 1
fi

if [[ ! -d "$app_bundle/Contents/MonoBundle" ]] ||
   [[ ! -f "$app_bundle/Contents/MonoBundle/Kanakkupilla.dll" ]]; then
  printf 'macOS validation failed: the .NET macOS MonoBundle payload is missing.\n' >&2
  exit 1
fi

if [[ "$runtime_identifier" == 'osx-arm64' ]]; then
  darwin_manifest="$app_bundle/Contents/MonoBundle/runtimes/osx-arm64/profile-native-manifest.json"
  darwin_dylib="$app_bundle/Contents/MonoBundle/runtimes/osx-arm64/native/libinnvt_profile_darwin.dylib"
  if [[ ! -f "$darwin_manifest" ]] || [[ -L "$darwin_manifest" ]] ||
     [[ ! -f "$darwin_dylib" ]] || [[ -L "$darwin_dylib" ]]; then
    printf 'macOS validation failed: compiled Darwin profile native supplier payload is missing from Contents/MonoBundle.\n' >&2
    exit 1
  fi
  python3 - "$darwin_manifest" "$darwin_dylib" <<'PY_DARWIN_NATIVE'
import hashlib, json, sys
from pathlib import Path
manifest = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
raw = Path(sys.argv[2]).read_bytes()
actual_sha = hashlib.sha256(raw).hexdigest()
if len(raw) != int(manifest["library_bytes"]) or actual_sha != manifest["library_sha256"]:
    raise SystemExit(f"Darwin profile native payload mismatch: bytes={len(raw)} sha256={actual_sha}")
PY_DARWIN_NATIVE
fi

# Consume the entire stream: grep -q can close it early and make pipefail
# report an upstream SIGPIPE, disguising a detected path as a clean payload.
if ! repository_paths="$(find "$app_bundle" -type f -print0 \
  | xargs -0 strings 2>/dev/null \
  | { grep -F "$repository_root" || [[ "$?" -eq 1 ]]; })"; then
  printf 'macOS validation failed: bundle paths could not be fully inspected.\n' >&2
  exit 1
fi
if [[ -n "$repository_paths" ]]; then
  printf 'macOS validation failed: bundle contains an absolute repository path.\n' >&2
  exit 1
fi

codesign --verify --deep --strict --verbose=2 "$app_bundle"

signature_details="$(codesign -dvv "$executable" 2>&1)"
if grep -q 'Signature=adhoc' <<<"$signature_details"; then
  signing_mode='local-ad-hoc'
else
  signing_mode='developer-id-hardened'
  if ! grep -Eq 'flags=.*runtime' <<<"$signature_details"; then
    printf 'macOS validation failed: Developer ID executable is missing hardened runtime.\n' >&2
    exit 1
  fi
fi

entitlements_output="$(codesign -d --entitlements :- "$executable" 2>/dev/null)"
if ! grep -q 'com.apple.security.cs.allow-jit' <<<"$entitlements_output"; then
  printf 'macOS validation failed: executable is missing the required .NET JIT entitlement.\n' >&2
  exit 1
fi

executable_hash="$(shasum -a 256 "$executable" | awk '{ print $1 }')"
bundle_size="$(du -sh "$app_bundle" | awk '{ print $1 }')"
printf 'macOS app verified: bundle=%s version=%s build=%s minimumOS=%s architecture=%s signing=%s size=%s executableSHA256=%s\n' \
  "$(read_plist CFBundleIdentifier)" \
  "$(read_plist CFBundleShortVersionString)" \
  "$(read_plist CFBundleVersion)" \
  "$(read_plist LSMinimumSystemVersion)" \
  "$expected_architecture" \
  "$signing_mode" \
  "$bundle_size" \
  "$executable_hash"
