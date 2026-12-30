"""Source fixtures for the one notice generator; no release graph or rights claim."""

import copy
import hashlib
import importlib.util
import json
import struct
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile


APP_ROOT = Path(__file__).resolve().parents[3]
GENERATOR = APP_ROOT / "scripts/release/generate-dependency-notices.py"


class DependencyNoticeSourceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        spec = importlib.util.spec_from_file_location("dependency_notice_source_fixture", GENERATOR)
        cls.generator = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(cls.generator)

    def setUp(self):
        temporary = tempfile.TemporaryDirectory(prefix="notice-source-fixture-")
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.base = self.root / "licenses"
        self.base.mkdir()
        self.app = self.root / "App"
        self.app.mkdir()
        patcher = patch.object(self.generator, "APP_ROOT", self.app)
        patcher.start()
        self.addCleanup(patcher.stop)
        self.catalog_path = self.base / "catalog.json"
        self.manifest_path = self.base / "shared-source-components.json"
        self.snapshot = self.base / "snapshot"
        self.snapshot.mkdir()
        self.mit = self.body("sources/mit.txt", b"Unchanged fixture MIT notice.\n")
        self.mit["roles"] = ["application_license"]
        self.catalog = {
            "schema_version": 1, "application_body_id": self.mit["id"],
            "bodies": [self.mit], "packages": [], "supplemental_components": [],
            "profiles": {name: {"status": "actual_restored_production_graph",
                                  "target_frameworks": ["net10.0"], "package_ids": []}
                         for name in ("android", "ios", "macos")},
            "unproduced_profiles": [],
        }
        self.write_json(self.catalog_path, self.catalog)

    @staticmethod
    def write_json(path, value):
        path.write_text(json.dumps(value), encoding="utf-8")

    @staticmethod
    def record(base, relative, content):
        path = base / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content)
        return {"path": relative, "bytes": len(content),
                "sha256": hashlib.sha256(content).hexdigest()}

    def body(self, relative, content):
        record = self.record(self.base, relative, content)
        return {"id": "body-" + record["sha256"], **record, "title": "Fixture original",
                "roles": ["license"],
                "origins": [{"kind": "authored_source", "path": "fixture/LICENSE"}]}

    def assets(self, *projects):
        path = self.root / "project.assets.json"
        self.write_json(path, {"targets": {"net10.0": {}},
                               "libraries": {name + "/1.0.0": {"type": "project"}
                                             for name in projects}})
        return ["android=" + str(path)]

    def ready_manifest(self):
        project = self.record(self.snapshot, "Framework/src/Fixture/Fixture.csproj", b"""
<Project><PropertyGroup><AssemblyName>Innvt.Framework.Fixture</AssemblyName>
<PackageLicenseExpression>MIT AND MPL-2.0</PackageLicenseExpression>
</PropertyGroup></Project>""")
        source = self.record(self.snapshot, "Framework/src/Fixture/Fixture.cs",
                             b"// SPDX-License-Identifier: MPL-2.0\nnamespace Fixture;\n")
        source.update(license="MPL-2.0", license_evidence=copy.deepcopy(source),
                      origin="Fixture covered source, not a production extraction")
        provenance = self.record(self.snapshot, "Framework/PROVENANCE.md",
                                 b"Fixture source and original notices.\n")
        build_input = self.record(self.snapshot, "Framework/Directory.Build.props",
                                  b"<Project><PropertyGroup><Version>fixture-1</Version></PropertyGroup></Project>")
        mpl_content = b"Unchanged fixture MPL notice.\n"
        mpl_source = self.record(self.snapshot, "Framework/LICENSES/MPL-2.0.txt", mpl_content)
        mpl = self.body("sources/mpl.txt", mpl_content)
        mpl["origins"] = [{"kind": "source_component", **mpl_source}]
        host = self.record(self.snapshot, "App/src/Kanakkupilla.UI/Controls/CategoryIconMap.g.cs",
                           b"// SPDX-License-Identifier: MPL-2.0 AND MIT\n"
                           b"namespace Fixture; internal static class CategoryIconMap {}\n")
        host.update(license="MPL-2.0 AND MIT", license_evidence=copy.deepcopy(host),
                    origin="Fixture generated covered file; no actual category output claim")
        local = self.app / "src/Kanakkupilla.UI/Controls/CategoryIconMap.g.cs"
        local.parent.mkdir(parents=True)
        local.write_bytes((self.snapshot / host["path"]).read_bytes())
        host_provenance = self.record(self.snapshot, "App/PROVENANCE.md",
                                      b"Fixture App source and original notices.\n")
        component = {
            "id": "Innvt.Framework.Fixture", "profiles": ["android", "ios", "macos"],
            "license": {"type": "expression", "value": "MIT AND MPL-2.0"},
            "body_ids": [self.mit["id"], mpl["id"]],
            "license_body_map": {"MIT": [self.mit["id"]], "MPL-2.0": [mpl["id"]]},
            "project": project, "reference_ids": [], "source_files": [source],
            "provenance_inputs": [provenance],
        }
        host_component = {key: copy.deepcopy(component[key]) for key in
                          ("profiles", "license", "body_ids", "license_body_map")}
        host_component.update(id="Kanakkupilla.CategoryIconMap", source_files=[host],
                              provenance_inputs=[host_provenance])
        archive = self.base / "source.zip"
        with zipfile.ZipFile(archive, "w") as output:
            for path in sorted(self.snapshot.rglob("*")):
                if path.is_file():
                    output.write(path, path.relative_to(self.snapshot).as_posix())
        archive_bytes = archive.read_bytes()
        availability = {"status": "admitted", "kind": "distributed_bundle", "version": "fixture-1",
                        "retrieval_instruction": "Source archive included in this fixture only.",
                        "archive": {"path": "source.zip", "bytes": len(archive_bytes),
                                    "sha256": hashlib.sha256(archive_bytes).hexdigest()}}
        host_component["source_identity"] = copy.deepcopy(availability)
        return {"schema_version": 1, "status": "admitted_source_snapshot", "snapshot_root": "snapshot",
                "source_identity": availability, "build_inputs": [build_input],
                "bodies": [mpl], "components": [component],
                "host_components": [host_component]}

    def generate(self, manifest, projects=("Innvt.Framework.Fixture",)):
        self.write_json(self.manifest_path, manifest)
        return self.generator.generate(self.catalog_path, self.assets(*projects), self.manifest_path)

    def test_legacy_package_only_mode_keeps_original_bodies_and_profile_evidence(self):
        notice, encoded = self.generator.generate(self.catalog_path, self.assets())
        provenance = json.loads(encoded)
        self.assertEqual(self.catalog["profiles"], provenance["profiles"])
        self.assertNotIn("source_components", provenance)
        self.assertEqual(1, notice.count((self.base / "sources/mit.txt").read_bytes()))
        self.assertNotIn(b"CORRESPONDING FRAMEWORK SOURCE", notice)

    def test_original_workstation_path_guards_remain_active(self):
        for content in (b"/Users/person/source", b"/private/tmp/source", br"C:\Users\person\source"):
            with self.subTest(content=content), self.assertRaisesRegex(ValueError, "Workstation path"):
                self.generator.path_free(content, "fixture")

    def test_source_option_cannot_be_omitted_for_framework_projects(self):
        with self.assertRaisesRegex(ValueError, "manifest is required"):
            self.generator.generate(self.catalog_path, self.assets("Innvt.Framework.Fixture"))

    def test_source_option_cannot_be_omitted_for_registered_local_covered_file(self):
        self.ready_manifest()
        with self.assertRaisesRegex(ValueError, "App covered source requires"):
            self.generator.generate(self.catalog_path, self.assets())

    def test_ready_bundle_includes_exact_originals_and_both_source_groups(self):
        manifest = self.ready_manifest()
        notice, encoded = self.generate(manifest)
        provenance = json.loads(encoded)
        self.assertEqual(["Kanakkupilla.CategoryIconMap"],
                         [item["id"] for item in provenance["source_components"]["host_components"]])
        self.assertIn(b"Declared source licence: MIT AND MPL-2.0", notice)
        self.assertEqual(1, notice.count((self.base / "sources/mpl.txt").read_bytes()))
        self.assertEqual(self.catalog, json.loads(self.catalog_path.read_bytes()))

    def test_unicode_30_mixed_source_retains_original_grants_and_refuses_unbound_body(self):
        manifest = self.ready_manifest()
        # This fixture has no owned package; retain the existing refresh helper contract.
        manifest["owned_package_sources"] = []
        component = manifest["components"][0]
        expression = "MIT AND MPL-2.0 AND Apache-2.0 AND Unicode-3.0"
        project = component["project"]
        project_body = (self.snapshot / project["path"]).read_bytes().replace(
            b"MIT AND MPL-2.0", expression.encode("ascii"))
        component["project"] = self.record(self.snapshot, project["path"], project_body)
        source = component["source_files"][0]
        source_record = self.record(
            self.snapshot, source["path"],
            b"// SPDX-License-Identifier: MPL-2.0 AND Unicode-3.0\nnamespace Fixture;\n")
        source.update(source_record, license="MPL-2.0 AND Unicode-3.0",
                      license_evidence=copy.deepcopy(source_record))
        component["license"]["value"] = expression
        # Synthetic originals exercise exact body/source joins, not a release graph.
        grants = {}
        for identifier, content in (
                ("Apache-2.0", b"Synthetic original Apache source-fixture grant.\n"),
                ("Unicode-3.0", b"Synthetic original Unicode source-fixture grant.\n")):
            original = self.record(self.snapshot, "Framework/LICENSES/" + identifier + ".txt", content)
            body = self.body("sources/" + identifier + ".txt", content)
            body["origins"] = [{"kind": "source_component", **original}]
            manifest["bodies"].append(body)
            component["body_ids"].append(body["id"])
            component["license_body_map"][identifier] = [body["id"]]
            grants[identifier] = (body, content)
        host_before = copy.deepcopy(manifest["host_components"][0])
        self.refresh_source_bundle(manifest)
        notice, encoded = self.generate(manifest)
        source_component = json.loads(encoded)["source_components"]["components"][0]
        self.assertIn(("Declared source licence: " + expression).encode("ascii"), notice)
        self.assertEqual(component["license_body_map"], source_component["license_body_map"])
        for body, content in grants.values():
            self.assertEqual(1, notice.count(content))
            self.assertIn(body["id"], source_component["body_ids"])
        # Only archive identity changes for the original MIT/MPL host group.
        host_before["source_identity"] = copy.deepcopy(manifest["host_components"][0]["source_identity"])
        self.assertEqual(host_before, manifest["host_components"][0])
        unicode_id = grants["Unicode-3.0"][0]["id"]
        for mutation in ("mapping", "body", "hash"):
            broken = copy.deepcopy(manifest)
            if mutation == "mapping":
                del broken["components"][0]["license_body_map"]["Unicode-3.0"]
            elif mutation == "body":
                broken["bodies"] = [body for body in broken["bodies"] if body["id"] != unicode_id]
            else:
                body = next(body for body in broken["bodies"] if body["id"] == unicode_id)
                body["sha256"] = "0" * 64
            with self.subTest(mutation=mutation), self.assertRaises(ValueError):
                self.generate(broken)

    def test_public_revision_forms_are_separate_explicit_group_operands(self):
        manifest = self.ready_manifest()
        for group, owner in ((manifest, "framework-fixture"),
                             (manifest["host_components"][0], "app-fixture")):
            revision = "f" * 40
            group["source_identity"] = {
                "status": "admitted", "kind": "public_immutable_revision", "version": "fixture-1",
                "repository": "https://github.com/example/" + owner,
                "commit": revision, "source_url": "https://github.com/example/" + owner + "/tree/" + revision,
                "retrieval_instruction": "Synthetic source fixture URL; no production publication claim."}
        _, encoded = self.generate(manifest)
        self.assertNotEqual(json.loads(encoded)["source_components"]["source_identity"]["repository"],
                            manifest["host_components"][0]["source_identity"]["repository"])

    def test_planned_or_unavailable_source_never_emits_ready_coverage(self):
        manifest = self.ready_manifest()
        for field in ("status", "source_identity"):
            broken = copy.deepcopy(manifest)
            broken[field] = "planned_unresolved" if field == "status" else {"status": "unresolved"}
            with self.subTest(field=field), self.assertRaises(ValueError):
                self.generate(broken)

    def test_unknown_case_variant_missing_or_duplicate_framework_projects_fail(self):
        manifest = self.ready_manifest()
        for projects in ((), ("Innvt.Framework.Unknown",), ("innvt.framework.fixture",),
                         ("Innvt.Framework.Fixture", "innvt.framework.fixture")):
            with self.subTest(projects=projects), self.assertRaises(ValueError):
                self.generate(manifest, projects)

    def test_incomplete_mixed_license_map_and_unsupported_expression_fail(self):
        manifest = self.ready_manifest()
        for expression in ("MIT OR MPL-2.0", "MIT AND Unknown", "MIT AND MIT"):
            broken = copy.deepcopy(manifest)
            broken["components"][0]["license"]["value"] = expression
            with self.subTest(expression=expression), self.assertRaises(ValueError):
                self.generate(broken)
        del manifest["components"][0]["license_body_map"]["MPL-2.0"]
        with self.assertRaises(ValueError):
            self.generate(manifest)

    def test_changed_original_body_source_file_or_source_expression_fail(self):
        original = self.ready_manifest()
        for mutation in ("body", "source", "licence", "escape"):
            manifest = copy.deepcopy(original)
            if mutation == "body":
                manifest["bodies"][0]["sha256"] = "0" * 64
            elif mutation == "source":
                manifest["components"][0]["source_files"][0]["sha256"] = "0" * 64
            elif mutation == "licence":
                manifest["components"][0]["source_files"][0]["license"] = "MIT"
            else:
                manifest["components"][0]["project"]["path"] = "../outside.csproj"
            with self.subTest(mutation=mutation), self.assertRaises(ValueError):
                self.generate(manifest)

    def test_project_census_rejects_an_unregistered_extra_source(self):
        manifest = self.ready_manifest()
        (self.snapshot / "Framework/src/Fixture/Omitted.cs").write_text("// SPDX-License-Identifier: MIT\n")
        with self.assertRaisesRegex(ValueError, "project source file"):
            self.generate(manifest)

    def test_missing_empty_or_profile_incomplete_registered_host_group_fails(self):
        original = self.ready_manifest()
        for mutation in ("missing", "empty", "profile", "availability"):
            manifest = copy.deepcopy(original)
            if mutation == "missing":
                manifest["host_components"] = []
            elif mutation == "empty":
                manifest["host_components"][0]["source_files"] = []
            elif mutation == "profile":
                manifest["host_components"][0]["profiles"] = ["android"]
            else:
                manifest["host_components"][0]["source_identity"] = {"status": "unresolved"}
            with self.subTest(mutation=mutation), self.assertRaises(ValueError):
                self.generate(manifest)

    def test_changed_local_consumer_cannot_use_a_stale_source_snapshot(self):
        manifest = self.ready_manifest()
        (self.app / "src/Kanakkupilla.UI/Controls/CategoryIconMap.g.cs").write_text("changed\n")
        with self.assertRaisesRegex(ValueError, "Current App covered source differs"):
            self.generate(manifest)

    def test_app_revision_cannot_claim_framework_provenance(self):
        manifest = self.ready_manifest()
        manifest["host_components"][0]["provenance_inputs"] = copy.deepcopy(
            manifest["components"][0]["provenance_inputs"])
        with self.assertRaisesRegex(ValueError, "App source identity cannot claim Framework"):
            self.generate(manifest)

    def test_source_expression_cannot_drop_an_or_suffix(self):
        manifest = self.ready_manifest()
        source = manifest["components"][0]["source_files"][0]
        altered = self.record(self.snapshot, source["path"],
                              b"// SPDX-License-Identifier: MIT OR MPL-2.0\nnamespace Fixture;\n")
        source.update(altered, license="MIT", license_evidence=copy.deepcopy(altered))
        with self.assertRaisesRegex(ValueError, "Original per-file licence metadata changed"):
            self.generate(manifest)

    def test_archive_bytes_cannot_substitute_a_different_covered_source(self):
        manifest = self.ready_manifest()
        with zipfile.ZipFile(self.base / "source.zip", "w") as archive:
            archive.writestr("Framework/src/Fixture/Fixture.cs", "different source")
        data = (self.base / "source.zip").read_bytes()
        manifest["source_identity"]["archive"].update(bytes=len(data), sha256=hashlib.sha256(data).hexdigest())
        with self.assertRaises(ValueError):
            self.generate(manifest)


    def refresh_source_bundle(self, manifest):
        archive = self.base / "source.zip"
        with zipfile.ZipFile(archive, "w") as output:
            for path in sorted(self.snapshot.rglob("*")):
                if path.is_file():
                    output.write(path, path.relative_to(self.snapshot).as_posix())
        body = archive.read_bytes()
        record = {"path": "source.zip", "bytes": len(body),
                  "sha256": hashlib.sha256(body).hexdigest()}
        for group in [manifest] + manifest["host_components"] + manifest["owned_package_sources"]:
            group["source_identity"]["archive"] = copy.deepcopy(record)

    def owned_core_manifest(self):
        manifest = self.ready_manifest()
        prefix = "Framework/third_party/SQLitePCLRaw.Core/"
        package_id = "SQLitePCLRaw.core/3.0.6-innvt.owned1"
        project = self.record(self.snapshot, prefix + "SQLitePCLRaw.core.csproj", b"""
<Project><PropertyGroup><PackageLicenseExpression>Apache-2.0</PackageLicenseExpression></PropertyGroup>
<ItemGroup><Compile Include="raw.cs"/><EmbeddedResource Include="LinkerDefinition.xml"/></ItemGroup></Project>""")
        props = self.record(self.snapshot, prefix + "Directory.Build.props", b"""
<Project><Import Project="$(MSBuildThisFileDirectory)../../eng/Versions.props"/>
<Import Project="$(MSBuildThisFileDirectory)../../eng/BuildOutputs.props"/>
<PropertyGroup><AssemblyName>SQLitePCLRaw.core</AssemblyName><PackageId>$(AssemblyName)</PackageId>
<Version>$(InnvtSqliteCorePackageVersion)</Version><PackageVersion>$(Version)</PackageVersion>
<AssemblyVersion>$(InnvtSqliteCoreAssemblyVersion)</AssemblyVersion><ImportDirectoryPackagesProps>false</ImportDirectoryPackagesProps>
<ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally><EnableDefaultCompileItems>false</EnableDefaultCompileItems>
<SignAssembly>true</SignAssembly><PublicSign>true</PublicSign>
<AssemblyOriginatorKeyFile>$(MSBuildThisFileDirectory)SQLitePCLRaw.core.PublicKey.snk</AssemblyOriginatorKeyFile>
</PropertyGroup></Project>""")
        versions = self.record(self.snapshot, "Framework/eng/Versions.props", b"""
<Project><PropertyGroup><InnvtSqliteCorePackageVersion>3.0.6-innvt.owned1</InnvtSqliteCorePackageVersion>
<InnvtSqliteCoreAssemblyVersion>3.0.5.3129</InnvtSqliteCoreAssemblyVersion></PropertyGroup></Project>""")
        build_inputs = [self.record(self.snapshot, "Framework/eng/BuildOutputs.props", b"<Project/>"),
                        self.record(self.snapshot, prefix + "NuGet.config", b"<configuration/>")]
        key_bytes = (struct.pack("<III", 0x2400, 0x8004, 148)
                     + struct.pack("<BBHI", 6, 2, 0, 0x2400)
                     + struct.pack("<III", 0x31415352, 1024, 65537) + b"\x01" * 128)
        public_key = self.record(self.snapshot, prefix + "SQLitePCLRaw.core.PublicKey.snk", key_bytes)
        original_license = self.record(self.snapshot, prefix + "LICENSE.TXT", b"Synthetic original Apache fixture.\n")
        apache = self.body("sources/apache.txt", b"Synthetic original Apache fixture.\n")
        self.catalog["bodies"].append(apache)
        original_notice = self.record(self.snapshot, prefix + "NOTICE.TXT", b"Synthetic original Core NOTICE.\n")
        notice = self.body("sources/core-notice.txt", b"Synthetic original Core NOTICE.\n")
        notice["origins"] = [{"kind": "source_component", **original_notice}]
        provenance_bytes = b"<!-- SPDX-License-Identifier: Apache-2.0 -->\nSynthetic modification provenance.\n"
        provenance_record = self.record(self.snapshot, prefix + "PROVENANCE.md", provenance_bytes)
        provenance = self.body("sources/core-provenance.txt", provenance_bytes)
        provenance["origins"] = [{"kind": "source_component", **provenance_record}]
        manifest["bodies"] += [notice, provenance]
        source_records = []
        for name, body in [("raw.cs", b"// SPDX-License-Identifier: Apache-2.0\nclass CoreFixture {}\n"),
                           ("LinkerDefinition.xml", b"<linker/>")]:
            record = self.record(self.snapshot, prefix + name, body)
            record.update(license="Apache-2.0", license_evidence=copy.deepcopy(provenance_record),
                          origin="Synthetic source fixture; not an upstream or built Core claim")
            source_records.append(record)
        association = {
            "id": package_id, "package_id": "SQLitePCLRaw.core", "package_version": "3.0.6-innvt.owned1",
            "assembly_version": "3.0.5.3129", "profiles": ["android", "ios", "macos"],
            "license": {"type": "expression", "value": "Apache-2.0"},
            "body_ids": [apache["id"], notice["id"], provenance["id"]],
            "license_body_map": {"Apache-2.0": [apache["id"]]}, "project": project,
            "build_properties": props, "version_input": versions, "build_inputs": build_inputs,
            "public_key": public_key,
            "public_key_metadata": {"kind": "strong_name_public_key", "bits": 1024,
                                    "exponent": 65537, "publisher_authentication": False},
            "license_record": original_license, "notice_record": original_notice,
            "source_files": source_records, "provenance_inputs": [provenance_record],
            "source_identity": copy.deepcopy(manifest["source_identity"]),
        }
        association["source_identity"]["version"] = association["package_version"]
        manifest["owned_package_sources"] = [association]
        self.catalog["packages"] = [{key: copy.deepcopy(association[key])
                                     for key in ("id", "profiles", "license", "body_ids", "license_body_map")}]
        self.catalog["packages"][0].update(nuspec_sha256="a" * 64, restore_content_sha512="synthetic-content")
        for details in self.catalog["profiles"].values():
            details["package_ids"] = [package_id]
        self.refresh_source_bundle(manifest)
        self.write_json(self.catalog_path, self.catalog)
        return manifest

    def generate_owned_core(self, manifest, windows=False):
        profile = "windows" if windows else "android"
        framework = "net10.0-windows10.0.19041.0" if windows else "net10.0"
        path = self.root / (profile + ".assets.json")
        package = self.catalog["packages"][0]
        targets = {framework: {}}
        if windows:
            targets[framework + "/win-x64"] = {}
        self.write_json(path, {"targets": targets, "libraries": {
            "Innvt.Framework.Fixture/1.0.0": {"type": "project"},
            package["id"]: {"type": "package", "sha512": package["restore_content_sha512"]}}})
        self.write_json(self.catalog_path, self.catalog)
        self.write_json(self.manifest_path, manifest)
        return self.generator.generate(self.catalog_path, [profile + "=" + str(path)], self.manifest_path)

    def admit_windows_fixture(self, manifest):
        package = self.catalog["packages"][0]
        package["profiles"].append("windows")
        for component in manifest["components"] + manifest["host_components"] + manifest["owned_package_sources"]:
            component["profiles"].append("windows")
        self.catalog["profiles"]["windows"] = {
            "status": "actual_restored_production_graph",
            "target_frameworks": ["net10.0-windows10.0.19041.0",
                                  "net10.0-windows10.0.19041.0/win-x64"],
            "package_ids": [package["id"]]}

    def test_owned_package_source_link_renders_once_and_reuses_original_apache(self):
        manifest = self.owned_core_manifest()
        notice, encoded = self.generate_owned_core(manifest)
        self.assertEqual(1, notice.count(b"Component: SQLitePCLRaw.core/3.0.6-innvt.owned1\n"))
        self.assertEqual(1, notice.count(b"Synthetic original Apache fixture.\n"))
        self.assertIn(b"CORRESPONDING OWNED PACKAGE SOURCE SQLitePCLRaw.core/3.0.6-innvt.owned1", notice)
        link = json.loads(encoded)["source_components"]["owned_package_sources"][0]
        self.assertEqual("3.0.6-innvt.owned1", link["source_identity"]["version"])
        self.assertFalse(link["public_key_metadata"]["publisher_authentication"])

    def test_owned_link_cannot_be_missing_duplicated_or_assigned_to_dated_public_package(self):
        original = self.owned_core_manifest()
        for mutation in ("missing", "duplicate", "dated-public"):
            manifest = copy.deepcopy(original)
            if mutation == "missing":
                manifest["owned_package_sources"] = []
            elif mutation == "duplicate":
                manifest["owned_package_sources"].append(copy.deepcopy(manifest["owned_package_sources"][0]))
            else:
                self.catalog["packages"][0]["id"] = "SQLitePCLRaw.core/2.1.11"
                for details in self.catalog["profiles"].values():
                    details["package_ids"] = ["SQLitePCLRaw.core/2.1.11"]
            with self.subTest(mutation=mutation), self.assertRaises(ValueError):
                self.generate_owned_core(manifest)

    def test_owned_shared_version_availability_and_profile_conflicts_fail(self):
        original = self.owned_core_manifest()
        version_path = self.snapshot / original["owned_package_sources"][0]["version_input"]["path"]
        version_bytes = version_path.read_bytes()
        for mutation in ("version", "shared-version", "availability", "unresolved", "profile"):
            version_path.write_bytes(version_bytes)
            manifest = copy.deepcopy(original)
            link = manifest["owned_package_sources"][0]
            if mutation == "version":
                link["package_version"] = "3.0.5"
            elif mutation == "shared-version":
                record = link["version_input"]
                record.update(self.record(self.snapshot, record["path"], version_bytes.replace(
                    b"3.0.6-innvt.owned1", b"3.0.7-innvt.owned2")))
            elif mutation == "availability":
                link["source_identity"]["version"] = "unrelated-framework-version"
            elif mutation == "unresolved":
                link["source_identity"]["status"] = "unresolved"
            else:
                link["profiles"] = ["android"]
            with self.subTest(mutation=mutation), self.assertRaises(ValueError):
                self.generate_owned_core(manifest)

    def test_owned_original_notice_and_provenance_cannot_be_omitted_or_stale(self):
        original = self.owned_core_manifest()
        for mutation in ("notice", "provenance"):
            manifest = copy.deepcopy(original)
            link = manifest["owned_package_sources"][0]
            if mutation == "notice":
                link["body_ids"].remove("body-" + link["notice_record"]["sha256"])
            else:
                link["provenance_inputs"][0]["sha256"] = "0" * 64
            with self.subTest(mutation=mutation), self.assertRaises(ValueError):
                self.generate_owned_core(manifest)

    def test_owned_public_key_rejects_private_blob_and_publisher_authentication_claim(self):
        manifest = self.owned_core_manifest()
        manifest["owned_package_sources"][0]["public_key_metadata"]["publisher_authentication"] = True
        with self.assertRaisesRegex(ValueError, "public-only metadata"):
            self.generate_owned_core(manifest)
        manifest["owned_package_sources"][0]["public_key_metadata"]["publisher_authentication"] = False
        record = manifest["owned_package_sources"][0]["public_key"]
        record.update(self.record(self.snapshot, record["path"], b"\x07" + b"private-fixture" * 12))
        with self.assertRaisesRegex(ValueError, "public-only metadata"):
            self.generate_owned_core(manifest)

    def test_owned_explicit_compile_inventory_and_isolated_properties_fail_closed(self):
        original = self.owned_core_manifest()
        manifest = copy.deepcopy(original)
        manifest["owned_package_sources"][0]["source_files"].pop()
        with self.assertRaisesRegex(ValueError, "compile/resource inventory"):
            self.generate_owned_core(manifest)
        manifest = copy.deepcopy(original)
        record = manifest["owned_package_sources"][0]["build_properties"]
        body = (self.snapshot / record["path"]).read_bytes().replace(
            b"<PublicSign>true</PublicSign>", b"<PublicSign>false</PublicSign>")
        record.update(self.record(self.snapshot, record["path"], body))
        with self.assertRaisesRegex(ValueError, "isolation/public-sign"):
            self.generate_owned_core(manifest)

    def test_optional_windows_requires_and_renders_its_own_assets_and_source_profile(self):
        manifest = self.owned_core_manifest()
        self.admit_windows_fixture(manifest)
        notice, encoded = self.generate_owned_core(manifest, windows=True)
        self.assertIn("windows", json.loads(encoded)["profiles"])
        self.assertIn(b"separately reviewed Windows graph", notice)
        self.assertNotIn(b"Windows, Linux and other unproduced", notice)

    def test_windows_cannot_bypass_registered_host_or_owned_package_profile_coverage(self):
        original = self.owned_core_manifest()
        self.admit_windows_fixture(original)
        for group in ("host_components", "owned_package_sources"):
            manifest = copy.deepcopy(original)
            manifest[group][0]["profiles"].remove("windows")
            with self.subTest(group=group), self.assertRaises(ValueError):
                self.generate_owned_core(manifest, windows=True)

    def test_windows_empty_unproduced_or_missing_assets_graph_is_not_admitted(self):
        manifest = self.owned_core_manifest()
        self.admit_windows_fixture(manifest)
        self.write_json(self.catalog_path, self.catalog)
        self.write_json(self.manifest_path, manifest)
        with self.assertRaisesRegex(ValueError, "actual Windows assets"):
            self.generator.generate(self.catalog_path, [], self.manifest_path)
        self.catalog["profiles"]["windows"]["package_ids"] = []
        with self.assertRaisesRegex(ValueError, "nonempty reviewed graph"):
            self.generate_owned_core(manifest, windows=True)
        self.catalog["profiles"]["windows"]["package_ids"] = [self.catalog["packages"][0]["id"]]
        self.catalog["unproduced_profiles"] = ["windows"]
        with self.assertRaisesRegex(ValueError, "also be unproduced"):
            self.generate_owned_core(manifest, windows=True)

    def test_windows_extension_cannot_drop_a_baseline_or_admit_an_unknown_profile(self):
        manifest = self.owned_core_manifest()
        self.admit_windows_fixture(manifest)
        del self.catalog["profiles"]["ios"]
        with self.assertRaisesRegex(ValueError, "all three baseline profiles"):
            self.generate_owned_core(manifest, windows=True)
        self.catalog["profiles"]["ios"] = copy.deepcopy(self.catalog["profiles"]["android"])
        self.catalog["profiles"]["linux"] = copy.deepcopy(self.catalog["profiles"]["windows"])
        with self.assertRaisesRegex(ValueError, "all three baseline profiles"):
            self.generate_owned_core(manifest, windows=True)

    def test_windows_profile_cannot_rename_an_android_or_generic_target_family(self):
        manifest = self.owned_core_manifest()
        self.admit_windows_fixture(manifest)
        self.generate_owned_core(manifest, windows=True)
        assets_path = self.root / "windows.assets.json"
        original_assets = json.loads(assets_path.read_bytes())
        for family in ("net10.0", "net10.0-android36.0"):
            targets = [family, family + "/win-x64"]
            self.catalog["profiles"]["windows"]["target_frameworks"] = targets
            assets = copy.deepcopy(original_assets)
            assets["targets"] = {target: {} for target in targets}
            self.write_json(self.catalog_path, self.catalog)
            self.write_json(assets_path, assets)
            with self.subTest(family=family), self.assertRaisesRegex(ValueError, "declared TFM"):
                self.generator.generate(self.catalog_path, ["windows=" + str(assets_path)], self.manifest_path)

    def test_windows_profile_rejects_foreign_or_missing_rid_targets(self):
        manifest = self.owned_core_manifest()
        self.admit_windows_fixture(manifest)
        framework = "net10.0-windows10.0.19041.0"
        for targets in ([framework, framework + "/android-arm64"], [framework]):
            self.catalog["profiles"]["windows"]["target_frameworks"] = targets
            with self.subTest(targets=targets), self.assertRaises(ValueError):
                self.generate_owned_core(manifest, windows=True)

    def test_windows_assets_must_match_the_entire_declared_target_and_rid_set(self):
        manifest = self.owned_core_manifest()
        self.admit_windows_fixture(manifest)
        self.generate_owned_core(manifest, windows=True)
        assets_path = self.root / "windows.assets.json"
        original = json.loads(assets_path.read_bytes())
        framework = "net10.0-windows10.0.19041.0"
        for targets in ({framework: {}, framework + "/win-arm64": {}},
                        {framework: {}, framework + "/linux-x64": {}}):
            assets = copy.deepcopy(original)
            assets["targets"] = targets
            self.write_json(assets_path, assets)
            with self.subTest(targets=targets), self.assertRaises(ValueError):
                self.generator.generate(self.catalog_path, ["windows=" + str(assets_path)], self.manifest_path)
        self.catalog["profiles"]["windows"]["target_frameworks"] = [
            framework, framework + "/win-x64", framework + "/win-arm64"]
        assets = copy.deepcopy(original)
        assets["targets"][framework + "/win-arm64"] = {}
        self.write_json(assets_path, assets)
        self.write_json(self.catalog_path, self.catalog)
        _, encoded = self.generator.generate(self.catalog_path, ["windows=" + str(assets_path)], self.manifest_path)
        self.assertEqual(self.catalog["profiles"]["windows"], json.loads(encoded)["profiles"]["windows"])


if __name__ == "__main__":
    unittest.main()
