# SPDX-License-Identifier: MIT
"""Unrun routing cases; the actual selector is copied, all native exec is mocked."""
import importlib.util
import os
from pathlib import Path
import shutil
import sys
import tempfile
import unittest
from unittest.mock import patch

SCRIPT = Path(__file__).resolve().parents[1] / "framework_sqlcipher_entrypoint.py"
# Match the existing checker fixture: the caller admits this source first.
SELECTOR_SOURCE = Path(os.environ["InnvtFrameworkRoot"]) / "scripts/framework_root.py"


class FrameworkEntrypointTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="k-native-root-")
        self.addCleanup(self.temp.cleanup)
        self.base = Path(self.temp.name).resolve()
        self.framework = self.base / "Framework source"
        for relative in ("eng", "scripts/native/sqlcipher", "scripts/native/android"):
            (self.framework / relative).mkdir(parents=True)
        (self.framework / "Innvt.Framework.slnx").write_text("<Solution />")
        for name in ("Consumer.props", "Versions.props"):
            (self.framework / "eng" / name).write_text("<Project />")
        shutil.copyfile(SELECTOR_SOURCE, self.framework / "scripts/framework_root.py")
        self.producer = self.framework / "scripts/native/sqlcipher/build_sqlcipher.py"
        self.checker = self.framework / "scripts/native/android/verify-native-page-alignment.py"
        self.producer.write_text("# Fixture target: never executed.\n")
        self.checker.write_text("# Fixture target: never executed.\n")
        spec = importlib.util.spec_from_file_location("k_native_router_fixture", SCRIPT)
        self.router = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(self.router)

    def test_explicit_root_wins_over_legacy_environment(self):
        with patch.dict(os.environ, {"InnvtFrameworkRoot": str(self.base / "missing")}, clear=True):
            self.assertEqual(self.producer, self.router.canonical_script("producer", str(self.framework)))

    def test_only_legacy_environment_is_explicitly_mapped_without_fallback(self):
        with patch.dict(os.environ, {"InnvtFrameworkRoot": str(self.framework)}, clear=True):
            self.assertEqual(self.checker, self.router.canonical_script("checker"))
            with self.assertRaises(SystemExit):
                self.router.canonical_script("checker", "")
        with patch.dict(os.environ, {"INNVT_FRAMEWORK_ROOT": str(self.framework)}, clear=True):
            with self.assertRaises(SystemExit):
                self.router.canonical_script("checker")

    def test_relative_root_is_refused(self):
        with self.assertRaisesRegex(SystemExit, "absolute"):
            self.router.canonical_script("producer", "Framework source")

    def test_actual_selector_rejects_missing_identity_marker(self):
        (self.framework / "eng/Versions.props").unlink()
        with self.assertRaisesRegex(SystemExit, "missing"):
            self.router.canonical_script("producer", str(self.framework))

    def test_actual_selector_rejects_indirect_ancestor_before_dotdot_normalization(self):
        indirect = self.base / "indirect"
        indirect.symlink_to(self.framework, target_is_directory=True)
        raw = str(indirect / ".." / self.framework.name)
        with self.assertRaisesRegex(SystemExit, "ordinary|reparse"):
            self.router.canonical_script("producer", raw)

    def test_actual_selector_rejects_aliased_required_route(self):
        os.link(self.checker, self.base / "checker alias.py")
        with self.assertRaisesRegex(SystemExit, "ordinary|unaliased"):
            self.router.canonical_script("checker", str(self.framework))

    def test_plain_lexical_ancestor_is_admitted_before_canonical_result(self):
        ordinary = self.base / "ordinary"
        ordinary.mkdir()
        raw = str(ordinary / ".." / self.framework.name)
        self.assertEqual(self.producer, self.router.canonical_script("producer", raw))

    def test_producer_and_checker_forward_arguments_to_one_canonical_exec(self):
        for kind, target, forwarded in (
            ("producer", self.producer, ["--output", "fresh run", "--jobs", "2"]),
            ("checker", self.checker, ["--verbose", "artifact.aab"]),
        ):
            with self.subTest(kind=kind), patch.object(self.router.os, "execv") as execute:
                self.router.main(kind, ["--framework-root", str(self.framework), *forwarded])
                execute.assert_called_once_with(sys.executable, [sys.executable, str(target), *forwarded])

    def test_android_fixed_platform_and_abbreviation_refusals(self):
        with patch.object(self.router.os, "execv") as execute:
            self.router.main("android", ["--framework-root", str(self.framework), "--jobs", "2"])
            execute.assert_called_once_with(sys.executable, [sys.executable, str(self.producer),
                                                            "--platform", "android", "--jobs", "2"])
        for override in ("--platform", "--plat=linux", "--p"):
            with self.subTest(override=override), patch.object(self.router.os, "execv") as execute:
                with self.assertRaisesRegex(SystemExit, "fixes --platform android"):
                    self.router.main("android", ["--framework-root", str(self.framework), override, "linux"])
                execute.assert_not_called()

    def test_validate_requires_both_routes_and_never_executes(self):
        with patch.object(self.router.os, "execv") as execute:
            self.router.main("validate", ["--framework-root", str(self.framework)])
            execute.assert_not_called()
            self.checker.unlink()
            with self.assertRaises(SystemExit):
                self.router.main("validate", ["--framework-root", str(self.framework)])
            with self.assertRaisesRegex(SystemExit, "only --framework-root"):
                self.router.main("validate", ["--framework-root", str(self.framework), "--jobs", "2"])
            execute.assert_not_called()


if __name__ == "__main__":
    unittest.main()
