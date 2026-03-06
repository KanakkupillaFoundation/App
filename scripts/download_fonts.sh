#!/bin/bash
set -e

FONTS_DIR="$(cd "$(dirname "$0")/../src/Kanakkupilla.UI/Assets/Fonts" && pwd)"
echo "Target: $FONTS_DIR"

download_font() {
  local name="$1"
  local url="$2"
  local zipfile="/tmp/noto_${name}.zip"
  local tmpdir="/tmp/noto_${name}_extract"

  echo "--- Downloading $name ---"
  curl -fSL -o "$zipfile" "$url"
  echo "  Downloaded: $(ls -lh "$zipfile" | awk '{print $5}')"

  rm -rf "$tmpdir"
  mkdir -p "$tmpdir"
  unzip -q "$zipfile" -d "$tmpdir"

  # Find the static Regular TTF (NotoSans only)
  local regular
  regular=$(find "$tmpdir" -path "*/static/*" -name "NotoSans*-Regular.ttf" | head -1)
  if [ -z "$regular" ]; then
    regular=$(find "$tmpdir" -name "NotoSans*-Regular.ttf" | head -1)
  fi

  if [ -n "$regular" ]; then
    local fname
    fname=$(basename "$regular")
    cp "$regular" "$FONTS_DIR/$fname"
    echo "  Installed: $fname ($(ls -lh "$FONTS_DIR/$fname" | awk '{print $5}'))"
  else
    echo "  ERROR: Could not find NotoSans Regular TTF for $name"
    find "$tmpdir" -name "*.ttf" | head -5
  fi

  rm -rf "$tmpdir" "$zipfile"
}

# Verified GitHub release URLs (NotoSans variants only)
download_font "devanagari" "https://github.com/notofonts/devanagari/releases/download/NotoSansDevanagari-v2.006/NotoSansDevanagari-v2.006.zip"
download_font "bengali" "https://github.com/notofonts/bengali/releases/download/NotoSansBengali-v3.011/NotoSansBengali-v3.011.zip"
download_font "telugu" "https://github.com/notofonts/telugu/releases/download/NotoSansTelugu-v2.005/NotoSansTelugu-v2.005.zip"
download_font "kannada" "https://github.com/notofonts/kannada/releases/download/NotoSansKannada-v2.006/NotoSansKannada-v2.006.zip"
download_font "gujarati" "https://github.com/notofonts/gujarati/releases/download/NotoSansGujarati-v2.106/NotoSansGujarati-v2.106.zip"
download_font "gurmukhi" "https://github.com/notofonts/gurmukhi/releases/download/NotoSansGurmukhi-v2.004/NotoSansGurmukhi-v2.004.zip"
download_font "oriya" "https://github.com/notofonts/oriya/releases/download/NotoSansOriya-v2.007/NotoSansOriya-v2.007.zip"

echo ""
echo "=== Final font inventory ==="
ls -lh "$FONTS_DIR"/*.ttf
