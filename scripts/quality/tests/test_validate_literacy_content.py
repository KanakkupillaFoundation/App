from __future__ import annotations

from copy import deepcopy
from datetime import date
import importlib.util
import json
from pathlib import Path
import unittest


REPOSITORY_ROOT = Path(__file__).resolve().parents[3]
SCRIPT_PATH = REPOSITORY_ROOT / "scripts" / "quality" / "validate-literacy-content.py"
SPEC = importlib.util.spec_from_file_location("validate_literacy_content", SCRIPT_PATH)
if SPEC is None or SPEC.loader is None:
    raise RuntimeError(f"Unable to load {SCRIPT_PATH}")
validator = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(validator)


class FinancialLiteracyValidationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.manifest = json.loads(validator.DEFAULT_MANIFEST.read_text(encoding="utf-8"))
        cls.today = date(2026, 7, 19)

    def test_repository_manifest_passes(self):
        self.assertEqual([], validator.validate_manifest(self.manifest, self.today))

    def test_draft_or_stale_content_fails(self):
        draft = deepcopy(self.manifest)
        draft["status"] = "draft"
        draft["reviewedOn"] = "2024-01-01"

        errors = validator.validate_manifest(draft, self.today)

        self.assertTrue(any("status must be approved" in error for error in errors))
        self.assertTrue(any("older than 365 days" in error for error in errors))

    def test_non_official_or_undeclared_source_fails(self):
        unsafe = deepcopy(self.manifest)
        unsafe["sources"][0]["url"] = "https://example.com/advice"
        unsafe["items"][0]["sourceIds"] = ["missing"]

        errors = validator.validate_manifest(unsafe, self.today)

        self.assertTrue(any("approved official host" in error for error in errors))
        self.assertTrue(any("declared official sources" in error for error in errors))

    def test_recommendation_or_volatile_value_copy_fails(self):
        unsafe = deepcopy(self.manifest)
        unsafe["items"][0]["content"] = "Buy the best fund for a guaranteed 12% annual return."

        errors = validator.validate_manifest(unsafe, self.today)

        self.assertTrue(any("prohibited recommendation" in error for error in errors))


if __name__ == "__main__":
    unittest.main()
