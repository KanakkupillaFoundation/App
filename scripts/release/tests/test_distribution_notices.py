"""Exercise missing, altered and ambiguous notices in host artifact layouts."""

from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
import warnings
import zipfile


APP_ROOT = Path(__file__).resolve().parents[3]
VERIFIER = APP_ROOT / "scripts/release/verify-distribution-notices.py"
SOURCE_NOTICE = APP_ROOT / "packaging/licenses/THIRD-PARTY-NOTICES.txt"
DIRECTORY_PATHS = {
    "desktop": "dependency-licenses/THIRD-PARTY-NOTICES.txt",
    "ios": "dependency-licenses/THIRD-PARTY-NOTICES.txt",
    "macos": "Contents/Resources/dependency-licenses/THIRD-PARTY-NOTICES.txt",
}
ARCHIVE_PATHS = {
    "android-apk": "assets/dependency-licenses/THIRD-PARTY-NOTICES.txt",
    "android-aab": "base/assets/dependency-licenses/THIRD-PARTY-NOTICES.txt",
}


class DistributionNoticeTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="kanakkupilla-notices-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.expected = SOURCE_NOTICE.read_bytes()

    def verify(self, layout, artifact):
        return subprocess.run(
            [sys.executable, str(VERIFIER), "--layout", layout, str(artifact)],
            capture_output=True,
            text=True,
            timeout=20,
            check=False,
        )

    def make_directory(self, layout, content):
        artifact = self.root / (layout + " artifact with spaces")
        target = artifact / DIRECTORY_PATHS[layout]
        target.parent.mkdir(parents=True)
        target.write_bytes(content)
        return artifact, target

    def make_archive(self, layout, entries):
        artifact = self.root / (layout + " artifact with spaces.zip")
        with warnings.catch_warnings():
            warnings.simplefilter("ignore", UserWarning)
            with zipfile.ZipFile(artifact, "w") as archive:
                for name, content in entries:
                    archive.writestr(name, content)
        return artifact

    def test_complete_notice_passes_every_host_layout(self):
        for layout in DIRECTORY_PATHS:
            with self.subTest(layout=layout):
                artifact, _ = self.make_directory(layout, self.expected)
                result = self.verify(layout, artifact)
                self.assertEqual(0, result.returncode, result.stderr)
        for layout, entry in ARCHIVE_PATHS.items():
            with self.subTest(layout=layout):
                artifact = self.make_archive(layout, [(entry, self.expected)])
                result = self.verify(layout, artifact)
                self.assertEqual(0, result.returncode, result.stderr)

    def test_missing_directory_notice_is_rejected(self):
        artifact = self.root / "missing notice"
        artifact.mkdir()
        self.assertNotEqual(0, self.verify("ios", artifact).returncode)

    def test_empty_or_altered_directory_notice_is_rejected(self):
        artifact, target = self.make_directory("macos", b"")
        self.assertNotEqual(0, self.verify("macos", artifact).returncode)
        target.write_bytes(self.expected[:-1])
        self.assertNotEqual(0, self.verify("macos", artifact).returncode)

    def test_symlinked_directory_notice_is_rejected(self):
        artifact, target = self.make_directory("desktop", self.expected)
        sibling = self.root / "original notice.txt"
        shutil.move(target, sibling)
        target.symlink_to(sibling)
        self.assertNotEqual(0, self.verify("desktop", artifact).returncode)

    def test_missing_archive_notice_is_rejected(self):
        artifact = self.make_archive("android-apk", [("other.txt", self.expected)])
        self.assertNotEqual(0, self.verify("android-apk", artifact).returncode)

    def test_duplicate_or_case_colliding_archive_notice_is_rejected(self):
        entry = ARCHIVE_PATHS["android-aab"]
        for second_name in (entry, entry.upper()):
            with self.subTest(second_name=second_name):
                artifact = self.make_archive(
                    "android-aab", [(entry, self.expected), (second_name, self.expected)]
                )
                self.assertNotEqual(0, self.verify("android-aab", artifact).returncode)

    def test_same_length_altered_archive_notice_is_rejected(self):
        entry = ARCHIVE_PATHS["android-apk"]
        content = bytes([self.expected[0] ^ 1]) + self.expected[1:]
        artifact = self.make_archive("android-apk", [(entry, content)])
        self.assertNotEqual(0, self.verify("android-apk", artifact).returncode)


if __name__ == "__main__":
    unittest.main()
