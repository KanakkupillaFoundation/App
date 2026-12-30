#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
"""Kanakkupilla phase data and routing; SDK/feed/cache/process policy stays shared.

Use only after the canonical ordered-phase API and coherent consumer graph are
admitted. A completed phase is not permission to reuse its cache for run, EF or
another SDK command. Source/root/toolchain trust remains the caller's boundary.
Desktop activation and artifact capture use the admitted typed SDK5 families.
"""
from __future__ import annotations

import argparse
import importlib.util
import json
import os
from pathlib import Path
import sys
import tempfile

PROFILES = ("restore", "workload", "audit", "core-test", "solution-quality", "build", "publish", "run-desktop")


def make_plan(profile, project, configuration, artifact_base, *, workload=False, artifact_profile=None, no_incremental=False):
    """Describe current host jobs; the shared policy validates all operands."""
    if profile not in PROFILES:
        raise ValueError("Unsupported host profile; arbitrary run/EF/tool forwarding is refused.")
    if no_incremental and profile != "build":
        raise ValueError("Only the host build profile requests no-incremental.")
    if artifact_profile is not None and profile not in {"build", "publish"}:
        raise ValueError("Artifacts belong to one actual host build or publish step.")
    if artifact_profile == "android-development" and (profile != "build" or configuration != "Debug"):
        raise ValueError("The Development APK profile belongs to an actual Debug build.")
    steps = [{"kind": "workload-restore"}] if workload or profile == "workload" else []
    if profile != "workload":
        steps.append({"kind": "restore"})
    stdout_step = None
    if profile == "audit":
        stdout_step = len(steps)
        steps.append({"kind": "package-vulnerabilities"})
    elif profile == "core-test":
        steps.extend(({"kind": "format-verify"}, {"kind": "test", "maxCpuCount": 1}))
    elif profile == "solution-quality":
        steps.extend(({"kind": "format-verify"}, {"kind": "build", "maxCpuCount": 1},
                      {"kind": "test", "maxCpuCount": 1, "noBuild": True}))
    elif profile == "build":
        step = {"kind": "build", "maxCpuCount": 1}
        if no_incremental:
            step["noIncremental"] = True
        steps.append(step)
    elif profile == "publish":
        steps.append({"kind": "publish", "maxCpuCount": 1})
    elif profile == "run-desktop":
        steps.extend(({"kind": "build", "maxCpuCount": 1},
                      {"kind": "project-run-desktop"}))
    plan = {"schema": "innvt.prepared-sdk-phase.v1", "project": project,
            "properties": {"Configuration": configuration,
                           "InnvtBuildArtifactsBase": artifact_base}, "steps": steps}
    if artifact_profile is not None:
        plan["artifactStep"] = len(steps) - 1
        plan["properties"]["KanakkupillaSdkBuildArtifactProfile"] = artifact_profile
        if artifact_profile in {"android-development", "android-ci", "android-signed-aab"}:
            # Expect the SDK's existing default set; do not set either RID property.
            plan["properties"]["InnvtSdkBuildArtifactProfile"] = "android"
            plan["expectedArtifactRuntimeIdentifiers"] = ["android-arm64", "android-x64"]
        else:
            plan["properties"]["InnvtSdkBuildArtifactProfile"] = (
                "desktop" if artifact_profile == "macos" else artifact_profile)
    if stdout_step is not None:
        plan["stdoutStep"] = stdout_step
    return plan


def canonical_bootstrap(value):
    if not value or not Path(value).is_absolute():
        raise ValueError("Supply an explicit absolute InnvtFrameworkRoot.")
    # Normal trusted-checkout loading; not source/loaded-byte authentication.
    path = Path(value) / "scripts/framework_root.py"
    spec = importlib.util.spec_from_file_location("_kanakkupilla_phase_root", path)
    if spec is None or spec.loader is None:
        raise ValueError("The canonical Framework selector is unavailable.")
    selector = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(selector)
    root = selector.resolve_framework_root(
        explicit_root=value,
        required_markers=("scripts/framework_root.py", "scripts/bootstrap-owned-sdk.py",
                          "scripts/sdk_phase.py"),
    )
    return root / "scripts/bootstrap-owned-sdk.py"


def host_operands(args):
    """Forward data, never feed/cache/scope or arbitrary command arguments."""
    result = []
    for name, value in (("RuntimeIdentifier", args.runtime_identifier),
                        ("TargetFramework", args.target_framework),
                        ("InnvtSqlCipherNativeRoot", args.native_root),
                        ("KanakkupillaSqlCipherNativeRoot", args.native_root),
                        ("InnvtSqlCipherLinuxArchitecture", args.linux_architecture),
                        ("KanakkupillaSqlCipherLinuxArchitecture", args.linux_architecture)):
        if value is not None:
            result.append(f"-p:{name}={value}")
    # The canonical policy rejects duplicate/reserved/escaped properties. These
    # are explicit handwritten operands; do not parse or weaken the policy here.
    result.extend("-p:" + value for value in args.property)
    return result


def command(args, consumer, bootstrap, plan_path):
    result = [sys.executable, str(bootstrap), "--consumer-root", str(consumer),
              "--consumer-name", "Kanakkupilla", "--dotnet", args.dotnet,
              "--host-config", str(consumer / "nuget.config"),
              "--owned-source-key", "innvt-owned-sqlitecore"]
    host_cache_root = getattr(args, "host_cache_root", None)
    if host_cache_root is not None:
        result.extend(("--host-cache-root", host_cache_root))
    result.extend(("--", "phase", str(plan_path), *host_operands(args)))
    return result


def main(arguments=None):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("profile", choices=PROFILES)
    parser.add_argument("--project", required=True)
    parser.add_argument("--configuration", default="Release")
    parser.add_argument("--framework-root", default=os.environ.get("InnvtFrameworkRoot"))
    parser.add_argument("--dotnet", default=os.environ.get("DOTNET_EXE"))
    parser.add_argument("--host-cache-root",
                        help="Forward an explicit host-cache root to the canonical bootstrap.")
    parser.add_argument("--runtime-identifier")
    parser.add_argument("--target-framework")
    parser.add_argument("--native-root", default=os.environ.get("KanakkupillaSqlCipherNativeRoot"))
    parser.add_argument("--linux-architecture", default=os.environ.get("KanakkupillaSqlCipherLinuxArchitecture"))
    parser.add_argument("--artifact-profile", choices=("desktop", "macos", "ios", "android-development", "android-ci", "android-signed-aab"))
    parser.add_argument("--property", action="append", default=[])
    parser.add_argument("--workload", action="store_true")
    parser.add_argument("--no-incremental", action="store_true")
    parser.add_argument("--timeout", type=int, default=900)
    args = parser.parse_args(arguments)
    if not args.dotnet or not Path(args.dotnet).is_absolute():
        parser.error("Set DOTNET_EXE or --dotnet to the selected absolute SDK executable.")
    if not 1 <= args.timeout <= 86400:
        parser.error("The canonical step timeout range is one to 86400 seconds.")
    consumer = Path(__file__).resolve().parents[2]
    bootstrap = canonical_bootstrap(args.framework_root)
    plan = make_plan(args.profile, args.project, args.configuration,
                     str(consumer / "artifacts/framework-build"), workload=args.workload,
                     artifact_profile=args.artifact_profile, no_incremental=args.no_incremental)
    for step in plan["steps"]:
        step["timeout"] = args.timeout
    directory = consumer / "artifacts/packages/kanakkupilla-sdk-phase-plans"
    directory.mkdir(parents=True, exist_ok=True)
    fd, name = tempfile.mkstemp(prefix=args.profile + "-", suffix=".json", dir=directory)
    # Fresh ordinary source data is retained on success or failure; canonical
    # bootstrap records its capture. No reusable cache/output tuple is returned.
    with os.fdopen(fd, "wb") as stream:
        stream.write((json.dumps(plan, indent=2) + "\n").encode("utf-8"))
        stream.flush()
        os.fsync(stream.fileno())
        os.fchmod(stream.fileno(), 0o444)
    print(f"Kanakkupilla phase plan: {name}", file=sys.stderr)
    os.execv(sys.executable, command(args, consumer, bootstrap, Path(name)))


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, ImportError) as error:
        print(f"Kanakkupilla SDK phase: {error}", file=sys.stderr)
        raise SystemExit(2) from error
