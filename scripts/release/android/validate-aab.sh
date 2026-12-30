#!/usr/bin/env bash
set -euo pipefail

aab_path="${1:?Usage: validate-aab.sh <path-to-aab>}"
script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
: "${InnvtFrameworkRoot:?Set InnvtFrameworkRoot to an absolute authenticated Framework checkout.}"
export InnvtFrameworkRoot
python3 "$script_dir/../../native/framework_sqlcipher_entrypoint.py" validate
expected_package="${EXPECTED_PACKAGE_NAME:-com.kanakkupilla.kanakkupilla}"
expected_version_code="${EXPECTED_VERSION_CODE:?EXPECTED_VERSION_CODE is required}"
expected_version_name="${EXPECTED_VERSION_NAME:?EXPECTED_VERSION_NAME is required}"
max_size_bytes=$((150 * 1024 * 1024))
min_target_sdk="${MIN_TARGET_SDK:-35}"

if [[ ! -f "$aab_path" ]]; then
  echo "AAB not found: $aab_path" >&2
  exit 1
fi

size_bytes="$(wc -c < "$aab_path" | tr -d ' ')"
if (( size_bytes > max_size_bytes )); then
  echo "AAB is too large: $size_bytes bytes exceeds $max_size_bytes bytes." >&2
  exit 1
fi

unzip -t "$aab_path" >/dev/null
python3 "$script_dir/verify-native-page-alignment.py" "$aab_path"
python3 "$script_dir/../verify-distribution-notices.py" --layout android-aab "$aab_path"

if ! meta_entries="$(unzip -Z -1 "$aab_path" 'META-INF/*' 2>/dev/null)"; then
  echo "AAB is not signed: missing META-INF signature metadata." >&2
  exit 1
fi

if ! grep -Eq '^META-INF/[^/]+\.(RSA|DSA|EC)$' <<< "$meta_entries"; then
  echo "AAB is not signed: missing certificate block under META-INF." >&2
  exit 1
fi

jarsigner_output="$(jarsigner -verify -verbose -certs "$aab_path" 2>&1)"
if grep -Eiq 'jar is unsigned|no manifest' <<< "$jarsigner_output"; then
  echo "AAB signature verification failed: bundle is unsigned." >&2
  exit 1
fi

if grep -Fq 'CN=Android Debug, O=Android, C=US' <<< "$jarsigner_output"; then
  echo "AAB signature verification failed: Android debug certificate is not allowed for publication." >&2
  exit 1
fi

metadata="$(python3 "$script_dir/inspect-aab.py" "$aab_path")"
package_name="$(sed -n 's/^package_name=//p' <<< "$metadata")"
version_code="$(sed -n 's/^version_code=//p' <<< "$metadata")"
version_name="$(sed -n 's/^version_name=//p' <<< "$metadata")"
target_sdk="$(sed -n 's/^target_sdk=//p' <<< "$metadata")"
predictive_back_enabled="$(sed -n 's/^predictive_back_enabled=//p' <<< "$metadata")"

if [[ "$package_name" != "$expected_package" ]]; then
  echo "Package mismatch: expected $expected_package, got ${package_name:-<missing>}." >&2
  exit 1
fi

if [[ "$version_code" != "$expected_version_code" ]]; then
  echo "Version code mismatch: expected $expected_version_code, got ${version_code:-<missing>}." >&2
  exit 1
fi

if [[ "$version_name" != "$expected_version_name" ]]; then
  echo "Version name mismatch: expected $expected_version_name, got ${version_name:-<missing>}." >&2
  exit 1
fi

if [[ -z "$target_sdk" || "$target_sdk" -lt "$min_target_sdk" ]]; then
  echo "Target SDK must be at least $min_target_sdk, got ${target_sdk:-<missing>}." >&2
  exit 1
fi

if [[ "$predictive_back_enabled" != "true" && "$predictive_back_enabled" != "1" ]]; then
  echo "Predictive Back must be enabled, got ${predictive_back_enabled:-<missing>}." >&2
  exit 1
fi

echo "AAB validation passed: package=$package_name versionName=$version_name versionCode=$version_code targetSdk=$target_sdk predictiveBack=$predictive_back_enabled size=$size_bytes"
