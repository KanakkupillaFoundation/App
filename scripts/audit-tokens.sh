#!/usr/bin/env bash
# Token audit script — detects hardcoded visual values, debt markers, and dangling refs
# Run from repo root: bash scripts/audit-tokens.sh
# All checks should return 0 matches (except documented exceptions)

set -euo pipefail

if [[ -n "${1:-}" ]]; then
    VIEWS=("$1")
else
    VIEWS=(src/Kanakkupilla.UI/Features src/Kanakkupilla.UI/Shell src/Kanakkupilla.UI/Views)
fi
SRC="${2:-src}"
FAIL=0

check() {
    local label="$1"
    local pattern="$2"
    local path="$3"
    local exclude="${4:-}"

    if [ -n "$exclude" ]; then
        result=$(grep -rnI "$pattern" "$path" --include='*.axaml' --include='*.cs' --include='*.xml' 2>/dev/null | grep -v "$exclude" || true)
    else
        result=$(grep -rnI "$pattern" "$path" --include='*.axaml' --include='*.cs' --include='*.xml' 2>/dev/null || true)
    fi

    if [ -z "$result" ]; then
        echo "PASS $label"
    else
        echo "FAIL $label:"
        echo "$result"
        FAIL=1
    fi
}

count_check() {
    local label="$1"
    local pattern="$2"
    local path="$3"

    local count
    count=$( (grep -rnI "$pattern" "$path" --include='*.cs' 2>/dev/null || true) | wc -l | tr -d ' ')
    echo "INFO $label: $count occurrences"
}

echo "=== Kanakkupilla Token Audit ==="
echo ""

echo "--- Views: Hardcoded Values ---"
for view_root in "${VIEWS[@]}"; do
    check "Hardcoded opacity"        'Opacity="[0-9]'   "$view_root"
    check "Hardcoded font size"      'FontSize="[0-9]'  "$view_root"
    check "Hardcoded hex colors"     '#[0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]' "$view_root" "BoxShadow"
    check "Hardcoded margin/padding" 'Margin="[0-9]'    "$view_root" "Canvas"
done

echo ""
echo "--- Codebase: Dangling References ---"
check "Deleted view refs (PlanHub)"     'PlanHub'        "$SRC"
check "Deleted view refs (SplashView)"  'SplashView'     "$SRC"

echo ""
echo "--- Codebase: Consistency ---"
check "Single-k database filename" '"kanakupilla\.db"' "$SRC"

echo ""
echo "--- Code Quality ---"
check "Bare catch blocks" 'catch\s*$\|catch\s*{' "$SRC" "// catch"

echo ""
echo "--- Debt Tracking (informational) ---"
count_check "TODO comments"  'TODO' "$SRC"
count_check "FIXME comments" 'FIXME' "$SRC"
count_check "Debug.WriteLine (logging debt)" 'Debug\.WriteLine' "$SRC"

echo ""
if [ $FAIL -eq 0 ]; then
    echo "ALL CHECKS PASSED"
else
    echo "SOME CHECKS FAILED"
    exit 1
fi
