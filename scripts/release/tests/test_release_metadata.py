from __future__ import annotations

import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest


REPOSITORY_ROOT = Path(__file__).resolve().parents[3]


def load_script(name: str):
    path = REPOSITORY_ROOT / "scripts" / "release" / name
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), path)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"Unable to load {path}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


generate_checksums = load_script("generate-checksums.py")
validate_spdx = load_script("validate-spdx.py")


class ChecksumTests(unittest.TestCase):
    def test_manifest_is_sorted_and_uses_sha256(self):
        with tempfile.TemporaryDirectory() as temporary_directory:
            directory = Path(temporary_directory)
            second = directory / "zeta.zip"
            first = directory / "alpha.aab"
            second.write_bytes(b"second")
            first.write_bytes(b"first")

            manifest = generate_checksums.build_manifest(
                directory / "SHA256SUMS", [second, first]
            )

            self.assertEqual(
                manifest.splitlines(),
                [
                    f"{hashlib.sha256(b'first').hexdigest()}  alpha.aab",
                    f"{hashlib.sha256(b'second').hexdigest()}  zeta.zip",
                ],
            )

    def test_manifest_rejects_itself_and_files_outside_its_directory(self):
        with tempfile.TemporaryDirectory() as temporary_directory:
            directory = Path(temporary_directory)
            output = directory / "SHA256SUMS"
            output.write_text("", encoding="ascii")
            with self.assertRaises(ValueError):
                generate_checksums.build_manifest(output, [output])

            nested = directory / "nested"
            nested.mkdir()
            artifact = nested / "app.zip"
            artifact.write_bytes(b"artifact")
            with self.assertRaises(ValueError):
                generate_checksums.build_manifest(output, [artifact])

    def test_atomic_write_replaces_existing_manifest(self):
        with tempfile.TemporaryDirectory() as temporary_directory:
            output = Path(temporary_directory) / "SHA256SUMS"
            output.write_text("old", encoding="ascii")
            generate_checksums.write_atomic(output, "new\n")
            self.assertEqual("new\n", output.read_text(encoding="ascii"))


class SpdxValidationTests(unittest.TestCase):
    @staticmethod
    def valid_document() -> dict:
        return {
            "spdxVersion": "SPDX-2.3",
            "dataLicense": "CC0-1.0",
            "SPDXID": "SPDXRef-DOCUMENT",
            "name": "Kanakkupilla-App",
            "documentNamespace": "https://example.invalid/sbom/test",
            "creationInfo": {
                "created": "2026-07-19T00:00:00Z",
                "creators": ["Tool: syft"],
            },
            "packages": [
                {
                    "name": "example",
                    "licenseConcluded": "MIT AND LGPL-2.1-only",
                    "licenseDeclared": "MIT",
                }
            ],
            "relationships": [
                {
                    "spdxElementId": "SPDXRef-DOCUMENT",
                    "relationshipType": "DESCRIBES",
                    "relatedSpdxElement": "SPDXRef-Package-example",
                }
            ],
        }

    def test_valid_spdx_document_passes(self):
        document = self.valid_document()
        self.assertEqual([], validate_spdx.validate(document, json.dumps(document)))

    def test_prohibited_copyleft_license_fails_but_lgpl_does_not(self):
        document = self.valid_document()
        document["packages"].append(
            {
                "name": "blocked",
                "licenseConcluded": "GPL-3.0-only",
                "licenseDeclared": "NOASSERTION",
            }
        )
        errors = validate_spdx.validate(document, json.dumps(document))
        self.assertEqual(1, len(errors))
        self.assertIn("GPL-3.0-only", errors[0])

    def test_private_workstation_path_fails(self):
        document = self.valid_document()
        errors = validate_spdx.validate(document, json.dumps(document) + "/Users/name/project")
        self.assertIn("SBOM contains a private workstation user path", errors)


if __name__ == "__main__":
    unittest.main()
