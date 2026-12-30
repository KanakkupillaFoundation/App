#!/usr/bin/env bash
set -euo pipefail

ANDROID_PROJECT="${ANDROID_PROJECT:-src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj}"
VERSION_CODE="${VERSION_CODE:?VERSION_CODE is required}"
VERSION_NAME="${VERSION_NAME:?VERSION_NAME is required}"
ANDROID_KEYSTORE_BASE64="${ANDROID_KEYSTORE_BASE64:?ANDROID_KEYSTORE_BASE64 is required}"
ANDROID_KEYSTORE_ALIAS="${ANDROID_KEYSTORE_ALIAS:?ANDROID_KEYSTORE_ALIAS is required}"
KANAKKUPILLA_ANDROID_STORE_PASS="${KANAKKUPILLA_ANDROID_STORE_PASS:?KANAKKUPILLA_ANDROID_STORE_PASS is required}"
KANAKKUPILLA_ANDROID_KEY_PASS="${KANAKKUPILLA_ANDROID_KEY_PASS:?KANAKKUPILLA_ANDROID_KEY_PASS is required}"

framework_mode="${InnvtFrameworkMode:-LocalSource}"
if [[ "${GITHUB_ACTIONS:-}" == "true" || "${CI:-}" == "true" ]] && [[ -z "${InnvtFrameworkMode:-}" ]]; then
  framework_mode="OfficialPackage"
fi

tmp_dir="$(mktemp -d "${RUNNER_TEMP:-/tmp}/kanakkupilla-android-release.XXXXXX")"
trap 'rm -rf "$tmp_dir"' EXIT
keystore_path="$tmp_dir/upload-keystore.jks"
store_pass_file="$tmp_dir/store-pass.txt"
key_pass_file="$tmp_dir/key-pass.txt"

python3 - "$keystore_path" <<'PY'
import base64
import os
import pathlib
import sys

target = pathlib.Path(sys.argv[1])
target.write_bytes(base64.b64decode(os.environ["ANDROID_KEYSTORE_BASE64"]))
target.chmod(0o600)
PY

printf '%s' "$KANAKKUPILLA_ANDROID_STORE_PASS" > "$store_pass_file"
printf '%s' "$KANAKKUPILLA_ANDROID_KEY_PASS" > "$key_pass_file"
chmod 600 "$store_pass_file" "$key_pass_file"

export DOTNET_EXE="${DOTNET_EXE:-$(command -v dotnet)}"
if [[ "$framework_mode" == "LocalSource" ]]; then
  : "${KanakkupillaSqlCipherNativeRoot:?Supply the admitted Android native run root.}"
  receipt="$tmp_dir/sdk-receipt.json"
  python3 scripts/build/framework-sdk-phase.py publish --project "$ANDROID_PROJECT" \
    --target-framework net10.0-android --configuration Release --timeout 2700 \
    --artifact-profile android-signed-aab \
    --property "ApplicationVersion=$VERSION_CODE" \
    --property "ApplicationDisplayVersion=$VERSION_NAME" \
    --property AndroidKeyStore=true \
    --property AndroidPackageFormat=aab \
    --property AndroidPackageFormats=aab \
    --property "AndroidSigningKeyStore=$keystore_path" \
    --property "AndroidSigningKeyAlias=$ANDROID_KEYSTORE_ALIAS" \
    --property "AndroidSigningKeyPass=file:$key_pass_file" \
    --property "AndroidSigningStorePass=file:$store_pass_file" > "$receipt"

  python3 scripts/release/generate-dependency-notices.py --check \
    --source-components packaging/licenses/shared-source-components.json \
    --assets "android=$(dirname "$ANDROID_PROJECT")/obj/project.assets.json"

  framework_root="$(python3 "$InnvtFrameworkRoot/scripts/framework_root.py" \
    --explicit-root "$InnvtFrameworkRoot" --required-marker scripts/sdk-build-output.py)"
  aab_path="$(python3 "$framework_root/scripts/sdk-build-output.py" \
    --consumer-root "$PWD" --consumer-name Kanakkupilla --expect aab:file:.aab \
    --require-property Configuration=Release --require-property TargetFramework=net10.0-android \
    --require-property KanakkupillaSdkBuildArtifactProfile=android-signed-aab \
    "$receipt" android aab)"
else
  "$DOTNET_EXE" build "$ANDROID_PROJECT" \
    --configuration Release --no-restore \
    -p:InnvtFrameworkMode="$framework_mode" \
    -p:ApplicationVersion="$VERSION_CODE" \
    -p:ApplicationDisplayVersion="$VERSION_NAME" \
    -p:AndroidKeyStore=true \
    -p:AndroidPackageFormat=aab \
    -p:AndroidPackageFormats=aab \
    -p:AndroidSigningKeyStore="$keystore_path" \
    -p:AndroidSigningKeyAlias="$ANDROID_KEYSTORE_ALIAS" \
    -p:AndroidSigningKeyPass="file:$key_pass_file" \
    -p:AndroidSigningStorePass="file:$store_pass_file" \
    -m:1

  python3 scripts/release/generate-dependency-notices.py --check \
    --source-components packaging/licenses/shared-source-components.json \
    --assets "android=$(dirname "$ANDROID_PROJECT")/obj/project.assets.json"

  aab_path="$(find "$(dirname "$ANDROID_PROJECT")/bin/Release/net10.0-android" -name '*-Signed.aab' | head -n 1)"
fi

if [[ -z "$aab_path" || ! -f "$aab_path" ]]; then
  echo "Signed AAB was not produced." >&2
  exit 1
fi

echo "Signed AAB: $aab_path"

if [[ -n "${GITHUB_OUTPUT:-}" ]]; then
  echo "aab_path=$aab_path" >> "$GITHUB_OUTPUT"
fi
