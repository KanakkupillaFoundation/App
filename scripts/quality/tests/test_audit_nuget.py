from __future__ import annotations

import importlib.util
import json
from pathlib import Path
import unittest


REPOSITORY_ROOT = Path(__file__).resolve().parents[3]
SCRIPT = REPOSITORY_ROOT / "scripts" / "quality" / "audit-nuget.py"
SPEC = importlib.util.spec_from_file_location("audit_nuget", SCRIPT)
if SPEC is None or SPEC.loader is None:
    raise RuntimeError(f"Unable to load {SCRIPT}")
audit_nuget = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(audit_nuget)


class NuGetAuditTests(unittest.TestCase):
    def test_clean_document_has_no_findings(self):
        document = {"version": 1, "projects": [{"path": "App.csproj"}]}
        parsed = audit_nuget.parse_json_output(json.dumps(document))
        self.assertEqual([], audit_nuget.find_vulnerabilities(parsed))

    def test_direct_and_transitive_vulnerabilities_are_reported(self):
        document = {
            "version": 1,
            "projects": [
                {
                    "path": "App.csproj",
                    "frameworks": [
                        {
                            "topLevelPackages": [
                                {
                                    "id": "Direct.Package",
                                    "resolvedVersion": "1.2.3",
                                    "vulnerabilities": [
                                        {
                                            "severity": "High",
                                            "advisoryurl": "https://example.invalid/direct",
                                        }
                                    ],
                                }
                            ],
                            "transitivePackages": [
                                {
                                    "id": "Transitive.Package",
                                    "resolvedVersion": "4.5.6",
                                    "vulnerabilities": [
                                        {
                                            "severity": "Critical",
                                            "advisoryurl": "https://example.invalid/transitive",
                                        }
                                    ],
                                }
                            ],
                        }
                    ],
                }
            ],
        }

        findings = audit_nuget.find_vulnerabilities(document)

        self.assertEqual(2, len(findings))
        self.assertEqual("Direct.Package", findings[0]["package"])
        self.assertEqual("Transitive.Package", findings[1]["package"])

    def test_non_json_and_unknown_schema_are_rejected(self):
        with self.assertRaises(ValueError):
            audit_nuget.parse_json_output("not json")
        with self.assertRaises(ValueError):
            audit_nuget.parse_json_output('{"version":2,"projects":[]}')


if __name__ == "__main__":
    unittest.main()
