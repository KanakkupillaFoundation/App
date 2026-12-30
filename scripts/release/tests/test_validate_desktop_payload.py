"""Exercise complete-stream desktop payload inspection without a native build."""

import os
from pathlib import Path
import shutil
import shlex
import subprocess
import tempfile
import unittest


APP_ROOT = Path(__file__).resolve().parents[3]
VALIDATOR = APP_ROOT / "scripts/release/desktop/validate-windows-payload.sh"


@unittest.skipUnless(shutil.which("bash"), "payload validator requires bash")
class WindowsPayloadInspectionTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="kanakkupilla-payload-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.payload = self.root / "payload with spaces"
        self.payload.mkdir()
        for name in (
            "Kanakkupilla.exe",
            "Kanakkupilla.dll",
            "Kanakkupilla.deps.json",
            "Kanakkupilla.runtimeconfig.json",
            "e_sqlcipher.dll",
            "LICENSE.txt",
            "THIRD-PARTY-NOTICES-DOTNET.txt",
        ):
            (self.payload / name).write_text("fixture\n", encoding="utf-8")
        notices = self.payload / "dependency-licenses"
        notices.mkdir()
        shutil.copyfile(
            APP_ROOT / "packaging/licenses/THIRD-PARTY-NOTICES.txt",
            notices / "THIRD-PARTY-NOTICES.txt",
        )
        self.bin = self.root / "bin"
        self.bin.mkdir()
        self.write_command("file", "#!/bin/sh\nprintf 'PE32+ Aarch64 GUI executable\\n'\n")

    def write_command(self, name, source):
        command = self.bin / name
        command.write_text(source, encoding="utf-8")
        command.chmod(0o755)

    def validate(self):
        environment = os.environ.copy()
        environment["PATH"] = str(self.bin) + os.pathsep + environment.get("PATH", "")
        return subprocess.run(
            ["bash", str(VALIDATOR), str(self.payload), "win-arm64"],
            env=environment,
            text=True,
            capture_output=True,
            timeout=20,
            check=False,
        )

    def test_early_path_match_remains_a_failure_after_large_upstream_output(self):
        # A short-circuit consumer closes the pipe after this first match. The
        # large tail then makes the producer fail under pipefail, hiding the leak.
        self.write_command(
            "strings",
            "#!/bin/sh\n"
            f"printf '%s\\n' {shlex.quote(str(APP_ROOT))}\n"
            "dd if=/dev/zero bs=65536 count=32 2>/dev/null | tr '\\000' x\n",
        )
        result = self.validate()
        self.assertNotEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("absolute repository path", result.stderr)

    def test_fully_inspected_payload_without_path_match_passes(self):
        self.write_command("strings", "#!/bin/sh\nprintf 'ordinary payload text\\n'\n")
        result = self.validate()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("Windows payload verified", result.stdout)

    def test_failed_content_reader_cannot_pass_as_no_path_match(self):
        self.write_command("strings", "#!/bin/sh\nexit 2\n")
        result = self.validate()
        self.assertNotEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("could not be fully inspected", result.stderr)


@unittest.skipUnless(shutil.which("bash"), "macOS candidate builder requires bash")
class MacosCandidatePreservationTests(unittest.TestCase):
    """Exercise the original script with recording stubs, never a native build."""

    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="kanakkupilla-macos-candidate-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.artifacts = self.root / "candidate output with spaces"
        self.bundle = self.artifacts / "Kanakkupilla.app"
        self.bin = self.root / "recording tools"
        self.bin.mkdir()
        self.entries = self.root / "command entries"
        self.sdk_entries = self.root / "sdk entries"
        for name in ("dotnet", "plutil", "sips", "iconutil", "codesign", "ditto", "file"):
            self.write_command(
                name, "#!/bin/sh\n"
                f"printf '%s\\n' {shlex.quote(name)} >> \"$RECORDING_ENTRY_LOG\"\n"
                "exit 92\n",
            )
        self.write_command(
            "xmllint", "#!/bin/sh\n"
            "printf '%s\\n' xmllint >> \"$RECORDING_ENTRY_LOG\"\n"
            "printf '%s\\n' 1\n",
        )
        self.write_command(
            "python3", "#!/bin/sh\n"
            "printf '%s\\n' python3 >> \"$RECORDING_ENTRY_LOG\"\n"
            "printf '%s\\n' \"$1\" \"$2\" >> \"$RECORDING_SDK_LOG\"\n"
            "exit 77\n",
        )

    def write_command(self, name, source):
        command = self.bin / name
        command.write_text(source, encoding="utf-8")
        command.chmod(0o755)

    def build(self, native_configuration="configuration-only-test-input"):
        environment = os.environ.copy()
        environment["PATH"] = str(self.bin) + os.pathsep + environment.get("PATH", "")
        environment["DOTNET"] = str(self.bin / "dotnet")
        environment["ARTIFACTS_ROOT"] = str(self.artifacts)
        environment["RECORDING_ENTRY_LOG"] = str(self.entries)
        environment["RECORDING_SDK_LOG"] = str(self.sdk_entries)
        environment.pop("InnvtFrameworkRoot", None)
        if native_configuration is None:
            environment.pop("KanakkupillaSqlCipherNativeRoot", None)
        else:
            environment["KanakkupillaSqlCipherNativeRoot"] = native_configuration
        # The original child and synchronous recording children settle before
        # assertions or unittest cleanup; no timeout observer replaces the child.
        return subprocess.run(
            ["bash", str(APP_ROOT / "scripts/release/desktop/build-macos-app.sh"), "osx-arm64"],
            env=environment, text=True, capture_output=True, check=False,
        )

    @staticmethod
    def snapshot(path):
        # Only test-owned output is observed, without following an ownership link.
        metadata = path.lstat()
        identity = (
            metadata.st_dev, metadata.st_ino, metadata.st_mode,
            metadata.st_uid, metadata.st_gid, metadata.st_nlink,
            metadata.st_size, metadata.st_mtime_ns, metadata.st_ctime_ns,
        )
        if path.is_symlink():
            return identity, "link", os.readlink(path)
        if path.is_dir():
            return identity, "directory", tuple(
                (child.name, MacosCandidatePreservationTests.snapshot(child))
                for child in sorted(path.iterdir())
            )
        return identity, "file", path.read_bytes()

    def assert_existing_output_refused(self):
        before = self.snapshot(self.bundle)
        result = self.build()
        self.assertNotEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("fresh ARTIFACTS_ROOT", result.stderr)
        self.assertEqual(before, self.snapshot(self.bundle))
        self.assertFalse(self.sdk_entries.exists(), "The original SDK producer was entered.")

    def test_existing_bundle_and_all_owned_members_are_retained(self):
        resources = self.bundle / "Contents" / "Resources"
        resources.mkdir(parents=True)
        (resources / "retained.bin").write_bytes(b"previous qualified preview\x00")
        (self.bundle / "Contents" / "Info.plist").write_bytes(b"retained identity")
        self.assert_existing_output_refused()

    def test_existing_regular_file_is_retained(self):
        self.artifacts.mkdir()
        self.bundle.write_bytes(b"retained non-bundle original")
        self.assert_existing_output_refused()

    def test_existing_dangling_link_is_retained(self):
        self.artifacts.mkdir()
        self.bundle.symlink_to(self.root / "absent original target")
        self.assert_existing_output_refused()
        self.assertFalse((self.root / "absent original target").exists())

    def test_existing_live_link_and_its_target_are_retained(self):
        self.artifacts.mkdir()
        target = self.root / "retained target"
        target.mkdir()
        (target / "original").write_bytes(b"do not traverse or overwrite")
        self.bundle.symlink_to(target, target_is_directory=True)
        before_target = self.snapshot(target)
        self.assert_existing_output_refused()
        self.assertEqual(before_target, self.snapshot(target))

    def test_missing_native_configuration_refuses_before_output_or_tool_entry(self):
        result = self.build(native_configuration=None)
        self.assertNotEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("KanakkupillaSqlCipherNativeRoot", result.stderr)
        self.assertFalse(self.artifacts.exists())
        self.assertFalse(self.entries.exists())
        self.assertFalse(self.sdk_entries.exists())

    def test_empty_native_configuration_refuses_before_output_or_tool_entry(self):
        result = self.build(native_configuration="")
        self.assertNotEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertIn("KanakkupillaSqlCipherNativeRoot", result.stderr)
        self.assertFalse(self.artifacts.exists())
        self.assertFalse(self.entries.exists())
        self.assertFalse(self.sdk_entries.exists())

    def test_fresh_slot_retains_original_sdk_failure_without_native_tools(self):
        result = self.build()
        self.assertEqual(77, result.returncode, result.stdout + result.stderr)
        self.assertTrue(self.bundle.is_dir())
        self.assertEqual([], list(self.bundle.iterdir()))
        self.assertEqual(
            [str(APP_ROOT / "scripts/build/framework-sdk-phase.py"), "build"],
            self.sdk_entries.read_text(encoding="utf-8").splitlines(),
        )
        self.assertEqual(
            ["xmllint", "xmllint", "python3"],
            self.entries.read_text(encoding="utf-8").splitlines(),
        )


if __name__ == "__main__":
    unittest.main()
