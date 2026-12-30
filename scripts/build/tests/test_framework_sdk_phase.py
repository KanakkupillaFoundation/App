# SPDX-License-Identifier: MIT
"""UNRUN source cases: pure phase data/routing and recorded package output only."""
import contextlib
import importlib.util
import io
import os
import sys
import tempfile
from pathlib import Path
from types import SimpleNamespace
import unittest
from unittest.mock import patch


def load(path, name):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


SCRIPTS = Path(__file__).resolve().parents[2]
phase = load(SCRIPTS / "build/framework-sdk-phase.py", "kanakkupilla_phase_cases")
audit = load(SCRIPTS / "quality/audit-nuget.py", "kanakkupilla_audit_cases")


def canonical_policy():
    # Exercise the installed shared validator, rather than reproduce its policy.
    # This fixture requires the same explicit trusted Framework root as the caller.
    bootstrap = phase.canonical_bootstrap(os.environ.get("InnvtFrameworkRoot"))
    scripts = bootstrap.parent
    sys.path.insert(0, str(scripts))
    try:
        policy = load(scripts / "sdk_phase.py", "kanakkupilla_actual_shared_phase_cases")
    finally:
        sys.path.pop(0)
    return policy, scripts.parent


class PreparedPhaseCallerTests(unittest.TestCase):
    def test_workload_restore_format_and_real_test_share_one_release_tuple(self):
        plan = phase.make_plan("core-test", "tests/Infrastructure.csproj", "Release",
                               "/consumer/artifacts/framework-build", workload=True)
        self.assertEqual(plan, {
            "schema": "innvt.prepared-sdk-phase.v1",
            "project": "tests/Infrastructure.csproj",
            "properties": {"Configuration": "Release",
                           "InnvtBuildArtifactsBase": "/consumer/artifacts/framework-build"},
            "steps": [{"kind": "workload-restore"}, {"kind": "restore"},
                      {"kind": "format-verify"}, {"kind": "test", "maxCpuCount": 1}],
        })

    def test_solution_no_build_test_has_a_real_preceding_build(self):
        plan = phase.make_plan("solution-quality", "Kanakkupilla.slnx", "Release", "/consumer/artifacts")
        self.assertEqual(plan["steps"], [
            {"kind": "restore"}, {"kind": "format-verify"},
            {"kind": "build", "maxCpuCount": 1},
            {"kind": "test", "maxCpuCount": 1, "noBuild": True},
        ])
        self.assertNotIn("RuntimeIdentifier", plan["properties"])

    def test_build_all_keeps_explicit_form_of_old_debug_default(self):
        plan = phase.make_plan("build", "Kanakkupilla.slnx", "Debug", "/consumer/artifacts")
        self.assertEqual(plan["properties"]["Configuration"], "Debug")
        self.assertEqual(plan["steps"], [{"kind": "restore"}, {"kind": "build", "maxCpuCount": 1}])

    def test_audit_selects_package_report_after_its_own_restore(self):
        plan = phase.make_plan("audit", "project.csproj", "Release", "/consumer/artifacts")
        self.assertEqual(plan["steps"], [{"kind": "restore"}, {"kind": "package-vulnerabilities"}])
        self.assertEqual(plan["stdoutStep"], 1)
        self.assertEqual(phase.make_plan("workload", "project.csproj", "Release", "/consumer/artifacts")["steps"],
                         [{"kind": "workload-restore"}])

    def test_owned_key_and_native_rid_go_to_one_canonical_phase_command(self):
        args = SimpleNamespace(dotnet="/sdk/dotnet", runtime_identifier="linux-arm64",
                               target_framework="net10.0", native_root="/native/run01",
                               linux_architecture="aarch64", **{"property": ["DesktopPlatform=generic"]})
        self.assertEqual(phase.command(args, Path("/consumer"), Path("/framework/scripts/bootstrap-owned-sdk.py"),
                                       Path("/consumer/phase.json")), [
            phase.sys.executable, "/framework/scripts/bootstrap-owned-sdk.py",
            "--consumer-root", "/consumer", "--consumer-name", "Kanakkupilla",
            "--dotnet", "/sdk/dotnet", "--host-config", "/consumer/nuget.config",
            "--owned-source-key", "innvt-owned-sqlitecore", "--", "phase", "/consumer/phase.json",
            "-p:RuntimeIdentifier=linux-arm64", "-p:TargetFramework=net10.0",
            "-p:InnvtSqlCipherNativeRoot=/native/run01", "-p:KanakkupillaSqlCipherNativeRoot=/native/run01",
            "-p:InnvtSqlCipherLinuxArchitecture=aarch64", "-p:KanakkupillaSqlCipherLinuxArchitecture=aarch64",
            "-p:DesktopPlatform=generic",
        ])

    def test_default_host_cache_location_preserves_bootstrap_arguments(self):
        expected = [phase.sys.executable, "/framework/scripts/bootstrap-owned-sdk.py",
                    "--consumer-root", "/consumer", "--consumer-name", "Kanakkupilla",
                    "--dotnet", "/sdk/dotnet", "--host-config", "/consumer/nuget.config",
                    "--owned-source-key", "innvt-owned-sqlitecore", "--", "phase", "/consumer/phase.json"]
        for selection in ({}, {"host_cache_root": None}):
            with self.subTest(selection=selection):
                args = SimpleNamespace(dotnet="/sdk/dotnet", runtime_identifier=None,
                                       target_framework=None, native_root=None,
                                       linux_architecture=None, **{"property": []}, **selection)
                self.assertEqual(phase.command(args, Path("/consumer"),
                                               Path("/framework/scripts/bootstrap-owned-sdk.py"),
                                               Path("/consumer/phase.json")), expected)

    def test_explicit_host_cache_root_precedes_phase_separator_and_keeps_host_operands(self):
        args = SimpleNamespace(dotnet="/sdk/dotnet", host_cache_root="/external/owned SDK cache",
                               runtime_identifier="linux-arm64", target_framework="net10.0",
                               native_root="/native/run01", linux_architecture="aarch64",
                               **{"property": ["DesktopPlatform=generic"]})
        self.assertEqual(phase.command(args, Path("/consumer"), Path("/framework/scripts/bootstrap-owned-sdk.py"),
                                       Path("/consumer/phase.json")), [
            phase.sys.executable, "/framework/scripts/bootstrap-owned-sdk.py",
            "--consumer-root", "/consumer", "--consumer-name", "Kanakkupilla",
            "--dotnet", "/sdk/dotnet", "--host-config", "/consumer/nuget.config",
            "--owned-source-key", "innvt-owned-sqlitecore",
            "--host-cache-root", "/external/owned SDK cache", "--", "phase", "/consumer/phase.json",
            "-p:RuntimeIdentifier=linux-arm64", "-p:TargetFramework=net10.0",
            "-p:InnvtSqlCipherNativeRoot=/native/run01", "-p:KanakkupillaSqlCipherNativeRoot=/native/run01",
            "-p:InnvtSqlCipherLinuxArchitecture=aarch64", "-p:KanakkupillaSqlCipherLinuxArchitecture=aarch64",
            "-p:DesktopPlatform=generic",
        ])

    def test_artifact_profile_binds_the_actual_shared_owned_stage_after_one_build(self):
        policy, framework = canonical_policy()
        with tempfile.TemporaryDirectory() as directory:
            consumer = Path(directory)
            plan = phase.make_plan("build", "src/Host.csproj", "Release", str(consumer / "artifacts"),
                                   artifact_profile="desktop")
            actual = policy.PreparedPhase(phase.json.dumps(plan).encode(), consumer, framework,
                                          {"RuntimeIdentifier": "linux-x64", "TargetFramework": "net10.0"})
            stage = consumer / "owned-preparation"
            stage.mkdir()
            actual.bind_build_artifact_output(stage)
            self.assertEqual(actual.build_artifact_manifest, stage / "sdk-build-artifacts.paths")
            self.assertEqual(actual.properties["InnvtSdkBuildArtifactProject"], str(consumer / "src/Host.csproj"))
            self.assertEqual(actual.properties["InnvtSdkBuildArtifactProfile"], "desktop")
            self.assertEqual(actual.properties["RuntimeIdentifier"], "linux-x64")
            restore = actual.arguments(actual.steps[0], consumer / "NuGet.Config", index=0,
                                       scope="Kanakkupilla", cache=consumer / "cache")
            self.assertIn("-p:TargetFramework=net10.0", restore)
            self.assertIn("-p:RuntimeIdentifier=linux-x64", restore)
            base = {"PATH": "/usr/bin", "NUGET_HTTP_CACHE_PATH": str(consumer / "http"),
                    "NUGET_PLUGINS_CACHE_PATH": str(consumer / "plugins")}
            environment = actual.environment(base, "/sdk/dotnet", "Kanakkupilla",
                                             consumer / "NuGet.Config", consumer / "cache")
            self.assertEqual(environment["TargetFramework"], "net10.0")
            self.assertEqual(environment["RuntimeIdentifier"], "linux-x64")

    def test_actual_shared_policy_rejects_publish_only_artifact_capture_before_sdk_work(self):
        policy, framework = canonical_policy()
        with tempfile.TemporaryDirectory() as directory:
            consumer = Path(directory)
            plan = phase.make_plan("publish", "src/Android.csproj", "Release", str(consumer / "artifacts"),
                                   artifact_profile="android-signed-aab")
            plan["steps"][-1]["noBuild"] = True
            with self.assertRaises(RuntimeError):
                policy.PreparedPhase(phase.json.dumps(plan).encode(), consumer, framework,
                                     {"TargetFramework": "net10.0-android"})

    def test_development_apk_uses_the_existing_android_default_set_without_ci_or_runtime_overrides(self):
        policy, framework = canonical_policy()
        with tempfile.TemporaryDirectory() as directory:
            consumer = Path(directory)
            plan = phase.make_plan("build", "src/Android.csproj", "Debug", str(consumer / "artifacts"),
                                   artifact_profile="android-development")
            self.assertEqual(plan["properties"]["KanakkupillaSdkBuildArtifactProfile"], "android-development")
            self.assertEqual(plan["properties"]["InnvtSdkBuildArtifactProfile"], "android")
            self.assertEqual(plan["expectedArtifactRuntimeIdentifiers"], ["android-arm64", "android-x64"])
            self.assertEqual(plan["steps"], [{"kind": "restore"}, {"kind": "build", "maxCpuCount": 1}])
            actual = policy.PreparedPhase(phase.json.dumps(plan).encode(), consumer, framework,
                                          {"TargetFramework": "net10.0-android"})
            self.assertEqual(actual.artifact_capture, {"index": 1, "kind": "build", "target": "Build"})
            self.assertNotIn("RuntimeIdentifier", actual.properties)
            self.assertNotIn("RuntimeIdentifiers", actual.properties)
            self.assertEqual(actual.properties["InnvtSdkBuildArtifactExpectedRuntimeIdentifiers"],
                             "android-arm64,android-x64")
            self.assertNotIn("AndroidPackageFormat", actual.properties)
            self.assertNotIn("AndroidPackageFormats", actual.properties)

    def test_development_apk_profile_refuses_release_and_publish_instead_of_changing_package_policy(self):
        for profile, configuration in (("build", "Release"), ("publish", "Debug"), ("publish", "Release")):
            with self.subTest(profile=profile, configuration=configuration), self.assertRaises(ValueError):
                phase.make_plan(profile, "src/Android.csproj", configuration, "/consumer/artifacts",
                                artifact_profile="android-development")

    def test_run_ef_and_tool_are_refused_instead_of_reusing_a_closed_cache(self):
        for profile in ("run", "ef", "tool"):
            with self.subTest(profile=profile), self.assertRaises(ValueError):
                phase.make_plan(profile, "project.csproj", "Release", "/consumer/artifacts")

    def test_android_publish_captures_its_original_publish_without_a_forced_scalar_rid(self):
        policy, framework = canonical_policy()
        with tempfile.TemporaryDirectory() as directory:
            consumer = Path(directory)
            plan = phase.make_plan("publish", "src/Android.csproj", "Release", str(consumer / "artifacts"),
                                   artifact_profile="android-signed-aab")
            actual = policy.PreparedPhase(phase.json.dumps(plan).encode(), consumer, framework,
                                          {"TargetFramework": "net10.0-android"})
            self.assertEqual(actual.artifact_capture, {"index": 1, "kind": "publish", "target": "Publish"})
            self.assertEqual([step["kind"] for step in actual.steps], ["restore", "publish"])
            self.assertNotIn("noBuild", actual.steps[-1])
            self.assertNotIn("RuntimeIdentifier", actual.properties)
            self.assertNotIn("RuntimeIdentifiers", actual.properties)
            self.assertEqual(actual.properties["InnvtSdkBuildArtifactExpectedRuntimeIdentifiers"],
                             "android-arm64,android-x64")
            restore = actual.arguments(actual.steps[0], consumer / "NuGet.Config", index=0,
                                       scope="Kanakkupilla", cache=consumer / "cache")
            publish = actual.arguments(actual.steps[1], consumer / "NuGet.Config", index=1,
                                       scope="Kanakkupilla", cache=consumer / "cache")
            self.assertNotIn("-p:TargetFramework=net10.0-android", restore)
            self.assertFalse(any(value.startswith(("-p:RuntimeIdentifier=", "-p:RuntimeIdentifiers="))
                                 for value in restore))
            self.assertIn("-p:TargetFramework=net10.0-android", publish)
            self.assertIn("-p:InnvtSdkBuildArtifactExpectedRuntimeIdentifiers=android-arm64%2Candroid-x64", publish)
            base = {"PATH": "/usr/bin", "NUGET_HTTP_CACHE_PATH": str(consumer / "http"),
                    "NUGET_PLUGINS_CACHE_PATH": str(consumer / "plugins")}
            environment = actual.environment(base, "/sdk/dotnet", "Kanakkupilla",
                                             consumer / "NuGet.Config", consumer / "cache")
            self.assertFalse({"targetframework", "runtimeidentifier", "runtimeidentifiers"} &
                             {key.casefold() for key in environment})

    def test_macos_no_incremental_capture_is_the_actual_rebuild_hook(self):
        policy, framework = canonical_policy()
        with tempfile.TemporaryDirectory() as directory:
            consumer = Path(directory)
            plan = phase.make_plan("build", "src/Desktop.csproj", "Release", str(consumer / "artifacts"),
                                   artifact_profile="macos", no_incremental=True)
            actual = policy.PreparedPhase(phase.json.dumps(plan).encode(), consumer, framework,
                                          {"TargetFramework": "net10.0-macos", "DesktopRuntimeIdentifier": "osx-arm64",
                                           "DesktopPlatform": "macos"})
            self.assertEqual(actual.artifact_capture, {"index": 1, "kind": "build", "target": "Rebuild"})
            arguments = actual.arguments(actual.steps[-1], consumer / "NuGet.Config", index=1,
                                         scope="Kanakkupilla", cache=consumer / "cache")
            self.assertIn("--no-incremental", arguments)
            self.assertIn("-p:InnvtSdkBuildArtifactCaptureTarget=Rebuild", arguments)
            self.assertEqual(actual.artifact_profile, "desktop")
            self.assertEqual(actual.properties["TargetFramework"], "net10.0-macos")
            self.assertEqual(actual.properties["DesktopRuntimeIdentifier"], "osx-arm64")
            self.assertNotIn("RuntimeIdentifier", actual.properties)
            restore = actual.arguments(actual.steps[0], consumer / "NuGet.Config", index=0,
                                       scope="Kanakkupilla", cache=consumer / "cache")
            self.assertNotIn("-p:TargetFramework=net10.0-macos", restore)
            self.assertIn("-p:TargetFramework=net10.0-macos", arguments)
            self.assertIn("-p:DesktopRuntimeIdentifier=osx-arm64", restore)
            self.assertIn("-p:DesktopRuntimeIdentifier=osx-arm64", arguments)
            base = {"PATH": "/usr/bin", "NUGET_HTTP_CACHE_PATH": str(consumer / "http"),
                    "NUGET_PLUGINS_CACHE_PATH": str(consumer / "plugins")}
            environment = actual.environment(base, "/sdk/dotnet", "Kanakkupilla",
                                             consumer / "NuGet.Config", consumer / "cache")
            self.assertFalse({"targetframework", "runtimeidentifier"} &
                             {key.casefold() for key in environment})
            self.assertEqual(environment["DesktopRuntimeIdentifier"], "osx-arm64")

    def test_supported_ios_rids_project_restore_without_changing_build_declarations(self):
        policy, framework = canonical_policy()
        with tempfile.TemporaryDirectory() as directory:
            consumer = Path(directory)
            plan = phase.make_plan("build", "src/iOS.csproj", "Release", str(consumer / "artifacts"),
                                   artifact_profile="ios")
            for rid in ("ios-arm64", "iossimulator-arm64", "iossimulator-x64"):
                with self.subTest(rid=rid):
                    actual = policy.PreparedPhase(phase.json.dumps(plan).encode(), consumer, framework,
                                                  {"TargetFramework": "net10.0-ios", "RuntimeIdentifier": rid})
                    declared = dict(actual.properties)
                    restore = actual.arguments(actual.steps[0], consumer / "NuGet.Config", index=0,
                                               scope="Kanakkupilla", cache=consumer / "cache")
                    build = actual.arguments(actual.steps[1], consumer / "NuGet.Config", index=1,
                                             scope="Kanakkupilla", cache=consumer / "cache")
                    self.assertEqual(restore.count("-p:_iOSRuntimeIdentifier=" + rid), 1)
                    self.assertNotIn("-p:TargetFramework=net10.0-ios", restore)
                    self.assertNotIn("-p:RuntimeIdentifier=" + rid, restore)
                    self.assertIn("-p:TargetFramework=net10.0-ios", build)
                    self.assertEqual(build.count("-p:RuntimeIdentifier=" + rid), 1)
                    self.assertFalse(any(value.startswith("-p:_iOSRuntimeIdentifier=") for value in build))
                    base = {"PATH": "/usr/bin", "NUGET_HTTP_CACHE_PATH": str(consumer / "http"),
                            "NUGET_PLUGINS_CACHE_PATH": str(consumer / "plugins")}
                    environment = actual.environment(base, "/sdk/dotnet", "Kanakkupilla",
                                                     consumer / "NuGet.Config", consumer / "cache")
                    self.assertFalse({"targetframework", "runtimeidentifier", "_iosruntimeidentifier"} &
                                     {key.casefold() for key in environment})
                    self.assertEqual(actual.properties, declared)

    def test_native_tuple_ingress_refuses_conflicts_and_preserves_neutral_compatibility(self):
        policy, framework = canonical_policy()
        with tempfile.TemporaryDirectory() as directory:
            consumer = Path(directory)
            selections = (
                ("ios", "net10.0-ios", {"RuntimeIdentifier": "iossimulator-arm64"}),
                ("android-ci", "net10.0-android", {}),
                ("macos", "net10.0-macos", {"DesktopPlatform": "macos", "DesktopRuntimeIdentifier": "osx-arm64"}),
            )
            inference_controls = (
                ("uSeCuRrEnTrUnTiMeIdEnTiFiEr", "true"),
                ("tArGeTFrAmEwOrKiDeNtIfIeR", ".NETCoreApp"),
                ("tArGeTFrAmEwOrKvErSiOn", "v10.0"),
                ("tArGeTpLaTfOrMiDeNtIfIeR", "ios"),
                ("tArGeTpLaTfOrMvErSiOn", "27.2"),
            )
            for profile, tfm, extras in selections:
                plan = phase.make_plan("build", "src/Host.csproj", "Release", str(consumer / "artifacts"),
                                       artifact_profile=profile)
                selected = {"TargetFramework": tfm, **extras}
                actual = policy.PreparedPhase(phase.json.dumps(plan).encode(), consumer, framework, selected)
                for key, value in inference_controls:
                    with self.subTest(profile=profile, caller=key), self.assertRaises(RuntimeError):
                        policy.PreparedPhase(phase.json.dumps(plan).encode(), consumer, framework,
                                             {**selected, key: value})
                    with self.subTest(profile=profile, inherited=key), self.assertRaises(RuntimeError):
                        actual.reject_environment({key: value})
            ios_plan = phase.make_plan("build", "src/iOS.csproj", "Release", str(consumer / "artifacts"),
                                       artifact_profile="ios")
            ios_selected = {"TargetFramework": "net10.0-ios", "RuntimeIdentifier": "iossimulator-arm64"}
            ios_actual = policy.PreparedPhase(phase.json.dumps(ios_plan).encode(), consumer, framework, ios_selected)
            ios_controls = (("_iOsRuNtImEiDeNtIfIeR", "iossimulator-arm64"), ("_pLaTfOrMnAmE", "iOS"),
                            ("_rUnTiMeIdEnTiFiErIsReQuIrEd", "true"), ("oUtPuTtYpE", "Exe"),
                            ("iSaPpExTeNsIoN", "true"), ("tArGeTFrAmEwOrK", "net10.0-ios"),
                            ("rUnTiMeIdEnTiFiEr", "iossimulator-arm64"))
            for key, value in ios_controls:
                with self.subTest(inherited_ios=key), self.assertRaises(RuntimeError):
                    ios_actual.reject_environment({key: value})
                if key.casefold() not in {"targetframework", "runtimeidentifier"}:
                    with self.subTest(caller_ios=key), self.assertRaises(RuntimeError):
                        policy.PreparedPhase(phase.json.dumps(ios_plan).encode(), consumer, framework,
                                             {**ios_selected, key: value})
            refused = (
                (None, {"tArGeTFrAmEwOrKs": "NeT10.0-iOS"}),
                (None, {"rUnTiMeIdEnTiFiErS": "IoSsImUlAtOr-ArM64"}),
                (None, {"RuntimeIdentifier": "iossimulator-arm64"}),
                ("ios", {"TargetFramework": "net10.0-ios", "RuntimeIdentifier": "ios-armv7"}),
                ("ios", {"TargetFramework": "net10.0-android"}),
                ("android-ci", {"TargetFramework": "net10.0-android", "RuntimeIdentifier": "android-arm64"}),
                ("macos", {"TargetFramework": "net10.0-macos", "RuntimeIdentifier": "osx-arm64",
                           "DesktopPlatform": "macos", "DesktopRuntimeIdentifier": "osx-arm64"}),
            )
            for profile, selected in refused:
                plan = phase.make_plan("build", "src/Host.csproj", "Release", str(consumer / "artifacts"),
                                       artifact_profile=profile)
                with self.subTest(refused_profile=profile, selected=selected), self.assertRaises(RuntimeError):
                    policy.PreparedPhase(phase.json.dumps(plan).encode(), consumer, framework, selected)
            neutral_plan = phase.make_plan("build", "src/Host.csproj", "Release", str(consumer / "artifacts"))
            neutral_selected = {"TargetFramework": "net10.0", "RuntimeIdentifier": "linux-x64",
                                "TargetFrameworks": "net10.0", "RuntimeIdentifiers": "linux-x64",
                                **dict(inference_controls)}
            neutral = policy.PreparedPhase(phase.json.dumps(neutral_plan).encode(), consumer, framework,
                                           neutral_selected)
            neutral.reject_environment(dict(inference_controls))
            restore = neutral.arguments(neutral.steps[0], consumer / "NuGet.Config", index=0,
                                        scope="Kanakkupilla", cache=consumer / "cache")
            self.assertIn("-p:TargetFramework=net10.0", restore)
            self.assertIn("-p:RuntimeIdentifier=linux-x64", restore)
            self.assertIn("-p:TargetFrameworks=net10.0", restore)
            self.assertIn("-p:RuntimeIdentifiers=linux-x64", restore)

    def test_desktop_run_requires_its_own_restore_build_and_terminal_typed_activation(self):
        policy, framework = canonical_policy()
        host = "win" if os.name == "nt" else "osx" if sys.platform == "darwin" else "linux"
        with tempfile.TemporaryDirectory() as directory:
            consumer = Path(directory)
            plan = phase.make_plan("run-desktop", "src/Desktop.csproj", "Debug", str(consumer / "artifacts"))
            actual = policy.PreparedPhase(phase.json.dumps(plan).encode(), consumer, framework,
                                          {"TargetFramework": "net10.0", "RuntimeIdentifier": host + "-x64"})
            self.assertEqual([step["kind"] for step in actual.steps],
                             ["restore", "build", "project-run-desktop"])
            with self.assertRaises(RuntimeError):
                actual.require_next(actual.steps[-1])
            actual.complete(actual.steps[0])
            actual.complete(actual.steps[1])
            actual.require_next(actual.steps[-1])
            arguments = actual.arguments(actual.steps[-1], consumer / "NuGet.Config", index=2,
                                         scope="Kanakkupilla", cache=consumer / "cache")
            self.assertEqual(arguments[0], "run")
            self.assertIn("--no-build", arguments)
            self.assertIn("--no-restore", arguments)
            self.assertIn("--no-launch-profile", arguments)
            self.assertEqual(arguments[arguments.index("--configuration") + 1], "Debug")
            with self.assertRaises(ValueError):
                phase.make_plan("publish", "project.csproj", "Release", "/consumer/artifacts", no_incremental=True)

    def test_audit_parses_only_terminal_package_report_and_keeps_receipt_stderr(self):
        report = '{"version":1,"projects":[{"frameworks":[{"topLevelPackages":[{"id":"Example",' \
                 '"resolvedVersion":"1.2.3","vulnerabilities":[{"severity":"High","advisoryurl":"https://example.test/a"}]}]}]}]}'
        result = SimpleNamespace(returncode=0, stdout=report, stderr="recorded canonical phase receipt\n")
        diagnostics = io.StringIO()
        with patch.object(audit.subprocess, "run", return_value=result) as run, contextlib.redirect_stderr(diagnostics):
            findings = audit.audit_project("/sdk/dotnet", Path("project.csproj"),
                                          ("--runtime-identifier", "linux-x64"))
        self.assertEqual(findings, [{"package": "Example", "version": "1.2.3", "severity": "High",
                                    "advisory": "https://example.test/a"}])
        self.assertEqual(diagnostics.getvalue(), "recorded canonical phase receipt\n")
        self.assertEqual(run.call_args.args[0][2:], [
            "audit", "--dotnet", "/sdk/dotnet", "--project", "project.csproj",
            "--runtime-identifier", "linux-x64",
        ])
        self.assertEqual(run.call_args.kwargs, {"check": False, "capture_output": True, "text": True})

    def test_failed_phase_preserves_diagnostics_and_never_credits_json(self):
        result = SimpleNamespace(returncode=2, stdout='{"version":1,"projects":[]}', stderr="phase failed\n")
        diagnostics = io.StringIO()
        with patch.object(audit.subprocess, "run", return_value=result), \
                patch.object(audit, "parse_json_output") as parse, contextlib.redirect_stderr(diagnostics), \
                self.assertRaises(RuntimeError):
            audit.audit_project("/sdk/dotnet", Path("project.csproj"))
        parse.assert_not_called()
        self.assertEqual(diagnostics.getvalue(), '{"version":1,"projects":[]}phase failed\n')


if __name__ == "__main__":
    unittest.main()
