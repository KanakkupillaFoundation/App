#!/usr/bin/env bash
set -euo pipefail

if [[ "${BASH_SOURCE[0]}" != "$0" ]]; then
  echo "Execute this script in a child process; do not source generation properties." >&2
  return 64
fi
fail() { echo "$*" >&2; exit 64; }
[[ "$#" == 4 ]] || fail "Usage: update-compiled-model.sh <disposable-source-copy> <admitted-host-rid> <admitted-native-run-root> <admitted-framework-root>"
case "$2" in
  osx-arm64|osx-x64|linux-x64|linux-arm64) ;;
  *) fail "A supported admitted host RID is required; Windows native production remains pending." ;;
esac
: "${KANAKKUPILLA_DOTNET_EXECUTABLE:?Supply the admitted absolute dotnet executable.}"
: "${InnvtOwnedSqliteCoreFeed:?Supply the authenticated owned Core local feed.}"
: "${NUGET_PACKAGES:?Supply a fresh scoped package-cache path.}"
for path in "$1" "$3" "$4" "$KANAKKUPILLA_DOTNET_EXECUTABLE" "$InnvtOwnedSqliteCoreFeed" "$NUGET_PACKAGES"; do
  case "$path" in /*) ;; *) fail "Every caller-supplied root/executable must be absolute." ;; esac
  case "$path" in *'%'*|*';'*|*','*|*$'\n'*|*$'\r'*) fail "Property paths must not contain MSBuild escapes, list separators or line breaks." ;; esac
done
[[ -f "$KANAKKUPILLA_DOTNET_EXECUTABLE" && -x "$KANAKKUPILLA_DOTNET_EXECUTABLE" ]] || fail "The admitted dotnet executable is unavailable."
for path in "$1" "$3" "$4" "$InnvtOwnedSqliteCoreFeed"; do
  [[ -d "$path" ]] || fail "A required caller-supplied source/native/Framework/feed root is missing."
done
[[ ! -e "$NUGET_PACKAGES" && ! -L "$NUGET_PACKAGES" ]] || fail "Use an absent fresh scoped package cache; retain prior caches for admission."
# The caller separately authenticates Python and this canonical helper source.
# Pass the raw explicit operand before any physical Framework normalization.
framework_root="$(python3 "$4/scripts/framework_root.py" \
  --explicit-root "$4" \
  --required-marker scripts/framework_root.py \
  --required-marker eng/SqlCipher.Native.targets \
  --required-marker scripts/bootstrap-owned-sdk.py \
  --required-marker scripts/sdk_phase.py)" || fail "Canonical Framework root admission failed."
source_copy_root="$(cd "$1" && pwd -P)"
native_root="$(cd "$3" && pwd -P)"
for path in "$source_copy_root" "$native_root" "$framework_root"; do
  case "$path" in *'%'*|*';'*|*','*|*$'\n'*|*$'\r'*) fail "Resolved property paths must not contain MSBuild escapes, list separators or line breaks." ;; esac
done
probe="$source_copy_root"
while :; do
  [[ ! -e "$probe/.git" && ! -L "$probe/.git" ]] || fail "Generation requires a disposable source copy outside every Git working tree."
  [[ "$probe" != / ]] || break
  probe="${probe%/*}"
  [[ -n "$probe" ]] || probe=/
done
for relative in src src/Kanakkupilla.Infrastructure src/Kanakkupilla.Infrastructure/Data; do
  [[ -d "$source_copy_root/$relative" && ! -L "$source_copy_root/$relative" ]] || fail "Generation source/output parents must be ordinary directories."
done
project=src/Kanakkupilla.Infrastructure/Kanakkupilla.Infrastructure.csproj
[[ -f "$source_copy_root/$project" && ! -L "$source_copy_root/$project" ]] || fail "The explicit generation startup project is missing or indirect."
[[ -f "$source_copy_root/dotnet-tools.json" && ! -L "$source_copy_root/dotnet-tools.json" ]] || fail "The admitted local EF tool manifest is required."
[[ -f "$source_copy_root/nuget.config" && ! -L "$source_copy_root/nuget.config" ]] || fail "The admitted owned-feed configuration is required."
[[ ! -e "$source_copy_root/.config/dotnet-tools.json" && ! -L "$source_copy_root/.config/dotnet-tools.json" ]] || fail "A second local tool manifest could shadow the admitted root manifest."
generated_root="$source_copy_root/src/Kanakkupilla.Infrastructure/Data/CompiledModels.Generated"
[[ ! -e "$generated_root" && ! -L "$generated_root" ]] || fail "Fresh compiled-model output is required; retain prior outputs for review."
for suffix in '' -journal -wal -shm; do
  [[ ! -e "$source_copy_root/kanakkupilla-design-time.db$suffix" && ! -L "$source_copy_root/kanakkupilla-design-time.db$suffix" ]] || fail "The source copy must not contain a preexisting design-time database or companion."
done
if [[ "$2" == linux-arm64 ]]; then
  : "${KanakkupillaSqlCipherLinuxArchitecture:?Supply the admitted producer directory name.}"
  case "$KanakkupillaSqlCipherLinuxArchitecture" in arm64|aarch64) ;; *) fail "The explicit Linux architecture must be arm64 or aarch64." ;; esac
  export InnvtSqlCipherLinuxArchitecture="$KanakkupillaSqlCipherLinuxArchitecture"
fi

# Root must admit the actual SDK/tool CPU, owned Core graph/feed and native run.
# RID forwarding does not change the EF process architecture or admit a binary.
# The unchanged factory initializes SQLCipher; the canonical target maps/copies it.
cd "$source_copy_root"
export InnvtBuildScope=Kanakkupilla
export KanakkupillaGenerateCompiledModel=true
export Configuration=Release
export RuntimeIdentifier="$2"
export InnvtFrameworkRoot="$framework_root"
export KanakkupillaSqlCipherNativeRoot="$native_root"
export InnvtSqlCipherNativeRoot="$native_root"
# Legacy feed/cache operands remain admission preconditions. The shared owner
# mints the actual phase feed/cache; the supplied empty cache is not reused as a
# later command capability. One fresh lease covers tool restore through activation.
plan="$(python3 - "$source_copy_root" "$project" "$RuntimeIdentifier" "$native_root" <<'PY'
import json, os, pathlib, sys, tempfile
consumer, project, rid, native = sys.argv[1:]
directory = pathlib.Path(consumer) / "artifacts/packages/kanakkupilla-sdk-phase-plans"
directory.mkdir(parents=True, exist_ok=True)
plan = {
    "schema": "innvt.prepared-sdk-phase.v1", "project": project,
    "properties": {"Configuration": "Release", "TargetFramework": "net10.0",
                   "RuntimeIdentifier": rid,
                   "InnvtBuildArtifactsBase": str(pathlib.Path(consumer) / "artifacts/framework-build"),
                   "KanakkupillaGenerateCompiledModel": "true",
                   "InnvtSqlCipherNativeRoot": native, "KanakkupillaSqlCipherNativeRoot": native},
    "steps": [{"kind": "local-ef-tool-restore", "manifest": "dotnet-tools.json", "timeout": 900},
              {"kind": "restore", "timeout": 900},
              {"kind": "build", "maxCpuCount": 1, "timeout": 900},
              {"kind": "ef-compiled-model", "context": "KanakkupillaDbContext",
               "outputDirectory": "Data/CompiledModels.Generated",
               "namespace": "Kanakkupilla.Infrastructure.Data.CompiledModels", "timeout": 900}],
}
architecture = os.environ.get("KanakkupillaSqlCipherLinuxArchitecture")
if rid == "linux-arm64":
    plan["properties"]["InnvtSqlCipherLinuxArchitecture"] = architecture
    plan["properties"]["KanakkupillaSqlCipherLinuxArchitecture"] = architecture
fd, path = tempfile.mkstemp(prefix="compiled-model-", suffix=".json", dir=directory)
with os.fdopen(fd, "wb") as stream:
    stream.write((json.dumps(plan, indent=2) + "\n").encode())
    stream.flush()
    os.fsync(stream.fileno())
    os.fchmod(stream.fileno(), 0o444)
print(path)
PY
)" || fail "Could not retain the finite compiled-model phase data."
python3 "$framework_root/scripts/bootstrap-owned-sdk.py" \
  --consumer-root "$source_copy_root" --consumer-name Kanakkupilla \
  --dotnet "$KANAKKUPILLA_DOTNET_EXECUTABLE" --host-config "$source_copy_root/nuget.config" \
  --owned-source-key innvt-owned-sqlitecore -- phase "$plan"
[[ -d "$generated_root" && ! -L "$generated_root" ]] || fail "The generator did not produce an ordinary fresh output directory."
echo "Disposable generated source is ready for full independent literal admission; no owner source adoption occurred."
