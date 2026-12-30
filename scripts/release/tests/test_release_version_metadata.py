from __future__ import annotations

import importlib.util
from pathlib import Path
import sys
import tempfile
import unittest


REPOSITORY_ROOT = Path(__file__).resolve().parents[3]
SCRIPT = REPOSITORY_ROOT / "scripts" / "release" / "validate-release-metadata.py"
SPEC = importlib.util.spec_from_file_location("validate_release_metadata", SCRIPT)
if SPEC is None or SPEC.loader is None:
    raise RuntimeError(f"Unable to load {SCRIPT}")
metadata = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = metadata
SPEC.loader.exec_module(metadata)


class ReleaseVersionMetadataTests(unittest.TestCase):
    def test_current_repository_development_metadata_is_consistent(self):
        self.assertEqual([], metadata.validate_repository(REPOSITORY_ROOT))

    def test_current_repository_is_not_mislabeled_as_a_dated_release(self):
        errors = metadata.validate_repository(REPOSITORY_ROOT, require_release=True)
        self.assertEqual(1, len(errors))
        self.assertIn("dated CHANGELOG.md section", errors[0])

    def test_changelog_requires_matching_version_and_build(self):
        version = metadata.VersionMetadata("1.2.3", 123)
        changelog = "Current development version: `1.2.3` (build `122`).\n## [Unreleased]\n"
        errors = metadata.changelog_errors(changelog, version, require_release=False)
        self.assertEqual(
            ["CHANGELOG.md development version/build marker does not match shared metadata"],
            errors,
        )

    def test_release_changelog_requires_a_real_calendar_date(self):
        version = metadata.VersionMetadata("1.2.3", 123)
        changelog = (
            "Current development version: `1.2.3` (build `123`).\n"
            "## [Unreleased]\n"
            "## [1.2.3] - 2026-02-30\n"
        )
        errors = metadata.changelog_errors(changelog, version, require_release=True)
        self.assertEqual(["release changelog date is not a valid calendar date"], errors)

    def test_shared_version_rejects_non_numeric_or_out_of_range_values(self):
        with tempfile.TemporaryDirectory() as temporary_directory:
            root = Path(temporary_directory)
            props = root / "Directory.Build.props"
            props.write_text(
                "<Project><PropertyGroup>"
                "<AppDisplayVersion>1.2-beta</AppDisplayVersion>"
                "<AppVersionCode>3</AppVersionCode>"
                "</PropertyGroup></Project>",
                encoding="utf-8",
            )
            with self.assertRaisesRegex(ValueError, "three numeric SemVer components"):
                metadata.read_version(root)

            props.write_text(
                "<Project><PropertyGroup>"
                "<AppDisplayVersion>1.2.70000</AppDisplayVersion>"
                "<AppVersionCode>3</AppVersionCode>"
                "</PropertyGroup></Project>",
                encoding="utf-8",
            )
            with self.assertRaisesRegex(ValueError, "MSIX"):
                metadata.read_version(root)


if __name__ == "__main__":
    unittest.main()
