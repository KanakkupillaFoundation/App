#!/usr/bin/env python3
"""Fail when restored .NET projects contain known vulnerable packages."""

from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from typing import Any


def find_vulnerabilities(document: Any) -> list[dict[str, str]]:
    findings: list[dict[str, str]] = []

    def visit(value: Any, package: str = "unknown", version: str = "unknown") -> None:
        if isinstance(value, dict):
            current_package = str(value.get("id", value.get("name", package)))
            current_version = str(
                value.get("resolvedVersion", value.get("version", version))
            )
            vulnerabilities = value.get("vulnerabilities")
            if isinstance(vulnerabilities, list):
                for vulnerability in vulnerabilities:
                    if not isinstance(vulnerability, dict):
                        continue
                    findings.append(
                        {
                            "package": current_package,
                            "version": current_version,
                            "severity": str(vulnerability.get("severity", "unknown")),
                            "advisory": str(
                                vulnerability.get("advisoryurl", vulnerability.get("url", "unknown"))
                            ),
                        }
                    )
            for child in value.values():
                visit(child, current_package, current_version)
        elif isinstance(value, list):
            for child in value:
                visit(child, package, version)

    visit(document)
    return findings


def parse_json_output(output: str) -> dict[str, Any]:
    start = output.find("{")
    end = output.rfind("}")
    if start < 0 or end < start:
        raise ValueError("dotnet package list did not return JSON output")
    document = json.loads(output[start : end + 1])
    if document.get("version") != 1 or not isinstance(document.get("projects"), list):
        raise ValueError("unsupported dotnet package list JSON schema")
    return document


def resolve_dotnet() -> str:
    configured = os.environ.get("DOTNET_EXE")
    if configured:
        return configured
    executable = shutil.which("dotnet")
    if executable is None:
        raise FileNotFoundError("dotnet was not found; set DOTNET_EXE or PATH")
    return executable


def audit_project(dotnet: str, project: Path, operands: tuple[str, ...] = ()) -> list[dict[str, str]]:
    # Restore and report within the canonical owner's live prepared lease.
    # Only its selected terminal package stdout enters the existing v1 parser.
    command = [
        sys.executable,
        str(Path(__file__).resolve().parents[1] / "build/framework-sdk-phase.py"),
        "audit", "--dotnet", dotnet, "--project", str(project), *operands,
    ]
    result = subprocess.run(command, check=False, capture_output=True, text=True)
    if result.returncode != 0:
        sys.stderr.write(result.stdout)
        sys.stderr.write(result.stderr)
        raise RuntimeError(f"NuGet audit failed for {project}")
    sys.stderr.write(result.stderr)  # Preserve actual canonical receipt diagnostics.
    return find_vulnerabilities(parse_json_output(result.stdout))


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("projects", nargs="+", type=Path)
    parser.add_argument("--configuration", default="Release")
    parser.add_argument("--runtime-identifier")
    parser.add_argument("--target-framework")
    parser.add_argument("--native-root")
    parser.add_argument("--linux-architecture")
    args = parser.parse_args()
    operands = ["--configuration", args.configuration]
    for name in ("runtime_identifier", "target_framework", "native_root", "linux_architecture"):
        value = getattr(args, name)
        if value is not None:
            operands.extend(("--" + name.replace("_", "-"), value))

    dotnet = resolve_dotnet()
    all_findings: list[tuple[Path, dict[str, str]]] = []
    for project in args.projects:
        if not project.is_file():
            parser.error(f"project does not exist: {project}")
        findings = audit_project(dotnet, project, tuple(operands))
        all_findings.extend((project, finding) for finding in findings)

    if all_findings:
        print("Known vulnerable NuGet packages found:", file=sys.stderr)
        for project, finding in all_findings:
            print(
                f"- {project}: {finding['package']} {finding['version']} "
                f"({finding['severity']}) {finding['advisory']}",
                file=sys.stderr,
            )
        return 1

    print(f"NuGet vulnerability audit passed for {len(args.projects)} project(s).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
