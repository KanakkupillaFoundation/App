#!/usr/bin/env bash
set -euo pipefail

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$repository_root"

export DOTNET_EXE="${DOTNET_EXE:-$(command -v dotnet)}"

framework_mode="${InnvtFrameworkMode:-}"
if [[ -z "$framework_mode" ]]; then
  if [[ "${GITHUB_ACTIONS:-}" == "true" || "${CI:-}" == "true" ]]; then
    framework_mode="OpenSource"
  elif [[ -f "$repository_root/../../../Framework/eng/Innvt.ConsumerMode.props" ]]; then
    framework_mode="LocalSource"
  else
    framework_mode="OpenSource"
  fi
fi

python3 scripts/release/validate-release-metadata.py
python3 scripts/quality/validate-literacy-content.py

test_projects=(
  "tests/unit/Kanakkupilla.Domain.Tests/Kanakkupilla.Domain.Tests.csproj"
  "tests/unit/Kanakkupilla.Application.Tests/Kanakkupilla.Application.Tests.csproj"
  "tests/integration/Kanakkupilla.Infrastructure.Tests/Kanakkupilla.Infrastructure.Tests.csproj"
  "tests/ui/Kanakkupilla.UI.Tests/Kanakkupilla.UI.Tests.csproj"
  "tests/architecture/Kanakkupilla.Architecture.Tests/Kanakkupilla.Architecture.Tests.csproj"
)

if [[ "$framework_mode" == "OpenSource" ]]; then
  # Public OSS CI verifies against public Innvt.Framework.Contracts* NuGet packages
  # without checking out private Framework source or native SQLCipher sources.
  "$DOTNET_EXE" restore Kanakkupilla.slnx -p:InnvtFrameworkMode=OpenSource
  "$DOTNET_EXE" format whitespace . --folder --verify-no-changes
  for project in "${test_projects[@]}"; do
    "$DOTNET_EXE" test "$project" --configuration Release --no-restore -p:InnvtFrameworkMode=OpenSource -m:1
  done
  "$DOTNET_EXE" build src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj \
    --configuration Release --no-restore -p:InnvtFrameworkMode=OpenSource -m:1
else
  : "${InnvtFrameworkRoot:?Set InnvtFrameworkRoot to an absolute authenticated Framework checkout.}"
  export InnvtFrameworkRoot
  python3 "$repository_root/scripts/native/framework_sqlcipher_entrypoint.py" validate

  : "${KanakkupillaSqlCipherNativeRoot:?Supply the admitted host-native run root.}"
  : "${KANAKKUPILLA_HOST_RID:?Supply the matching explicit host RID.}"

  workload=(--workload)
  for project in "${test_projects[@]}"; do
    python3 scripts/build/framework-sdk-phase.py core-test \
      --project "$project" --configuration Release \
      --runtime-identifier "$KANAKKUPILLA_HOST_RID" "${workload[@]}"
    workload=()
  done

  python3 scripts/build/framework-sdk-phase.py build \
    --project src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj \
    --configuration Release --runtime-identifier "$KANAKKUPILLA_HOST_RID"
fi

python3 -m unittest discover -s scripts/release/android/tests -v
python3 -m unittest discover -s scripts/release/tests -v
python3 -m unittest discover -s scripts/dev/tests -v
python3 -m unittest discover -s scripts/quality/tests -v
python3 -m unittest discover -s scripts/build/tests -v
