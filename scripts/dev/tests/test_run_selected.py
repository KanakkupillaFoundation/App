"""Selected-device ownership and pre-erasure failure regressions."""

import importlib.util
import json
import os
from pathlib import Path
import plistlib
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch


HELPER = Path(__file__).resolve().parents[1] / "run-selected.py"
SPEC = importlib.util.spec_from_file_location("kanakkupilla_run_selected", HELPER)
LAUNCHER = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(LAUNCHER)


class SelectedDeviceTests(unittest.TestCase):
    def setUp(self):
        framework = tempfile.TemporaryDirectory(prefix="kanakkupilla-selected-framework-")
        self.addCleanup(framework.cleanup)
        self.framework_root = Path(framework.name)
        environment = patch.dict(os.environ, {"InnvtFrameworkRoot": str(self.framework_root),
                                              "DOTNET_EXE": "/selected-sdk/dotnet"})
        environment.start()
        self.addCleanup(environment.stop)

    def test_android_rejects_unsupported_target_before_installation(self):
        with patch.object(LAUNCHER, "run", side_effect=[
            subprocess.CompletedProcess([], 0, "List of devices attached\nemulator-5554\tdevice\n"),
            subprocess.CompletedProcess([], 0, "30\n"),
        ]) as command:
            with self.assertRaisesRegex(ValueError, "API 31"):
                LAUNCHER.selected_android(Path("sdk/platform-tools/adb"), ["emulator-5554"])
        self.assertEqual(2, command.call_count)

    def test_ios_same_selected_identity_is_installed_once(self):
        target = "EA01AA00-0CF0-44A0-A012-012345678901"
        data = {"devices": {"com.apple.CoreSimulator.SimRuntime.iOS-27-2": [
            {"udid": target, "state": "Booted", "isAvailable": True},
        ]}}
        with patch.object(LAUNCHER, "run", return_value=
                          subprocess.CompletedProcess([], 0, json.dumps(data))):
            self.assertEqual([target], LAUNCHER.selected_ios([target, target.lower()]))

    def test_ios_rejects_other_runtime_versions_before_installation(self):
        target = "EA01AA00-0CF0-44A0-A012-012345678901"
        for runtime in ("iOS-18-0", "iOS-26-5", "iOS-27-0", "iOS-27-1", "iOS-28-0"):
            with self.subTest(runtime=runtime):
                data = {"devices": {
                    f"com.apple.CoreSimulator.SimRuntime.{runtime}": [
                        {"udid": target, "state": "Booted", "isAvailable": True},
                    ],
                }}
                with patch.object(LAUNCHER, "run", return_value=
                                  subprocess.CompletedProcess([], 0, json.dumps(data))) as command:
                    with self.assertRaisesRegex(ValueError, r"iOS 27\.2"):
                        LAUNCHER.selected_ios([target])
                self.assertEqual(1, command.call_count)

    def test_later_platform_build_failure_preserves_all_selected_data(self):
        with tempfile.TemporaryDirectory(prefix="kanakkupilla-launch-") as directory:
            workspace = Path(directory) / "workspace with spaces"
            workspace.mkdir()
            (workspace / "Kanakkupilla.slnx").write_text("fixture", encoding="utf-8")
            apk = workspace / ("src/Kanakkupilla.Platform.Android/bin/Debug/"
                               f"net10.0-android/{LAUNCHER.BUNDLE_ID}-Signed.apk")
            apk.parent.mkdir(parents=True)
            apk.write_bytes(b"fixture")
            original_directory = Path.cwd()
            self.addCleanup(os.chdir, original_directory)
            calls = []

            def run(command, **kwargs):
                calls.append(list(map(str, command)))
                if list(map(str, command[1:3])) == ["dump", "badging"]:
                    return subprocess.CompletedProcess(command, 0,
                        "package: name='com.kanakkupilla.kanakkupilla.development' versionCode='1'\n")
                return subprocess.CompletedProcess(command, 0)

            with patch.object(sys, "argv", [str(HELPER), "--workspace", str(workspace),
                                           "--android", "emulator-5554", "--ios", "selected",
                                           "--clean"]), \
                    patch.object(LAUNCHER, "selected_android", return_value=["emulator-5554"]), \
                    patch.object(LAUNCHER, "selected_ios", return_value=["selected"]), \
                    patch.object(LAUNCHER, "selected_aapt2", return_value=Path("aapt2")), \
                    patch.object(LAUNCHER, "build_artifact", side_effect=[apk,
                        subprocess.CalledProcessError(1, ["canonical-ios-phase"])]) as build, \
                    patch.object(LAUNCHER, "run", side_effect=run):
                with self.assertRaises(subprocess.CalledProcessError):
                    LAUNCHER.main()
            self.assertEqual(["Android", "iOS"], [call.args[-1] for call in build.call_args_list])
            self.assertEqual(1, len(calls))
            self.assertEqual("dump", calls[0][1])
            self.assertEqual(workspace.resolve(), Path.cwd())
            os.chdir(original_directory)

    def test_apk_reader_refuses_missing_malformed_installed_and_duplicate_package_records(self):
        outputs = (
            "",
            "package: invalid\n",
            "package: name='com.kanakkupilla.kanakkupilla' versionCode='1'\n",
            "package: name='com.kanakkupilla.kanakkupilla.development'\npackage: name='another.app'\n",
        )
        for output in outputs:
            with self.subTest(output=output), patch.object(LAUNCHER, "run", return_value=
                    subprocess.CompletedProcess([], 0, output)) as command:
                with self.assertRaisesRegex(ValueError, "Development identity"):
                    LAUNCHER.verify_android_development_identity(Path("aapt2"), Path("development.apk"))
                self.assertEqual(1, command.call_count)
                self.assertEqual([Path("aapt2"), "dump", "badging", Path("development.apk")],
                                 command.call_args.args[0])

    def test_automatic_aapt2_selection_excludes_preview_and_uses_numeric_stable_order(self):
        with tempfile.TemporaryDirectory(prefix="kanakkupilla-build-tools-") as directory:
            sdk = Path(directory)
            executable = "aapt2.exe" if os.name == "nt" else "aapt2"
            for version in ("9.0.0", "10.0.0", "11.0.0-rc1"):
                tool = sdk / "build-tools" / version / executable
                tool.parent.mkdir(parents=True)
                tool.write_bytes(b"fixture")
                tool.chmod(0o755)
            self.assertEqual(sdk / "build-tools/10.0.0" / executable, LAUNCHER.selected_aapt2(sdk))
            explicit = sdk / "build-tools/9.0.0" / executable
            self.assertEqual(explicit, LAUNCHER.selected_aapt2(sdk, explicit))
            with self.assertRaisesRegex(ValueError, "unavailable"):
                LAUNCHER.selected_aapt2(sdk, sdk / "missing")

    def test_development_apk_filename_never_authorizes_installed_manifest_or_target_mutation(self):
        with tempfile.TemporaryDirectory(prefix="kanakkupilla-launch-identity-") as directory:
            workspace = Path(directory)
            (workspace / "Kanakkupilla.slnx").write_text("fixture", encoding="utf-8")
            apk = workspace / ("src/Kanakkupilla.Platform.Android/bin/Debug/net10.0-android/"
                               "com.kanakkupilla.kanakkupilla.development-Signed.apk")
            apk.parent.mkdir(parents=True)
            apk.write_bytes(b"fixture")
            self.addCleanup(os.chdir, Path.cwd())
            calls = []

            def run(command, **kwargs):
                calls.append(list(map(str, command)))
                return subprocess.CompletedProcess(command, 0,
                    "package: name='com.kanakkupilla.kanakkupilla' versionCode='1'\n")

            with patch.object(sys, "argv", [str(HELPER), "--workspace", str(workspace),
                                           "--android", "emulator-5580", "--clean"]), \
                    patch.object(LAUNCHER, "selected_android", return_value=["emulator-5580"]), \
                    patch.object(LAUNCHER, "selected_aapt2", return_value=Path("aapt2")), \
                    patch.object(LAUNCHER, "build_artifact", return_value=apk), \
                    patch.object(LAUNCHER, "run", side_effect=run):
                with self.assertRaisesRegex(ValueError, "Development identity"):
                    LAUNCHER.main()
            self.assertEqual(1, len(calls))
            self.assertEqual(["aapt2", "dump", "badging", str(apk)], calls[0])

    def test_android_clean_install_and_launch_only_touch_verified_development_package(self):
        with tempfile.TemporaryDirectory(prefix="kanakkupilla-launch-development-") as directory:
            workspace = Path(directory)
            (workspace / "Kanakkupilla.slnx").write_text("fixture", encoding="utf-8")
            apk = workspace / ("src/Kanakkupilla.Platform.Android/bin/Debug/net10.0-android/"
                               "com.kanakkupilla.kanakkupilla.development-Signed.apk")
            apk.parent.mkdir(parents=True)
            apk.write_bytes(b"fixture")
            self.addCleanup(os.chdir, Path.cwd())
            calls = []

            def run(command, **kwargs):
                fields = list(map(str, command))
                calls.append(fields)
                if fields[1:3] == ["dump", "badging"]:
                    output = "package: name='com.kanakkupilla.kanakkupilla.development' versionCode='1'\n"
                elif "path" in fields:
                    output = "package:/data/app/development/base.apk\n"
                else:
                    output = ""
                return subprocess.CompletedProcess(command, 0, output)

            with patch.object(sys, "argv", [str(HELPER), "--workspace", str(workspace),
                                           "--android", "emulator-5580", "--clean"]), \
                    patch.object(LAUNCHER, "selected_android", return_value=["emulator-5580"]), \
                    patch.object(LAUNCHER, "selected_aapt2", return_value=Path("aapt2")), \
                    patch.object(LAUNCHER, "build_artifact", return_value=apk), \
                    patch.object(LAUNCHER, "run", side_effect=run):
                LAUNCHER.main()
            self.assertEqual("com.kanakkupilla.kanakkupilla.development", LAUNCHER.BUNDLE_ID)
            self.assertEqual(5, len(calls))
            self.assertEqual("dump", calls[0][1])
            for fields in calls[1:]:
                self.assertEqual(["-s", "emulator-5580"], fields[1:3])
                self.assertNotIn("com.kanakkupilla.kanakkupilla", fields)
            self.assertEqual(["uninstall", LAUNCHER.BUNDLE_ID], calls[2][3:])
            self.assertEqual(["install", "-r", str(apk)], calls[3][3:])
            self.assertIn(LAUNCHER.BUNDLE_ID, calls[4])

    def test_ios_installed_bundle_metadata_refuses_before_clean_or_install(self):
        with tempfile.TemporaryDirectory(prefix="kanakkupilla-launch-ios-identity-") as directory:
            workspace = Path(directory)
            (workspace / "Kanakkupilla.slnx").write_text("fixture", encoding="utf-8")
            app = workspace / ("src/Kanakkupilla.Platform.iOS/bin/Debug/net10.0-ios/"
                               "iossimulator-arm64/Kanakkupilla.Platform.iOS.app")
            app.mkdir(parents=True)
            with (app / "Info.plist").open("wb") as stream:
                plistlib.dump({"CFBundleIdentifier": "com.kanakkupilla.kanakkupilla"}, stream)
            self.addCleanup(os.chdir, Path.cwd())
            with patch.object(sys, "argv", [str(HELPER), "--workspace", str(workspace),
                                           "--ios", "selected", "--clean"]), \
                    patch.object(LAUNCHER, "selected_ios", return_value=["selected"]), \
                    patch.object(LAUNCHER, "build_artifact", return_value=app) as build, \
                    patch.object(LAUNCHER, "run", return_value=
                                 subprocess.CompletedProcess([], 0)) as command:
                with self.assertRaisesRegex(ValueError, "Unexpected iOS bundle identity"):
                    LAUNCHER.main()
            command.assert_not_called()
            self.assertEqual("iOS", build.call_args.args[-1])

    def test_old_valid_development_apk_cannot_replace_a_missing_current_capture(self):
        with tempfile.TemporaryDirectory(prefix="kanakkupilla-stale-apk-") as directory:
            workspace = Path(directory)
            (workspace / "Kanakkupilla.slnx").write_text("fixture", encoding="utf-8")
            old = workspace / ("src/Kanakkupilla.Platform.Android/bin/Debug/net10.0-android/"
                               f"{LAUNCHER.BUNDLE_ID}-Signed.apk")
            old.parent.mkdir(parents=True)
            old.write_bytes(b"older valid Development APK")
            self.addCleanup(os.chdir, Path.cwd())
            calls = []

            def process(command, **kwargs):
                fields = list(map(str, command))
                calls.append(fields)
                if fields[1].endswith("framework-sdk-phase.py"):
                    # A successful process with no receipt is not a capture.
                    self.assertIn("output", kwargs)
                    return subprocess.CompletedProcess(fields, 0)
                self.assertTrue(fields[1].endswith("sdk-build-output.py"))
                receipt = Path(fields[-3])
                self.assertEqual(b"", receipt.read_bytes())
                raise subprocess.CalledProcessError(1, fields)

            with patch.object(sys, "argv", [str(HELPER), "--workspace", str(workspace),
                                           "--android", "emulator-5580", "--clean"]), \
                    patch.object(LAUNCHER, "selected_android", return_value=["emulator-5580"]), \
                    patch.object(LAUNCHER, "selected_aapt2", return_value=Path("aapt2")), \
                    patch.object(LAUNCHER, "run", side_effect=process):
                with self.assertRaises(subprocess.CalledProcessError):
                    LAUNCHER.main()
            self.assertEqual(2, len(calls))
            self.assertEqual(b"older valid Development APK", old.read_bytes())
            self.assertFalse(any("uninstall" in call or "install" in call for call in calls))

    def test_exact_current_receipt_selects_relocated_apk_before_clean_and_install(self):
        with tempfile.TemporaryDirectory(prefix="kanakkupilla-current-apk-") as directory:
            workspace = Path(directory).resolve()
            (workspace / "Kanakkupilla.slnx").write_text("fixture", encoding="utf-8")
            apk = workspace / "evaluated output/current-development.apk"
            apk.parent.mkdir()
            apk.write_bytes(b"current APK")
            self.addCleanup(os.chdir, Path.cwd())
            original = '{"receipt":"this launched phase only"}\n'
            calls = []

            def process(command, **kwargs):
                fields = list(map(str, command))
                calls.append(fields)
                if fields[1].endswith("framework-sdk-phase.py"):
                    self.assertEqual("android-development", fields[fields.index("--artifact-profile") + 1])
                    self.assertEqual("Debug", fields[fields.index("--configuration") + 1])
                    self.assertNotIn("--runtime-identifier", fields)
                    kwargs["output"].write(original)
                    return subprocess.CompletedProcess(fields, 0)
                if fields[1].endswith("sdk-build-output.py"):
                    receipt = Path(fields[-3])
                    self.assertEqual(original, receipt.read_text())
                    self.assertEqual("android", fields[-2])
                    self.assertEqual("apk", fields[-1])
                    self.assertIn("apk:file:.apk", fields)
                    self.assertIn("Configuration=Debug", fields)
                    self.assertIn("TargetFramework=net10.0-android", fields)
                    self.assertIn("KanakkupillaSdkBuildArtifactProfile=android-development", fields)
                    project = workspace / "src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj"
                    self.assertIn(f"InnvtSdkBuildArtifactProject={project}", fields)
                    self.assertEqual([receipt], list(receipt.parent.glob("*.sdk-receipt.json")))
                    return subprocess.CompletedProcess(fields, 0, str(apk) + "\n")
                if fields[1:3] == ["dump", "badging"]:
                    self.assertEqual(str(apk), fields[-1])
                    value = f"package: name='{LAUNCHER.BUNDLE_ID}' versionCode='1'\n"
                elif "path" in fields:
                    value = "package:/data/app/development/base.apk\n"
                else:
                    value = ""
                return subprocess.CompletedProcess(fields, 0, value)

            with patch.object(sys, "argv", [str(HELPER), "--workspace", str(workspace),
                                           "--android", "emulator-5580", "--clean"]), \
                    patch.object(LAUNCHER, "selected_android", return_value=["emulator-5580"]), \
                    patch.object(LAUNCHER, "selected_aapt2", return_value=Path("aapt2")), \
                    patch.object(LAUNCHER, "run", side_effect=process):
                LAUNCHER.main()
            self.assertEqual(7, len(calls))
            self.assertEqual(["uninstall", LAUNCHER.BUNDLE_ID], calls[4][3:])
            self.assertEqual(["install", "-r", str(apk)], calls[5][3:])
            self.assertIn(LAUNCHER.BUNDLE_ID, calls[6])

    def test_ios_current_receipt_keeps_original_simulator_tuple_and_relocated_bundle(self):
        with tempfile.TemporaryDirectory(prefix="kanakkupilla-current-ios-") as directory:
            workspace = Path(directory)
            (workspace / "Kanakkupilla.slnx").write_text("fixture", encoding="utf-8")
            app = workspace / "evaluated output/Current.app"
            app.mkdir(parents=True)
            with (app / "Info.plist").open("wb") as stream:
                plistlib.dump({"CFBundleIdentifier": LAUNCHER.BUNDLE_ID}, stream)
            self.addCleanup(os.chdir, Path.cwd())
            calls = []

            def process(command, **kwargs):
                fields = list(map(str, command))
                calls.append(fields)
                if fields[1].endswith("framework-sdk-phase.py"):
                    self.assertEqual("iossimulator-arm64", fields[fields.index("--runtime-identifier") + 1])
                    self.assertEqual("ios", fields[fields.index("--artifact-profile") + 1])
                    kwargs["output"].write('{"receipt":"this iOS phase"}\n')
                    return subprocess.CompletedProcess(fields, 0)
                if fields[1].endswith("sdk-build-output.py"):
                    self.assertEqual('{"receipt":"this iOS phase"}\n', Path(fields[-3]).read_text())
                    self.assertIn("bundle:directory:.app", fields)
                    self.assertIn("RuntimeIdentifier=iossimulator-arm64", fields)
                    self.assertIn("TargetFramework=net10.0-ios", fields)
                    self.assertEqual(["ios", "bundle"], fields[-2:])
                    return subprocess.CompletedProcess(fields, 0, str(app) + "\n")
                return subprocess.CompletedProcess(fields, 0, "")

            with patch.object(sys, "argv", [str(HELPER), "--workspace", str(workspace), "--ios", "selected"]), \
                    patch.object(LAUNCHER, "selected_ios", return_value=["selected"]), \
                    patch.object(LAUNCHER, "run", side_effect=process):
                LAUNCHER.main()
            self.assertEqual(4, len(calls))
            self.assertEqual(["xcrun", "simctl", "install", "selected", str(app)], calls[2])
            self.assertEqual(["xcrun", "simctl", "launch", "selected", LAUNCHER.BUNDLE_ID], calls[3])

    def test_failed_current_phase_retains_its_partial_receipt_without_reading_an_older_one(self):
        with tempfile.TemporaryDirectory(prefix="kanakkupilla-failed-phase-") as directory:
            workspace = Path(directory)
            receipts = workspace / "artifacts/packages/selected-device-launches"
            receipts.mkdir(parents=True)
            old = receipts / "android-old.sdk-receipt.json"
            old.write_text('{"receipt":"older successful phase"}\n')
            calls = []

            def process(command, **kwargs):
                calls.append(command)
                kwargs["output"].write("original partial failure output")
                raise subprocess.CalledProcessError(1, command)

            with patch.object(LAUNCHER, "run", side_effect=process):
                with self.assertRaises(subprocess.CalledProcessError):
                    LAUNCHER.build_artifact(workspace, self.framework_root, Path("/selected-sdk/dotnet"), "Android")
            self.assertEqual(1, len(calls))
            current = [p for p in receipts.iterdir() if p != old]
            self.assertEqual(1, len(current))
            self.assertEqual("original partial failure output", current[0].read_text())
            self.assertEqual('{"receipt":"older successful phase"}\n', old.read_text())

    def test_reader_output_must_be_one_available_artifact_inside_this_consumer(self):
        with tempfile.TemporaryDirectory(prefix="kanakkupilla-reader-output-") as directory:
            workspace = Path(directory)
            for output in ("relative.apk\n", "one.apk\ntwo.apk\n", str(workspace / "missing.apk") + "\n"):
                with self.subTest(output=output):
                    def process(command, **kwargs):
                        if "output" in kwargs:
                            kwargs["output"].write('{"receipt":"current"}\n')
                        return subprocess.CompletedProcess(command, 0, output)
                    with patch.object(LAUNCHER, "run", side_effect=process):
                        with self.assertRaises((ValueError, OSError)):
                            LAUNCHER.build_artifact(workspace, self.framework_root,
                                                    Path("/selected-sdk/dotnet"), "Android")


if __name__ == "__main__":
    unittest.main()
