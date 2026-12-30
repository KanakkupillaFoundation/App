"""Exercise the iOS bundle symbol guard with inert PE and path fixtures."""

import importlib.util
from io import BytesIO
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch


APP_ROOT = Path(__file__).resolve().parents[3]
VERIFIER = APP_ROOT / "scripts/release/apple/verify-simulator-symbols.py"
DLL_NAMES = (
    "Kanakkupilla.Application.dll", "Kanakkupilla.Domain.dll",
    "Kanakkupilla.Infrastructure.dll", "Kanakkupilla.Platform.Apple.dll",
    "Kanakkupilla.Platform.iOS.dll", "Kanakkupilla.UI.dll",
)


def pe_fixture(debug_type=None, pe_plus=False):
    """One bounded section; optional debug entry points to its own inert payload."""
    content = bytearray(1024)
    content[:2] = b"MZ"
    struct.pack_into("<I", content, 60, 0x80)
    content[0x80:0x84] = b"PE\0\0"
    optional_size = 240 if pe_plus else 224
    struct.pack_into("<H", content, 0x86, 1)
    struct.pack_into("<H", content, 0x94, optional_size)
    optional = 0x98
    struct.pack_into("<H", content, optional, 0x20B if pe_plus else 0x10B)
    struct.pack_into("<I", content, optional + 60, 0x200)
    count_offset, directories_offset = (108, 112) if pe_plus else (92, 96)
    struct.pack_into("<I", content, optional + count_offset, 16)
    section = optional + optional_size
    content[section:section + 8] = b".text\0\0\0"
    struct.pack_into("<IIII", content, section + 8, 512, 0x2000, 512, 0x200)
    if debug_type is not None:
        struct.pack_into("<II", content, optional + directories_offset + 48, 0x2000, 28)
        struct.pack_into("<IIHHIIII", content, 0x200, 0, 0, 0, 0, debug_type, 8, 0x2040, 0x240)
        content[0x240:0x248] = b"fixture!"
    return content


class IosReleaseSymbolTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="kanakkupilla-ios-symbols-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.bundle = self.root / "artifact with spaces.app"
        self.bundle.mkdir()
        for name in DLL_NAMES:
            (self.bundle / name).write_bytes(pe_fixture())

    def verify(self, home="/Users/current-symbol-test-owner"):
        environment = dict(os.environ)
        environment["HOME"] = home
        environment["TMPDIR"] = "/private/var/current-symbol-test-temporary/"
        return subprocess.run(
            [sys.executable, str(VERIFIER), str(self.bundle)],
            capture_output=True, text=True, timeout=20, check=False, env=environment,
        )

    def assert_rejected(self, fragment, home="/Users/current-symbol-test-owner"):
        result = self.verify(home)
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertIn(fragment, result.stderr)

    def test_symbol_free_pe32_and_pe32plus_pass(self):
        (self.bundle / DLL_NAMES[0]).write_bytes(pe_fixture(pe_plus=True))
        result = self.verify()
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("firstPartyDLLs=6 files=6", result.stdout)

    def test_codeview_is_rejected_even_for_relative_debug_filename(self):
        content = pe_fixture(debug_type=2)
        content[0x240:0x248] = b"RSDSname"
        (self.bundle / DLL_NAMES[0]).write_bytes(content)
        self.assert_rejected("CodeView debug record")

    def test_embedded_pdb_is_rejected(self):
        (self.bundle / DLL_NAMES[0]).write_bytes(pe_fixture(debug_type=17, pe_plus=True))
        self.assert_rejected("embedded PDB debug record")

    def test_reproducible_debug_record_is_allowed(self):
        content = pe_fixture(debug_type=16)
        struct.pack_into("<III", content, 0x210, 0, 0, 0)
        (self.bundle / DLL_NAMES[0]).write_bytes(content)
        self.assertEqual(0, self.verify().returncode)

    def test_missing_renamed_and_extra_first_party_dlls_are_rejected(self):
        target = self.bundle / DLL_NAMES[0]
        content = target.read_bytes()
        target.unlink()
        self.assert_rejected("first-party DLL set differs")
        renamed = self.bundle / "renamed.dll"
        renamed.write_bytes(content)
        self.assert_rejected("first-party DLL set differs")
        target.write_bytes(content)
        (self.bundle / "Kanakkupilla.Extra.dll").write_bytes(content)
        self.assert_rejected("unexpected=['Kanakkupilla.Extra.dll']")

    def test_packaged_pdb_is_rejected_at_any_depth(self):
        target = self.bundle / "resources" / "unexpected.PDB"
        target.parent.mkdir()
        target.write_bytes(b"inert")
        self.assert_rejected("PDB file")

    def test_owner_paths_are_rejected_in_all_encodings_and_file_types(self):
        for encoding in ("utf-8", "utf-16-le", "utf-16-be"):
            for name in ("resource.bin", "Kanakkupilla.Platform.iOS", "Resources/vendor.dll"):
                with self.subTest(encoding=encoding, filename=name):
                    target = self.bundle / name
                    target.parent.mkdir(exist_ok=True)
                    target.write_bytes("/Users/current-symbol-test-owner/source/file.o".encode(encoding))
                    self.assert_rejected("current producer home path")
                    target.unlink()

    def test_checkout_temporary_and_private_task_paths_are_rejected(self):
        cases = (
            (str(APP_ROOT) + "/source", "checkout"),
            ("/private/var/current-symbol-test-temporary/file", "temporary directory"),
            ("/private/tmp/kanakkupilla-build/file.o", "private task"),
            ("/tmp/kanakkupilla-build/file.o", "private task"),
        )
        target = self.bundle / "resource.bin"
        for value, label in cases:
            with self.subTest(label=label, value=value):
                target.write_bytes(value.encode())
                self.assert_rejected(f"current producer {label} path")

    def test_owner_paths_crossing_stream_chunks_are_rejected(self):
        value = "/Users/current-symbol-test-owner/source/file.o"
        target = self.bundle / "large-resource.bin"
        for encoding in ("utf-8", "utf-16-le", "utf-16-be"):
            with self.subTest(encoding=encoding):
                marker = value.encode(encoding)
                target.write_bytes(b"x" * (65536 - len(marker) // 2) + marker + b"suffix")
                self.assert_rejected("current producer home path")

    def test_upstream_sdk_build_paths_are_allowed(self):
        target = self.bundle / "Microsoft.iOS.dll"
        target.write_bytes(b"/Users/cloudtest/vss/_work/1/s/macios/Microsoft.iOS.pdb\0")
        (self.bundle / "native.dylib").write_bytes(b"/Users/runner/work/runtime/source.c\0")
        self.assertEqual(0, self.verify().returncode)

    def test_ci_home_homonym_is_qualified_only_for_vendor_binaries(self):
        value = "/Users/runner/work/1/s/runtime/source.c"
        target = self.bundle / "native.dylib"
        target.write_bytes(value.encode())
        result = self.verify(home="/Users/runner")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn("vendorHomeOnlyFiles=1", result.stdout)
        self.assertIn('"path": "native.dylib"', result.stdout)
        self.assertIn("independent SDK provenance review", result.stdout)
        target.unlink()
        for name in ("Kanakkupilla.Platform.iOS", "resource.bin", DLL_NAMES[0]):
            with self.subTest(filename=name):
                target = self.bundle / name
                target.write_bytes(bytes(pe_fixture()) + value.encode())
                self.assert_rejected("current producer home path", home="/Users/runner")
                if name in DLL_NAMES:
                    target.write_bytes(pe_fixture())
                else:
                    target.unlink()

    def test_vendor_home_qualification_cannot_hide_workspace_or_task_paths(self):
        target = self.bundle / "native.dylib"
        values = (
            (str(APP_ROOT) + "/obj/file", "checkout"),
            ("/private/var/current-symbol-test-temporary/file", "temporary directory"),
            ("/private/tmp/kanakkupilla-build/file", "private task"),
        )
        for value, label in values:
            with self.subTest(label=label):
                target.write_bytes(("/Users/runner/work/1/s/vendor.c\0" + value).encode())
                self.assert_rejected(f"current producer {label} path", home="/Users/runner")

    def test_path_boundaries_distinguish_sibling_names(self):
        target = self.bundle / "resource.bin"
        values = (
            "/Users/current-symbol-test-owner-two/source",
            "/private/var/current-symbol-test-temporary-sibling/source",
        )
        for value in values:
            with self.subTest(value=value):
                target.write_bytes(value.encode())
                self.assertEqual(0, self.verify().returncode)

    def test_checkout_path_boundaries_use_neutral_checkout_across_encodings(self):
        spec = importlib.util.spec_from_file_location("ios_symbol_guard_fixture", VERIFIER)
        self.assertIsNotNone(spec)
        guard = importlib.util.module_from_spec(spec)
        self.assertIsNotNone(spec.loader)
        spec.loader.exec_module(guard)
        checkout = Path("/opt/current-symbol-test-checkout")
        with patch.object(guard, "APP_ROOT", checkout):
            markers = guard.producer_markers()
            for encoding in ("utf-8", "utf-16-le", "utf-16-be"):
                for suffix, rejected in (("", True), ("/source", True), ("-sibling/source", False)):
                    with self.subTest(encoding=encoding, suffix=suffix):
                        content = (str(checkout) + suffix).encode(encoding)
                        stream = BytesIO(content)
                        if rejected:
                            with self.assertRaisesRegex(guard.ValidationError, "current producer checkout path"):
                                guard.scan_paths(stream, len(content), markers, qualify_home=False)
                        else:
                            self.assertEqual(set(), guard.scan_paths(stream, len(content), markers, qualify_home=False))

    def test_symlinked_files_directories_and_bundle_are_rejected(self):
        target = self.bundle / "link.bin"
        target.symlink_to(self.bundle / DLL_NAMES[0])
        self.assert_rejected("not a regular file")
        target.unlink()
        target.symlink_to(self.root, target_is_directory=True)
        self.assert_rejected("symlink or non-directory")
        target.unlink()
        actual_bundle = self.bundle
        self.bundle = self.root / "linked.app"
        self.bundle.symlink_to(actual_bundle, target_is_directory=True)
        self.assert_rejected("not a symlink")

    def test_malformed_or_truncated_pe_structures_are_rejected(self):
        mutations = []
        mutations.append(bytes(pe_fixture())[:32])
        content = pe_fixture()
        content[:2] = b"NO"
        mutations.append(content)
        content = pe_fixture()
        struct.pack_into("<I", content, 60, 0xFFFFFFF0)
        mutations.append(content)
        content = pe_fixture()
        content[0x80:0x84] = b"NOPE"
        mutations.append(content)
        content = pe_fixture()
        struct.pack_into("<H", content, 0x94, 2)
        mutations.append(content)
        content = pe_fixture()
        struct.pack_into("<I", content, 0x98 + 92, 17)
        mutations.append(content)
        content = pe_fixture()
        struct.pack_into("<H", content, 0x86, 0xFFFF)
        mutations.append(content)
        content = pe_fixture()
        struct.pack_into("<I", content, 0x98 + 224 + 20, 0xFFFFFFF0)
        mutations.append(content)
        target = self.bundle / DLL_NAMES[0]
        for index, content in enumerate(mutations):
            with self.subTest(mutation=index):
                target.write_bytes(content)
                self.assert_rejected("App symbol validation failed")

    def test_malformed_debug_directory_and_payload_are_rejected(self):
        mutations = []
        content = pe_fixture(debug_type=16)
        struct.pack_into("<I", content, 0x98 + 96 + 52, 27)
        mutations.append(content)
        content = pe_fixture(debug_type=16)
        struct.pack_into("<I", content, 0x98 + 96 + 48, 0x5000)
        mutations.append(content)
        content = pe_fixture(debug_type=16)
        struct.pack_into("<I", content, 0x218, 1020)
        mutations.append(content)
        content = pe_fixture(debug_type=16)
        struct.pack_into("<I", content, 0x214, 0x2041)
        mutations.append(content)
        target = self.bundle / DLL_NAMES[0]
        for index, content in enumerate(mutations):
            with self.subTest(mutation=index):
                target.write_bytes(content)
                self.assert_rejected("App symbol validation failed")


if __name__ == "__main__":
    unittest.main()
