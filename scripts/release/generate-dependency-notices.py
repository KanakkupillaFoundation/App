#!/usr/bin/env python3
"""Generate offline redistribution notices from reviewed, pinned licence inputs."""

from __future__ import annotations

import argparse
import hashlib
from io import BytesIO
import json
from pathlib import Path, PurePosixPath
import re
import stat
import struct
import sys
from typing import Any
import xml.etree.ElementTree as ET
import zipfile


NOTICE_NAME = "THIRD-PARTY-NOTICES.txt"
PROVENANCE_NAME = "provenance.json"
KNOWN_LICENSES = {"MIT", "Apache-2.0", "MPL-2.0", "BSD-3-Clause", "OFL-1.1", "Public-Domain", "Unicode-3.0"}
PRODUCTION_PROFILES = {"android", "ios", "macos"}
SUPPORTED_PROFILES = PRODUCTION_PROFILES | {"windows"}
OWNED_CORE_ID = "SQLitePCLRaw.core"
OWNED_CORE_ROOT = "Framework/third_party/SQLitePCLRaw.Core/"
WINDOWS_TFM = "net10.0-windows10.0.19041.0"
WINDOWS_RIDS = {"win-x64", "win-arm64"}
APP_ROOT = Path(__file__).resolve().parents[2]
HOST_COMPONENT_ID = "Kanakkupilla.CategoryIconMap"
HOST_SOURCE_PATH = "App/src/Kanakkupilla.UI/Controls/CategoryIconMap.g.cs"


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def require(condition: bool, message: str) -> None:
    if not condition:
        raise ValueError(message)


def nonempty(value: Any, label: str) -> str:
    require(isinstance(value, str) and bool(value.strip()), f"Missing {label}")
    require("\x00" not in value, f"NUL in {label}")
    return value


def path_free(data: bytes, label: str) -> None:
    text = data.decode("utf-8-sig")
    require("/Users/" not in text and "/private/tmp/" not in text,
            f"Workstation path in {label}")
    require(not re.search(r"[A-Za-z]:[\\/]+Users[\\/]", text),
            f"Workstation path in {label}")


def license_terms(value: Any) -> set[str]:
    expression = nonempty(value, "licence expression")
    terms = expression.split(" AND ")
    require(len(terms) == len(set(terms)) and set(terms) <= KNOWN_LICENSES,
            f"Unsupported licence expression: {expression}")
    return set(terms)


def source_license_notice(data: bytes) -> str | None:
    match = re.search(rb"SPDX-License-Identifier:[ \t]*([^\r\n]+)", data[:4096])
    if match is None:
        return None
    return match.group(1).decode("utf-8").strip().removesuffix("-->").removesuffix("*/").strip()


def relative_path(value: Any) -> PurePosixPath:
    text = nonempty(value, "source-relative path")
    path = PurePosixPath(text)
    require(not path.is_absolute() and ".." not in path.parts and "\\" not in text
            and ":" not in text and path.as_posix() == text and text != ".",
            "Source path must be normalized and relative")
    return path


def source_path(base: Path, value: Any) -> Path:
    relative = relative_path(value)
    path = base
    require(base.is_dir() and not base.is_symlink(), "Source snapshot root is not ordinary")
    for part in relative.parts:
        path = path / part
        require(not path.is_symlink(), f"Symlink source input: {relative}")
    require(path.resolve().is_relative_to(base.resolve()), "Source input escapes snapshot")
    return path


def read_source(base: Path, record: dict[str, Any]) -> bytes:
    path = source_path(base, record.get("path"))
    require(path.is_file(), f"Missing ordinary source input: {record.get('path')}")
    require(isinstance(record.get("bytes"), int) and 0 < record["bytes"] <= 64 * 1024 * 1024,
            "Source input length is invalid")
    require(bool(re.fullmatch(r"[0-9a-f]{64}", str(record.get("sha256", "")))),
            "Missing exact source input hash")
    require(path.stat().st_size == record["bytes"], f"Source input length changed: {path}")
    data = path.read_bytes()
    require(len(data) == record["bytes"] and sha256(data) == record["sha256"],
            f"Source input changed: {record['path']}")
    return data


def read_body(base: Path, body: dict[str, Any]) -> bytes:
    relative = PurePosixPath(nonempty(body.get("path"), "body path"))
    require(not relative.is_absolute() and ".." not in relative.parts,
            "Body path must stay inside the source directory")
    require(len(relative.parts) > 1 and relative.parts[0] == "sources",
            "Bodies must be under sources/")
    source = base.joinpath(*relative.parts)
    require(not source.is_symlink(), f"Symlink body: {relative}")
    require(source.resolve().is_relative_to(base.resolve()), "Body escapes source directory")
    data = source.read_bytes()
    require(bool(data), f"Empty body: {relative}")
    require(len(data) == body.get("bytes"), f"Body length mismatch: {relative}")
    require(sha256(data) == body.get("sha256"), f"Body hash mismatch: {relative}")
    path_free(data, str(relative))
    require(body.get("origins"), f"Missing immutable provenance: {relative}")
    for origin in body["origins"]:
        require(isinstance(origin, dict), "Body origin must be an object")
        kind = origin.get("kind")
        if kind == "nuget_package":
            nonempty(origin.get("identity"), "NuGet identity")
            require(str(origin.get("package_url", "")).startswith("https://api.nuget.org/"),
                    "NuGet body requires the official versioned package URL")
            nonempty(origin.get("nuspec_sha256"), "NuGet metadata hash")
            nonempty(origin.get("member"), "NuGet body member")
        elif kind == "upstream_commit":
            require(bool(re.fullmatch(r"[0-9a-f]{40}", str(origin.get("commit", "")))),
                    "Upstream licence requires an exact commit")
            url = nonempty(origin.get("source_url"), "upstream source URL")
            require(origin["commit"] in url, "Source URL must name the exact commit")
        elif kind in {"authored_source", "runtime_pack", "source_component"}:
            nonempty(origin.get("path"), "source-relative origin")
            require(not PurePosixPath(origin["path"]).is_absolute()
                    and ".." not in PurePosixPath(origin["path"]).parts,
                    "Source origin must be relative")
            if kind == "runtime_pack":
                nonempty(origin.get("identity"), "runtime identity")
            if kind == "source_component":
                require(origin.get("sha256") == body["sha256"]
                        and origin.get("bytes") == body["bytes"],
                        "Source-component origin must identify the exact original body")
        else:
            raise ValueError(f"Unknown body origin: {kind}")
    return data


def check_component(component: dict[str, Any], bodies: dict[str, dict[str, Any]]) -> None:
    identity = nonempty(component.get("id"), "component identity")
    profiles = component.get("profiles")
    require(isinstance(profiles, list) and bool(profiles) and len(profiles) == len(set(profiles))
            and set(profiles) <= SUPPORTED_PROFILES, f"Unknown profile: {identity}")
    ids = component.get("body_ids")
    require(isinstance(ids, list) and bool(ids) and len(ids) == len(set(ids)),
            f"Missing or duplicate notice bodies: {identity}")
    require(set(ids) <= set(bodies), f"Unknown notice body: {identity}")
    coverage = component.get("license_body_map")
    require(isinstance(coverage, dict) and bool(coverage), f"Missing licence attribution: {identity}")
    require(set(coverage) <= KNOWN_LICENSES, f"Unknown licence attribution: {identity}")
    for license_id, mapped in coverage.items():
        require(isinstance(mapped, list) and bool(mapped) and set(mapped) <= set(ids),
                f"Missing {license_id} body: {identity}")
    declaration = component.get("license")
    if declaration is not None:
        require(isinstance(declaration, dict), f"Invalid licence metadata: {identity}")
        if declaration.get("type") == "expression":
            require(license_terms(declaration.get("value")) == set(coverage),
                    f"Incomplete declared licence coverage: {identity}")
        else:
            require(declaration == {"type": "file", "value": "LICENSE"}
                    and set(coverage) == {"BSD-3-Clause"}, f"Unknown file licence: {identity}")


def check_assets(arguments: list[str], catalog: dict[str, Any],
                 source_components: list[dict[str, Any]] | None = None) -> None:
    packages = {item["id"]: item for item in catalog["packages"]}
    seen: set[str] = set()
    for argument in arguments:
        profile, separator, filename = argument.partition("=")
        require(bool(separator) and profile in catalog["profiles"] and profile not in seen,
                "Each --assets value must be a distinct known PROFILE=PATH")
        seen.add(profile)
        document = json.loads(Path(filename).read_bytes())
        frameworks = {target.partition("/")[0] for target in document["targets"]}
        reviewed_frameworks = {target.partition("/")[0]
                               for target in catalog["profiles"][profile]["target_frameworks"]}
        require(frameworks == reviewed_frameworks, f"Unreviewed framework family: {profile}")
        if profile == "windows":
            actual_targets = check_windows_targets(list(document["targets"]))
            reviewed_targets = check_windows_targets(catalog["profiles"][profile]["target_frameworks"])
            require(actual_targets == reviewed_targets, "Windows assets full target/RID identity changed")
        actual = {key: item for key, item in document["libraries"].items()
                  if item.get("type") == "package"}
        expected = set(catalog["profiles"][profile]["package_ids"])
        require(set(actual) == expected, f"Unknown or missing resolved package: {profile}")
        for identity, item in actual.items():
            require(item.get("sha512") == packages[identity]["restore_content_sha512"],
                    f"Resolved package content changed: {identity}")

        projects = [identity.rpartition("/")[0] for identity, item in document["libraries"].items()
                    if item.get("type") == "project"
                    and identity.casefold().startswith("innvt.framework.")]
        require(len(projects) == len(set(name.casefold() for name in projects)),
                f"Ambiguous Framework project identities: {profile}")
        if projects or source_components is not None:
            require(source_components is not None,
                    f"Framework source-component manifest is required: {profile}")
            expected_projects = {item["id"] for item in source_components
                                 if profile in item["profiles"]}
            require(set(projects) == expected_projects,
                    f"Unknown or missing Framework source project: {profile}")


def check_windows_targets(values: Any) -> set[str]:
    require(isinstance(values, list) and bool(values)
            and all(isinstance(value, str) for value in values)
            and len(values) == len(set(values)), "Windows target keys must be a nonempty unique list")
    targets = set(values)
    for target in targets:
        framework, separator, rid = target.partition("/")
        require(framework == WINDOWS_TFM and (not separator or rid in WINDOWS_RIDS),
                "Windows requires its declared TFM and admitted win-x64/win-arm64 RID")
    require(WINDOWS_TFM in targets and any(target.startswith(WINDOWS_TFM + "/") for target in targets),
            "Windows requires its base target and an admitted explicit Windows RID target")
    return targets


def check_source_identity(base: Path, identity: dict[str, Any],
                          required: dict[str, bytes]) -> None:
    require(identity.get("status") == "admitted", "Source availability is unresolved")
    nonempty(identity.get("version"), "version-matched source identity")
    path_free(json.dumps(identity).encode(), "source availability")
    nonempty(identity.get("retrieval_instruction"), "recipient source retrieval instruction")
    if identity.get("kind") == "public_immutable_revision":
        commit = identity.get("commit", "")
        require(bool(re.fullmatch(r"[0-9a-f]{40}", str(commit))), "Missing immutable source revision")
        repository = nonempty(identity.get("repository"), "admitted public repository")
        url = nonempty(identity.get("source_url"), "admitted public corresponding source URL")
        require(repository.startswith("https://") and url.startswith(repository.rstrip("/") + "/")
                and commit in url, "Public corresponding source must name its immutable revision")
        # Offline validation binds curated source metadata; it does not verify remote availability.
    elif identity.get("kind") == "distributed_bundle":
        archive_record = identity.get("archive")
        require(isinstance(archive_record, dict), "Missing admitted distributed source archive")
        archive_bytes = read_source(base, archive_record)
        with zipfile.ZipFile(BytesIO(archive_bytes)) as archive:
            members = archive.infolist()
            names = [item.filename for item in members]
            require(len(names) == len(set(name.casefold() for name in names)),
                    "Duplicate or case-ambiguous corresponding source member")
            for item in members:
                relative_path(item.filename.rstrip("/"))
                require(not stat.S_ISLNK(item.external_attr >> 16), "Symlink in source archive")
            for path, data in required.items():
                require(path in names, f"Covered source missing from archive: {path}")
                item = archive.getinfo(path)
                require(item.file_size == len(data) and archive.read(item) == data,
                        f"Corresponding source archive differs: {path}")
    else:
        raise ValueError("Unknown corresponding source availability form")


def check_file_records(component: dict[str, Any], capture: Any) -> list[dict[str, Any]]:
    records = component.get("source_files")
    require(isinstance(records, list) and bool(records), "Missing covered source file inventory")
    names = [record["path"] for record in records]
    require(len(names) == len(set(names)), "Duplicate source file record")
    for record in records:
        source = capture(record)
        terms = license_terms(record.get("license"))
        require(terms <= license_terms(component["license"]["value"]),
                "Per-file licence is not covered")
        evidence = capture(record["license_evidence"])
        require(source_license_notice(evidence) == record["license"],
                "Original per-file licence metadata changed")
        own_notice = source_license_notice(source)
        require(own_notice is None or own_notice == record["license"],
                "Covered source header contradicts its declared per-file licence")
        nonempty(record.get("origin"), "original source derivation")
    provenance = component.get("provenance_inputs")
    require(isinstance(provenance, list) and bool(provenance), "Missing source provenance inputs")
    for record in provenance:
        capture(record)
    return records


def load_source_components(path: Path, bodies: dict[str, dict[str, Any]],
                           data: dict[str, bytes],
                           profiles: set[str] | None = None) -> dict[str, Any]:
    profiles = PRODUCTION_PROFILES if profiles is None else profiles
    raw = path.read_bytes()
    path_free(raw, "source-component manifest")
    manifest = json.loads(raw)
    require(manifest.get("schema_version") == 1, "Unsupported source-component schema")
    require(manifest.get("status") == "admitted_source_snapshot",
            "Source-component manifest is planned or unresolved")
    snapshot = source_path(path.parent, manifest.get("snapshot_root"))
    require(snapshot.is_dir(), "Missing admitted source snapshot")
    required: dict[str, bytes] = {}

    def capture(record: dict[str, Any]) -> bytes:
        require(str(record.get("path", "")).startswith("Framework/"),
                "Framework source identity cannot claim App source inputs")
        content = read_source(snapshot, record)
        name = record["path"]
        require(name not in required or required[name] == content,
                f"Conflicting source identity: {name}")
        required[name] = content
        return content

    build_inputs = manifest.get("build_inputs")
    require(isinstance(build_inputs, list) and bool(build_inputs),
            "Missing admitted source build/configuration inputs")
    for record in build_inputs:
        capture(record)

    for body in manifest.get("bodies", []):
        identity = nonempty(body.get("id"), "source body identity")
        require(identity not in bodies and body.get("sha256") not in
                {item["sha256"] for item in bodies.values()},
                "Source body must reuse an existing identical body ID")
        content = read_body(path.parent, body)
        require(body.get("origins") and all(origin.get("kind") == "source_component"
                                           for origin in body["origins"]),
                "Source body requires exact original source-component provenance")
        for origin in body["origins"]:
            require(str(origin.get("path", "")).startswith(("Framework/", "App/")),
                    "Unknown source notice origin scope")
            original = capture(origin) if origin["path"].startswith("Framework/") else read_source(snapshot, origin)
            require(original == content, "Original source notice body changed")
        bodies[identity], data[identity] = body, content

    components = manifest.get("components")
    require(isinstance(components, list) and bool(components), "Missing source components")
    ids = [nonempty(item.get("id"), "Framework project identity") for item in components]
    require(all(name.startswith("Innvt.Framework.") for name in ids)
            and len(ids) == len(set(name.casefold() for name in ids)),
            "Unknown or ambiguous source component identity")
    for component in components:
        check_component(component, bodies)
        project = ET.fromstring(capture(component["project"]))
        require(project.findtext("./PropertyGroup/AssemblyName") == component["id"],
                "Source project identity does not match")
        declared = component.get("license")
        require(isinstance(declared, dict) and declared.get("type") == "expression"
                and project.findtext("./PropertyGroup/PackageLicenseExpression") == declared.get("value"),
                "Source project licence declaration changed")
        references = [PurePosixPath(item.attrib["Include"]).stem
                      for item in project.findall("./ItemGroup/ProjectReference")]
        require(set(references) == set(component["reference_ids"])
                and set(references) <= set(ids), "Source project reference coverage changed")
        records = check_file_records(component, capture)
        names = [record["path"] for record in records]
        project_dir = source_path(snapshot, component["project"]["path"]).parent
        actual = set()
        for file in project_dir.rglob("*"):
            require(not file.is_symlink(), "Symlink in project source snapshot")
            if file.suffix in {".cs", ".axaml", ".c", ".h"} and not {"obj", "bin"}.intersection(
                    file.relative_to(project_dir).parts):
                actual.add(file.relative_to(snapshot).as_posix())
        require(set(names) == actual, "Missing or unexpected project source file")
    owned = load_owned_package_sources(manifest, bodies, data, capture, path.parent, profiles)
    check_source_identity(path.parent, manifest.get("source_identity", {}), required)

    host_components = manifest.get("host_components")
    require(isinstance(host_components, list) and bool(host_components),
            "Missing registered App covered-source components")
    host_ids = [item["id"] for item in host_components]
    require(HOST_COMPONENT_ID in host_ids and len(host_ids) == len(set(host_ids)),
            "Missing or duplicate registered App covered-source component")
    for component in host_components:
        require(component["id"].startswith("Kanakkupilla."), "Unknown host source identity")
        check_component(component, bodies)
        host_required: dict[str, bytes] = {}

        def host_capture(record: dict[str, Any]) -> bytes:
            require(str(record.get("path", "")).startswith("App/"),
                    "App source identity cannot claim Framework source inputs")
            content = read_source(snapshot, record)
            name = record["path"]
            require(name not in host_required or host_required[name] == content,
                    "Conflicting host source identity")
            host_required[name] = content
            return content

        for identity in component["body_ids"]:
            for origin in bodies[identity]["origins"]:
                if origin.get("kind") == "source_component" and origin["path"].startswith("App/"):
                    require(host_capture(origin) == data[identity], "Original App source notice changed")
        records = check_file_records(component, host_capture)
        if component["id"] == HOST_COMPONENT_ID:
            require(set(component["profiles"]) == profiles
                    and {record["path"] for record in records} == {HOST_SOURCE_PATH},
                    "Registered CategoryIconMap source/profile coverage is incomplete")
            local = source_path(APP_ROOT, PurePosixPath(HOST_SOURCE_PATH).relative_to("App").as_posix())
            require(local.is_file()
                    and local.read_bytes() == host_required[HOST_SOURCE_PATH],
                    "Current App covered source differs from admitted snapshot")
        check_source_identity(path.parent, component.get("source_identity", {}), host_required)
    return {"manifest_sha256": sha256(raw), "source_identity": manifest["source_identity"],
            "components": components, "host_components": host_components,
            "bodies": manifest.get("bodies", []), "owned_package_sources": owned}


def owned_core_identity(identity: str) -> bool:
    package, separator, version = identity.partition("/")
    return bool(separator) and package.casefold() == OWNED_CORE_ID.casefold() and "-innvt." in version


def load_owned_package_sources(manifest: dict[str, Any], bodies: dict[str, dict[str, Any]],
                               data: dict[str, bytes], capture: Any, base: Path,
                               profiles: set[str]) -> list[dict[str, Any]]:
    associations = manifest.get("owned_package_sources", [])
    require(isinstance(associations, list), "Owned package source associations must be a list")
    ids = [item["id"] for item in associations]
    require(len(ids) == len(set(name.casefold() for name in ids)),
            "Duplicate owned package source association")
    for item in associations:
        package, separator, version = item["id"].partition("/")
        require(separator == "/" and package == OWNED_CORE_ID and owned_core_identity(item["id"])
                and item.get("package_id") == package and item.get("package_version") == version,
                "Unknown owned package source identity")
        check_component(item, bodies)
        require(set(item["profiles"]) <= profiles, "Owned source has an unadmitted profile")
        require(item.get("license") == {"type": "expression", "value": "Apache-2.0"},
                "Owned Core must preserve its original Apache licence")
        required: dict[str, bytes] = {}

        def owned_capture(record: dict[str, Any]) -> bytes:
            content = capture(record)
            required[record["path"]] = content
            return content

        expected_paths = {"project": OWNED_CORE_ROOT + "SQLitePCLRaw.core.csproj",
                          "build_properties": OWNED_CORE_ROOT + "Directory.Build.props",
                          "version_input": "Framework/eng/Versions.props",
                          "public_key": OWNED_CORE_ROOT + "SQLitePCLRaw.core.PublicKey.snk",
                          "license_record": OWNED_CORE_ROOT + "LICENSE.TXT",
                          "notice_record": OWNED_CORE_ROOT + "NOTICE.TXT"}
        for field, expected in expected_paths.items():
            require(item[field]["path"] == expected, "Owned Core source role/path mismatch")
        project = ET.fromstring(owned_capture(item["project"]))
        props = ET.fromstring(owned_capture(item["build_properties"]))
        versions = ET.fromstring(owned_capture(item["version_input"]))
        require(project.findtext("./PropertyGroup/PackageLicenseExpression") == "Apache-2.0"
                and props.findtext("./PropertyGroup/AssemblyName") == OWNED_CORE_ID
                and props.findtext("./PropertyGroup/PackageId") == "$(AssemblyName)"
                and props.findtext("./PropertyGroup/Version") == "$(InnvtSqliteCorePackageVersion)"
                and props.findtext("./PropertyGroup/PackageVersion") == "$(Version)"
                and versions.findtext("./PropertyGroup/InnvtSqliteCorePackageVersion") == version,
                "Owned package version/project source changed")
        require(props.findtext("./PropertyGroup/AssemblyVersion") == "$(InnvtSqliteCoreAssemblyVersion)"
                and versions.findtext("./PropertyGroup/InnvtSqliteCoreAssemblyVersion") == item["assembly_version"],
                "Owned assembly version source changed")
        for name, expected in {"ImportDirectoryPackagesProps": "false",
                               "ManagePackageVersionsCentrally": "false",
                               "EnableDefaultCompileItems": "false", "SignAssembly": "true",
                               "PublicSign": "true"}.items():
            require(props.findtext("./PropertyGroup/" + name) == expected,
                    "Owned Core isolation/public-sign declaration changed")
        require(props.findtext("./PropertyGroup/AssemblyOriginatorKeyFile")
                == "$(MSBuildThisFileDirectory)SQLitePCLRaw.core.PublicKey.snk",
                "Owned Core public-key role changed")
        imports = [node.get("Project") for node in props.findall("./Import")]
        require(imports == ["$(MSBuildThisFileDirectory)../../eng/Versions.props",
                            "$(MSBuildThisFileDirectory)../../eng/BuildOutputs.props"],
                "Owned isolated imports changed; do not evaluate arbitrary MSBuild")
        for record in item["build_inputs"]:
            owned_capture(record)
        require({record["path"] for record in item["build_inputs"]}
                == {"Framework/eng/BuildOutputs.props", OWNED_CORE_ROOT + "NuGet.config"},
                "Missing owned isolated output/feed configuration")
        key = owned_capture(item["public_key"])
        require(len(key) == 160 and struct.unpack_from("<III", key) == (0x2400, 0x8004, 148)
                and struct.unpack_from("<BBHI", key, 12) == (6, 2, 0, 0x2400)
                and struct.unpack_from("<III", key, 20) == (0x31415352, 1024, 65537)
                and item.get("public_key_metadata")
                == {"kind": "strong_name_public_key", "bits": 1024, "exponent": 65537,
                    "publisher_authentication": False},
                "Owned key must be the admitted public-only metadata, not a private credential")
        for field in ("license_record", "notice_record"):
            record = item[field]
            identity = "body-" + record["sha256"]
            require(identity in item["body_ids"] and identity in data
                    and owned_capture(record) == data[identity], "Original owned licence/NOTICE changed")
        require("body-" + item["license_record"]["sha256"] in item["license_body_map"]["Apache-2.0"],
                "Original owned Apache body mapping is missing")
        records = check_file_records(item, owned_capture)
        declared = [node.get("Include") for node in project.findall("./ItemGroup/Compile")]
        declared += [node.get("Include") for node in project.findall("./ItemGroup/EmbeddedResource")]
        require(bool(declared) and len(declared) == len(set(declared)), "Owned compile inputs are ambiguous")
        for name in declared:
            relative_path(name)
            require("$(" not in name and not any(character in name for character in "*?;"),
                    "Owned compile inputs require literal reviewed paths")
        require({record["path"] for record in records} == {OWNED_CORE_ROOT + name for name in declared},
                "Owned explicit compile/resource inventory is incomplete")
        require(any(record["path"] == OWNED_CORE_ROOT + "PROVENANCE.md"
                    for record in item["provenance_inputs"]), "Missing original owned modification provenance")
        availability = item.get("source_identity", {})
        require(availability.get("version") == version, "Owned corresponding source is not version-matched")
        check_source_identity(base, availability, required)
    return associations


def check_owned_package_links(packages: list[dict[str, Any]],
                              source: dict[str, Any] | None) -> None:
    expected = {item["id"]: item for item in packages if owned_core_identity(item["id"])}
    associations = [] if source is None else source["owned_package_sources"]
    actual = {item["id"]: item for item in associations}
    require(set(actual) == set(expected), "Owned Core package/source association is missing or conflicting")
    for identity, association in actual.items():
        package = expected[identity]
        require(set(association["profiles"]) == set(package["profiles"])
                and association["license"] == package["license"]
                and set(association["body_ids"]) <= set(package["body_ids"]),
                "Owned package/source profiles, licence or original bodies conflict")


def generate(catalog_path: Path, assets: list[str],
             source_manifest: Path | None = None) -> tuple[bytes, bytes]:
    local_source = APP_ROOT.joinpath(*PurePosixPath(HOST_SOURCE_PATH).parts[1:])
    require(source_manifest is not None or not (local_source.exists() or local_source.is_symlink()),
            "Registered App covered source requires a source-component manifest")
    raw = catalog_path.read_bytes()
    path_free(raw, "catalog")
    catalog = json.loads(raw)
    require(catalog.get("schema_version") == 1, "Unsupported catalogue schema")
    profiles = set(catalog.get("profiles", {}))
    require(PRODUCTION_PROFILES <= profiles <= SUPPORTED_PROFILES,
            "Catalogue must retain all three baseline profiles and only optional Windows")
    require(not profiles.intersection(catalog.get("unproduced_profiles", [])),
            "An admitted profile cannot also be unproduced")
    if "windows" in profiles:
        require(source_manifest is not None and any(value.startswith("windows=") for value in assets),
                "Windows requires an admitted source manifest and actual Windows assets")
        details = catalog["profiles"]["windows"]
        require(bool(details.get("target_frameworks")) and bool(details.get("package_ids")),
                "Windows requires its own nonempty reviewed graph")
        check_windows_targets(details["target_frameworks"])
    bodies = {item["id"]: item for item in catalog["bodies"]}
    require(len(bodies) == len(catalog["bodies"]), "Duplicate body ID")
    hashes = [item["sha256"] for item in bodies.values()]
    require(len(hashes) == len(set(hashes)), "Identical full bodies must be deduplicated")
    data = {key: read_body(catalog_path.parent, body) for key, body in bodies.items()}
    application = catalog.get("application_body_id")
    require(application in bodies and "application_license" in bodies[application]["roles"],
            "Missing separate application licence")
    packages = catalog["packages"]
    ids = [item["id"] for item in packages]
    require(len(ids) == len(set(ids)), "Duplicate package identity")
    for package in packages:
        require(package.get("license") is not None, f"Unknown package licence: {package['id']}")
        require(bool(re.fullmatch(r"[0-9a-f]{64}", str(package.get("nuspec_sha256", "")))),
                f"Missing reviewed package metadata: {package['id']}")
        nonempty(package.get("restore_content_sha512"), "resolved package content hash")
    for component in catalog["supplemental_components"]:
        nonempty(component.get("description"), "supplemental component attribution")
    source = load_source_components(source_manifest, bodies, data, profiles) if source_manifest else None
    check_owned_package_links(packages, source)
    components = packages + catalog["supplemental_components"]
    if source is not None:
        components += source["components"] + source["host_components"]
    require(len({item["id"] for item in components}) == len(components), "Duplicate component identity")
    for component in components:
        check_component(component, bodies)
        require(set(component["profiles"]) <= profiles, "Component names an unadmitted profile")
    for profile, details in catalog["profiles"].items():
        require(details.get("status") == "actual_restored_production_graph",
                f"Unreviewed production graph: {profile}")
        expected = details["package_ids"]
        actual = sorted(item["id"] for item in packages if profile in item["profiles"])
        require(expected == sorted(set(expected)) and expected == actual,
                f"Incomplete package/profile coverage: {profile}")
    referenced = {application} | {key for item in components for key in item["body_ids"]}
    require(referenced == set(bodies), "Unused or missing attribution body")
    check_assets(assets, catalog, source["components"] if source is not None else None)

    coverage = b"" if "windows" not in profiles else b"This notice also covers the separately reviewed Windows graph listed below.\n"
    unproduced = (b"Windows, Linux and other unproduced RID profiles need their own graph and\n"
                  if "windows" not in profiles else
                  b"Linux and other unproduced RID profiles need their own graph and\n")
    chunks = [b"Kanakkupilla application and third-party licences\n"
              b"\nAPPLICATION LICENCE\n===================\n", data[application],
              b"\n\nTHIRD-PARTY COMPONENT MAPPINGS\n==============================\n"
              b"This reviewed notice set covers the restored Android, iOS simulator and\n"
              b"native macOS production graphs listed below. A resolved package may contain\n"
              b"assets for other platforms; that does not claim they are shipped here.\n"
              + unproduced +
              b"attribution review before distribution. Full vendor notices retain their\n"
              b"original text, including alternatives and components within those notices.\n\n", coverage]
    application_start = len(chunks[0])
    ranges: list[dict[str, Any]] = [{"body_id": application, "start_byte": application_start,
                                    "end_byte_exclusive": application_start + len(data[application]),
                                    "sha256": bodies[application]["sha256"]}]
    for item in sorted(components, key=lambda value: value["id"]):
        text = f"Component: {item['id']}\nProfiles: {', '.join(sorted(item['profiles']))}\n"
        if source is not None and item in source["components"] + source["host_components"]:
            text += "Source component: admitted corresponding-source snapshot; not a NuGet package.\n"
        if source is not None and any(link["id"] == item["id"] for link in source["owned_package_sources"]):
            text += "Owned package: exact package-to-source attribution; public signing is not publisher authentication.\n"
        if item.get("copyright_metadata"):
            text += f"Package copyright metadata: {item['copyright_metadata']}\n"
        if item.get("license"):
            category = "source" if source is not None and item in source["components"] + source["host_components"] else "package"
            text += f"Declared {category} licence: {item['license']['value']}\n"
        if item.get("description"):
            text += f"Attribution: {item['description']}\n"
        text += "Full bodies: " + ", ".join(sorted(item["body_ids"])) + "\n\n"
        chunks.append(text.encode("utf-8"))
    if source is not None:
        text = ("CORRESPONDING FRAMEWORK SOURCE\n"
                + source["source_identity"]["retrieval_instruction"] + "\n"
                + "Source version: " + source["source_identity"]["version"] + "\n\n")
        chunks.append(text.encode("utf-8"))
        for component in source["owned_package_sources"]:
            chunks.append(("CORRESPONDING OWNED PACKAGE SOURCE " + component["id"] + "\n"
                           + component["source_identity"]["retrieval_instruction"] + "\n"
                           + "Source version: " + component["source_identity"]["version"] + "\n\n").encode("utf-8"))
        for component in source["host_components"]:
            chunks.append(("CORRESPONDING APP SOURCE " + component["id"] + "\n"
                           + component["source_identity"]["retrieval_instruction"] + "\n"
                           + "Source version: " + component["source_identity"]["version"]
                           + "\n\n").encode("utf-8"))
    for key, body in sorted(bodies.items()):
        if key == application:
            continue
        heading = f"FULL BODY {key}\n{body['title']}\nSHA-256: {body['sha256']}\n\n"
        chunks.append(heading.encode("utf-8"))
        start = sum(map(len, chunks))
        chunks.append(data[key])
        ranges.append({"body_id": key, "start_byte": start,
                       "end_byte_exclusive": start + len(data[key]), "sha256": body["sha256"]})
        chunks.append(b"\n\nEND FULL BODY\n\n")
    notice = b"".join(chunks)
    path_free(notice, NOTICE_NAME)
    provenance = {
        "schema_version": 1, "catalog_sha256": sha256(raw),
        "notice": {"filename": NOTICE_NAME, "bytes": len(notice), "sha256": sha256(notice)},
        "profiles": catalog["profiles"], "unproduced_profiles": catalog["unproduced_profiles"],
        "packages": packages, "supplemental_components": catalog["supplemental_components"],
        "application_body_id": application, "bodies": catalog["bodies"], "body_ranges": ranges,
    }
    if source is not None:
        provenance["source_components"] = source
    encoded = (json.dumps(provenance, sort_keys=True, indent=2, ensure_ascii=False) + "\n").encode("utf-8")
    path_free(encoded, PROVENANCE_NAME)
    return notice, encoded


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    default_catalog = APP_ROOT / "packaging/licenses/catalog.json"
    parser.add_argument("--catalog", type=Path, default=default_catalog)
    parser.add_argument("--output-directory", type=Path)
    parser.add_argument("--assets", action="append", default=[], metavar="PROFILE=PATH")
    parser.add_argument("--source-components", type=Path,
                        help="Require an admitted Framework source/availability manifest")
    parser.add_argument("--check", action="store_true", help="Require exact checked-in output bytes")
    args = parser.parse_args()
    try:
        notice, provenance = generate(args.catalog, args.assets, args.source_components)
        output = args.output_directory or args.catalog.parent
        for filename, data in [(NOTICE_NAME, notice), (PROVENANCE_NAME, provenance)]:
            path = output / filename
            if args.check:
                require(path.read_bytes() == data, f"Stale generated output: {filename}")
            else:
                output.mkdir(parents=True, exist_ok=True)
                path.write_bytes(data)
        print("Dependency notices are current." if args.check else "Authored deterministic dependency notices.")
        return 0
    except (ValueError, KeyError, TypeError, OSError, ET.ParseError, zipfile.BadZipFile) as error:
        print(f"Dependency notice generation failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
