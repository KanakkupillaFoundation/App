#!/usr/bin/env bash
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"
runtime_identifier="${1:-osx-arm64}"
dotnet="${DOTNET:-${DOTNET_EXE:-$(command -v dotnet)}}"
project="$repository_root/src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj"
artifacts_root="${ARTIFACTS_ROOT:-$repository_root/artifacts/desktop/macos/$runtime_identifier}"
app_bundle="$artifacts_root/Kanakkupilla.app"
contents_directory="$app_bundle/Contents"
macos_directory="$contents_directory/MacOS"
resources_directory="$contents_directory/Resources"
plist="$contents_directory/Info.plist"
entitlements="$repository_root/packaging/macos/Kanakkupilla.entitlements"
icon_source="$repository_root/src/Kanakkupilla.Platform.iOS/Assets.xcassets/AppIcon.appiconset/AppIcon-1024.png"
signing_identity="${MACOS_SIGNING_IDENTITY:--}"

case "$runtime_identifier" in
  osx-arm64|osx-x64) ;;
  *)
    printf 'Unsupported macOS runtime identifier: %s\n' "$runtime_identifier" >&2
    exit 2
    ;;
esac

# Required configuration supplies no native admission or protected-profile authority.
: "${KanakkupillaSqlCipherNativeRoot:?Supply the admitted macOS native run root.}"

for required_tool in "$dotnet" xmllint plutil sips iconutil codesign ditto file python3; do
  if [[ "$required_tool" == */* ]]; then
    [[ -x "$required_tool" ]] || { printf 'Required executable not found: %s\n' "$required_tool" >&2; exit 1; }
  elif ! command -v "$required_tool" >/dev/null 2>&1; then
    printf 'Required command not found: %s\n' "$required_tool" >&2
    exit 1
  fi
done

read_build_property() {
  xmllint --xpath "string(/Project/PropertyGroup/$1)" "$repository_root/Directory.Build.props"
}

display_version="$(read_build_property AppDisplayVersion)"
build_version="$(read_build_property AppVersionCode)"

mkdir -p "$artifacts_root"
if ! mkdir "$app_bundle"; then
  printf 'macOS candidate output cannot be claimed; retain it and use a fresh ARTIFACTS_ROOT: %s\n' "$app_bundle" >&2
  exit 1
fi

# One canonical fresh phase performs restore and the original no-incremental
# build. The shared capture selects its genuine Rebuild hook, not a path guess.
receipt="$artifacts_root/sdk-receipt.json"
python3 "$repository_root/scripts/build/framework-sdk-phase.py" build \
  --dotnet "$dotnet" --project "$project" \
  --target-framework net10.0-macos --configuration Release \
  --timeout 3600 --no-incremental \
  --artifact-profile macos --property DesktopPlatform=macos \
  --property "DesktopRuntimeIdentifier=$runtime_identifier" \
  --property EnableCodeSigning=false --property LinkMode=None \
  --property DebugSymbols=false --property DebugType=None \
  --property NoSymbolStrip=false --property TrimmerRemoveSymbols=true > "$receipt"

macos_assets_json="$repository_root/artifacts/framework-build/Kanakkupilla/obj/Kanakkupilla.Platform.Desktop/project.assets.json"
if [[ ! -f "$macos_assets_json" ]]; then
  macos_assets_json="$repository_root/src/Kanakkupilla.Platform.Desktop/obj/project.assets.json"
fi
python3 "$repository_root/scripts/release/generate-dependency-notices.py" --check \
  --source-components "$repository_root/packaging/licenses/shared-source-components.json" \
  --assets "macos=$macos_assets_json"

framework_root="$(python3 "$InnvtFrameworkRoot/scripts/framework_root.py" \
  --explicit-root "$InnvtFrameworkRoot" --required-marker scripts/sdk-build-output.py)"
generated_app="$(python3 "$framework_root/scripts/sdk-build-output.py" \
  --consumer-root "$repository_root" --consumer-name Kanakkupilla --expect bundle:directory:.app \
  --require-property Configuration=Release --require-property TargetFramework=net10.0-macos \
  --expect-artifact-runtime-identifier "$runtime_identifier" --require-property DesktopPlatform=macos \
  --require-property "DesktopRuntimeIdentifier=$runtime_identifier" \
  --require-property KanakkupillaSdkBuildArtifactProfile=macos \
  "$receipt" desktop bundle)"
if [[ ! -d "$generated_app" ]]; then
  printf 'The .NET macOS SDK did not produce the expected app bundle: %s\n' "$generated_app" >&2
  exit 1
fi
ditto "$generated_app" "$app_bundle"
mkdir -p "$resources_directory"

cp "$repository_root/packaging/macos/Info.plist" "$plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $display_version" "$plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleVersion $build_version" "$plist"
plutil -lint "$plist" >/dev/null

icon_work_directory="$(mktemp -d "${TMPDIR:-/tmp}/kanakkupilla-icon.XXXXXX")"
cleanup() {
  local status="$?"
  rm -rf "$icon_work_directory"
  exit "$status"
}
trap cleanup EXIT
iconset="$icon_work_directory/Kanakkupilla.iconset"
mkdir -p "$iconset"

make_icon() {
  local pixels="$1"
  local filename="$2"
  sips --resampleHeightWidth "$pixels" "$pixels" "$icon_source" --out "$iconset/$filename" >/dev/null
}

make_icon 16 icon_16x16.png
make_icon 32 icon_16x16@2x.png
make_icon 32 icon_32x32.png
make_icon 64 icon_32x32@2x.png
make_icon 128 icon_128x128.png
make_icon 256 icon_128x128@2x.png
make_icon 256 icon_256x256.png
make_icon 512 icon_256x256@2x.png
make_icon 512 icon_512x512.png
make_icon 1024 icon_512x512@2x.png
iconutil --convert icns --output "$resources_directory/Kanakkupilla.icns" "$iconset"

sign_file() {
  if [[ "$signing_identity" == "-" ]]; then
    codesign --force --sign "$signing_identity" "$@"
  else
    codesign --force --options runtime --timestamp --sign "$signing_identity" "$@"
  fi
}

while IFS= read -r -d '' candidate; do
  if [[ "$candidate" != "$macos_directory/Kanakkupilla" ]] &&
     file "$candidate" | grep -q 'Mach-O'; then
    if [[ "$signing_identity" == "-" && "$(basename "$candidate")" == "libinnvt_profile_darwin.dylib" ]]; then
      # Keep the exact manifest-pinned pre-signed bytes while verifying its strict signature.
      codesign --verify --strict "$candidate"
    else
      sign_file "$candidate"
    fi
  fi
done < <(find "$app_bundle" -type f -print0)

sign_file --entitlements "$entitlements" "$macos_directory/Kanakkupilla"
sign_file --entitlements "$entitlements" "$app_bundle"

"$repository_root/scripts/release/desktop/validate-macos-app.sh" "$app_bundle" "$runtime_identifier"
printf 'macOS app ready: %s\n' "$app_bundle"
