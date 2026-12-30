using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Innvt.Framework.AI.Ava;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Infrastructure.Services.Ai;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class AvaLocalRuntimeServiceTests
{
    private static bool IsOsxArm64Host =>
        OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    [Fact]
    public async Task DefaultInfrastructureRegistration_IsDisabledByDefault_AndFailsClosedWithoutNativeLoad()
    {
        using var provider = new ServiceCollection()
            .AddInfrastructure("unused-ava-default-registration.db")
            .BuildServiceProvider();

        var ava = provider.GetRequiredService<IAvaLocalRuntimeService>();
        Assert.False(ava.IsEnabled);

        var cached = ava.GetCachedStatus();
        Assert.Equal(AvaRuntimeQualificationState.Disabled, cached.QualificationState);
        Assert.False(cached.IsEnabled);
        Assert.False(cached.RuntimeOpenQualified);

        var response = await ava.TryExecuteLocalTextAsync(new AvaLocalRequestDto("summarize", "Monthly groceries 4500"));
        Assert.False(response.Succeeded);
        Assert.Equal(AvaRuntimeQualificationState.Disabled, response.QualificationState);
        Assert.Equal("ava_disabled", response.ErrorCode);

        var smoke = ava.RunMockSmoke();
        Assert.False(smoke.Succeeded);
        Assert.Equal(AvaRuntimeQualificationState.Disabled, smoke.QualificationState);
        Assert.Equal("ava_disabled", smoke.FailureStep);

        var localModel = provider.GetRequiredService<IPlatformLocalModelCapabilities>().GetCapability();
        Assert.Equal(GatewayCapabilityState.Unsupported, localModel.State);
    }

    [Fact]
    public void StagedOsxArm64ManifestAndDylib_VerifyBoundedEngineLifetimeStage_WithoutCallingRuntimeOpen()
    {
        if (!IsOsxArm64Host)
            return;

        var manifestPath = Path.Combine(AppContext.BaseDirectory, "runtimes", "ava-native-handoff-manifest.json");
        Assert.True(AvaNativeManifest.TryRead(manifestPath, out var manifest, out var manifestError), manifestError);
        Assert.NotNull(manifest);
        Assert.Equal(AvaNativeManifest.MultiRidSchema, manifest.Schema);
        Assert.Equal("osx-arm64", manifest.Rid);
        Assert.Equal(24_029_104L, manifest.LibraryBytes);
        Assert.Equal("007891771774a8afee3128181b3e44d0f31ad2960939b5541913065b6bc1f6ac", manifest.LibrarySha256);
        Assert.Equal("A7E17894-3253-318C-8105-111B907C3EA3", manifest.LcUuid);
        Assert.True(manifest.MediaArtifactsV1);
        Assert.True(manifest.MemKernelV1);
        Assert.True(manifest.FirecrawlV1);
        Assert.All(
            AvaMemKernelAbiConstants.RequiredSymbolNames,
            symbol => Assert.Contains(symbol, manifest.ExportedSymbols));
        Assert.All(
            AvaFirecrawlAbiConstants.RequiredSymbolNames,
            symbol => Assert.Contains(symbol, manifest.ExportedSymbols));
        Assert.True(manifest.Stage2Integrated);
        Assert.Equal(["global", "indic"], manifest.LanguageTracks);
        Assert.Equal(6, manifest.Stage2ModelsCount);
        Assert.Equal(56, manifest.TotalCatalogModels);
        Assert.Equal("bounded-engine-lifetime", manifest.QualificationStage);
        Assert.True(manifest.RuntimeOpenQualified);
        Assert.True(manifest.BoundedEngineLifetimeQualified);
        Assert.True(manifest.LoaderSmokeVerified);

        Assert.True(
            AvaNativeManifest.TryReadStaged(AppContext.BaseDirectory, "osx-arm64", out var osxStaged, out _, out var osxStagedError),
            osxStagedError);
        Assert.NotNull(osxStaged);
        Assert.Equal(24_029_104L, osxStaged.LibraryBytes);
        Assert.Equal("007891771774a8afee3128181b3e44d0f31ad2960939b5541913065b6bc1f6ac", osxStaged.LibrarySha256);
        Assert.True(osxStaged.MediaArtifactsV1);
        Assert.True(osxStaged.MemKernelV1);
        Assert.True(osxStaged.FirecrawlV1);
        Assert.True(osxStaged.Stage2Integrated);
        Assert.Equal(["global", "indic"], osxStaged.LanguageTracks);
        Assert.Equal(6, osxStaged.Stage2ModelsCount);
        Assert.Equal(56, osxStaged.TotalCatalogModels);
        Assert.True(osxStaged.TryVerifyStagedBinary(AppContext.BaseDirectory, out _, out var osxVerifyError), osxVerifyError);

        var defaultService = new AvaLocalRuntimeService();
        var disabledStatus = defaultService.ProbeLoaderQualification();
        Assert.Equal(AvaRuntimeQualificationState.Disabled, disabledStatus.QualificationState);
        Assert.Equal("bounded-engine-lifetime", disabledStatus.QualificationStage);
        Assert.Equal(1u, disabledStatus.AbiVersion);
        Assert.True(disabledStatus.RuntimeOpenQualified);
        Assert.True(disabledStatus.BoundedEngineLifetimeQualified);
        Assert.True(disabledStatus.LoaderSmokeVerified);
        Assert.True(disabledStatus.MediaArtifactsV1);
        Assert.True(disabledStatus.MemKernelV1);
        Assert.True(disabledStatus.FirecrawlV1);
        Assert.Equal("A7E17894-3253-318C-8105-111B907C3EA3", disabledStatus.LcUuid);

        var enabledService = new AvaLocalRuntimeService(new AvaLocalRuntimeOptions(IsEnabled: true));
        var enabledStatus = enabledService.ProbeLoaderQualification();
        Assert.Equal(AvaRuntimeQualificationState.Ready, enabledStatus.QualificationState);
        Assert.Equal("bounded-engine-lifetime", enabledStatus.QualificationStage);
        Assert.Equal(1u, enabledStatus.AbiVersion);
        Assert.True(enabledStatus.RuntimeOpenQualified);
        Assert.True(enabledStatus.BoundedEngineLifetimeQualified);
        Assert.True(enabledStatus.LoaderSmokeVerified);
        Assert.True(enabledStatus.MediaArtifactsV1);
        Assert.True(enabledStatus.MemKernelV1);
        Assert.True(enabledStatus.FirecrawlV1);
        Assert.Equal("A7E17894-3253-318C-8105-111B907C3EA3", enabledStatus.LcUuid);
    }

    [Fact]
    public void StagedLinuxArm64Manifest_RemainsPendingAndUnstagedUntilRebuild_WithoutNativeLoad()
    {
        var stagedRids = AvaNativeLibraryApi.EnumerateStagedRids(AppContext.BaseDirectory);
        Assert.DoesNotContain("linux-arm64", stagedRids);
        Assert.Contains("osx-arm64", stagedRids);

        Assert.Null(AvaNativeLibraryApi.TryResolveStagedPathForRid("linux-arm64", AppContext.BaseDirectory));
        Assert.False(
            AvaNativeManifest.TryReadStaged(
                AppContext.BaseDirectory,
                "linux-arm64",
                out var linuxStaged,
                out var linuxManifestPath,
                out var linuxStagedError));
        Assert.Null(linuxStaged);
        Assert.False(string.IsNullOrWhiteSpace(linuxManifestPath));
        Assert.Contains("library_bytes", linuxStagedError, StringComparison.Ordinal);

        var rootManifestPath = Path.Combine(AppContext.BaseDirectory, "runtimes", "ava-native-handoff-manifest.json");
        Assert.False(
            AvaNativeManifest.TryReadForRid(rootManifestPath, "linux-arm64", out var linuxRoot, out var linuxRootError));
        Assert.Null(linuxRoot);
        Assert.Contains("library_bytes", linuxRootError, StringComparison.Ordinal);
    }

    [Fact]
    public void StagedQuadArchManifestAndAllFiveRids_VerifyMultiRidStagingAndHashes_WithoutNativeLoad()
    {
        var stagedRids = AvaNativeLibraryApi.EnumerateStagedRids(AppContext.BaseDirectory);
        Assert.Equal(
            ["android-arm64", "android-x64", "ios-arm64", "iossimulator-arm64", "osx-arm64"],
            stagedRids);

        var rootManifestPath = Path.Combine(AppContext.BaseDirectory, "runtimes", "ava-native-handoff-manifest.json");
        Assert.True(File.Exists(rootManifestPath));
        var rootManifestBytes = File.ReadAllBytes(rootManifestPath);
        Assert.Equal(10_595L, rootManifestBytes.LongLength);
        Assert.Equal(
            "934584bf05097d29a50d9871a3724ba3eb816e1c91941936d00bab36b0fd95bc",
            Convert.ToHexStringLower(SHA256.HashData(rootManifestBytes)));

        (string Rid, string Triple, string FileName, long Bytes, string Sha256)[] expectedTargets =
        [
            ("android-arm64", "aarch64-linux-android", "libava_mobile_ffi.so", 17_668_128L, "0cd4947f71e807ea9983947e5115f0095cc9b0cce675eac738da393e2839a565"),
            ("android-x64", "x86_64-linux-android", "libava_mobile_ffi.so", 20_108_056L, "bdaa410034b686b78e683294d54d7562ffc276e856a8d56e63ebb41b609d5c55"),
            ("ios-arm64", "aarch64-apple-ios", "libava_mobile_ffi.a", 28_383_200L, "ba2843fc0d902e9c8b630d03d885a65aa5b2cfc171a3e136a45f37876a152179"),
            ("iossimulator-arm64", "aarch64-apple-ios-sim", "libava_mobile_ffi.a", 27_389_704L, "0d5e618af4bac7bf1249da55ecbeb9ce57b258aac5ee062763b67f6fd7f8e3bd"),
        ];

        foreach (var expected in expectedTargets)
        {
            Assert.True(
                AvaNativeManifest.TryReadForRid(rootManifestPath, expected.Rid, out var rootTarget, out var rootTargetError),
                rootTargetError);
            Assert.NotNull(rootTarget);
            Assert.Equal(AvaNativeManifest.MultiRidSchema, rootTarget.Schema);
            Assert.Equal(expected.Bytes, rootTarget.LibraryBytes);
            Assert.Equal(expected.Sha256, rootTarget.LibrarySha256);
            Assert.True(
                rootTarget.TryVerifyStagedBinary(AppContext.BaseDirectory, out _, out var rootVerifyError),
                rootVerifyError);

            Assert.True(
                AvaNativeManifest.TryReadStaged(
                    AppContext.BaseDirectory,
                    expected.Rid,
                    out var staged,
                    out var stagedManifestPath,
                    out var stagedError),
                stagedError);
            Assert.NotNull(staged);
            Assert.False(string.IsNullOrWhiteSpace(stagedManifestPath));
            Assert.Equal(expected.Rid, staged.Rid);
            Assert.Equal(expected.Triple, staged.TargetTriple);
            Assert.Equal(expected.FileName, staged.LibraryFilename);
            Assert.Equal(expected.Bytes, staged.LibraryBytes);
            Assert.Equal(expected.Sha256, staged.LibrarySha256);
            Assert.Equal("bounded-engine-lifetime", staged.QualificationStage);
            Assert.True(staged.RuntimeOpenQualified);
            Assert.True(staged.BoundedEngineLifetimeQualified);
            Assert.True(staged.LoaderSmokeVerified);
            Assert.True(staged.MediaArtifactsV1);
            Assert.True(staged.MemKernelV1);
            Assert.True(staged.FirecrawlV1);
            Assert.True(
                staged.TryVerifyStagedBinary(AppContext.BaseDirectory, out var stagedBinaryPath, out var stagedBinaryError),
                stagedBinaryError);
            Assert.True(File.Exists(stagedBinaryPath));
        }

        var noticePath = Path.Combine(AppContext.BaseDirectory, "runtimes", "NOTICE");
        Assert.True(File.Exists(noticePath));
        var noticeBytes = File.ReadAllBytes(noticePath);
        Assert.Equal(16_553L, noticeBytes.LongLength);
        Assert.Equal(
            "ecc18ea3b4b51610b1a9c102bbffcb92c22f32b3a2688b291ee9063a3861141a",
            Convert.ToHexStringLower(SHA256.HashData(noticeBytes)));
    }

    [Fact]
    public async Task EnabledOnLoaderStageOnly_StillFailsClosedAndNeverCallsRuntimeOpen()
    {
        var loaderStageApi = new FakeQualifiedAvaNativeApi();
        var loaderOnlyService = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(
                IsEnabled: true,
                StatePath: "/tmp/unused-kanakkupilla-ava-state",
                WorkspacePath: "/tmp/unused-kanakkupilla-ava-workspace"),
            nativeApiOverride: loaderStageApi,
            manifestOverride: CreateLoaderStageOnlyManifest(runtimeOpenQualified: false, boundedEngineLifetimeQualified: false));

        var status = loaderOnlyService.ProbeLoaderQualification();
        Assert.Equal(AvaRuntimeQualificationState.LoaderStageOnly, status.QualificationState);

        var response = await loaderOnlyService.TryExecuteLocalTextAsync(new AvaLocalRequestDto("summarize", "Monthly budget check"));
        Assert.False(response.Succeeded);
        Assert.Equal(AvaRuntimeQualificationState.LoaderStageOnly, response.QualificationState);
        Assert.Equal("runtime_open_unqualified", response.ErrorCode);

        var smokeBlocked = loaderOnlyService.RunMockSmoke();
        Assert.False(smokeBlocked.Succeeded);
        Assert.Equal(AvaRuntimeQualificationState.LoaderStageOnly, smokeBlocked.QualificationState);
        Assert.Equal("runtime_open_unqualified", smokeBlocked.FailureStep);
        Assert.Equal(0, loaderStageApi.RuntimeOpenCalls);

        var runtimeOpenWithoutLifetimeService = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(
                IsEnabled: true,
                StatePath: "/tmp/unused-kanakkupilla-ava-state",
                WorkspacePath: "/tmp/unused-kanakkupilla-ava-workspace"),
            nativeApiOverride: loaderStageApi,
            manifestOverride: CreateLoaderStageOnlyManifest(runtimeOpenQualified: true, boundedEngineLifetimeQualified: false));

        var partialStageStatus = runtimeOpenWithoutLifetimeService.ProbeLoaderQualification();
        Assert.Equal(AvaRuntimeQualificationState.LoaderStageOnly, partialStageStatus.QualificationState);
        var partialSmoke = runtimeOpenWithoutLifetimeService.RunMockSmoke();
        Assert.False(partialSmoke.Succeeded);
        Assert.Equal("runtime_open_unqualified", partialSmoke.FailureStep);
        Assert.Equal(0, loaderStageApi.RuntimeOpenCalls);
    }

    [Fact]
    public void MissingOrTamperedManifestOrBinary_FailsClosed()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"kp-ava-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var missing = new AvaLocalRuntimeService(new AvaLocalRuntimeOptions(IsEnabled: true, BaseDirectory: tempRoot));
            var missingStatus = missing.ProbeLoaderQualification();
            Assert.Equal(AvaRuntimeQualificationState.ManifestMissingOrInvalid, missingStatus.QualificationState);

            var runtimesDir = Path.Combine(tempRoot, "runtimes");
            var nativeDir = Path.Combine(runtimesDir, "osx-arm64", "native");
            Directory.CreateDirectory(nativeDir);

            var dylibPath = Path.Combine(nativeDir, "libava_mobile_ffi.dylib");
            File.WriteAllBytes(dylibPath, [0x01, 0x02, 0x03, 0x04]);

            var manifestJson = """
                {
                  "schema": "ava.native-handoff-manifest.v1",
                  "abi_version": 1,
                  "protocol_version": 1,
                  "metadata_version": "0.2",
                  "package_version": "0.1.0",
                  "target_triple": "aarch64-apple-darwin",
                  "architecture": "arm64",
                  "rid": "osx-arm64",
                  "minimum_os": "14.0",
                  "library_filename": "libava_mobile_ffi.dylib",
                  "artifact_path": "osx-arm64/libava_mobile_ffi.dylib",
                  "install_name": "@rpath/libava_mobile_ffi.dylib",
                  "library_bytes": 14859424,
                  "library_sha256": "590f953cdeb42bf3b3324875c778f8a3587fb3b2f0f4e8469b4a964f20bf0cf9",
                  "exported_symbols": [
                    "ava_abi_version",
                    "ava_runtime_open",
                    "ava_submit",
                    "ava_next_event",
                    "ava_cancel",
                    "ava_buffer_release",
                    "ava_runtime_shutdown",
                    "ava_runtime_close"
                  ],
                  "qualification_stage": "loader-and-ABI",
                  "runtime_open_qualified": false,
                  "bounded_engine_lifetime_qualified": false,
                  "loader_smoke_verified": true
                }
                """;
            File.WriteAllText(Path.Combine(runtimesDir, "ava-native-handoff-manifest.json"), manifestJson);

            var tampered = new AvaLocalRuntimeService(new AvaLocalRuntimeOptions(IsEnabled: true, BaseDirectory: tempRoot));
            var tamperedStatus = tampered.ProbeLoaderQualification();
            Assert.Equal(AvaRuntimeQualificationState.BinaryVerificationFailed, tamperedStatus.QualificationState);

            var tamperedSmoke = tampered.RunMockSmoke();
            Assert.False(tamperedSmoke.Succeeded);
            Assert.Equal(AvaRuntimeQualificationState.BinaryVerificationFailed, tamperedSmoke.QualificationState);
            Assert.Equal("binary_verification_failed", tamperedSmoke.FailureStep);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task MockQualifiedNativeApi_EnforcesInputBounds_CopyBeforeRelease_AndHonestClose()
    {
        var manifest = CreateQualifiedManifest();
        var api = new FakeQualifiedAvaNativeApi();
        var service = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(IsEnabled: true, StatePath: "/tmp/kanakkupilla-mock-ava-state"),
            nativeApiOverride: api,
            manifestOverride: manifest);

        var oversized = new string('a', AvaLocalRuntimeService.MaximumPromptUtf8Bytes + 1);
        var invalid = await service.TryExecuteLocalTextAsync(new AvaLocalRequestDto("summarize", oversized));
        Assert.False(invalid.Succeeded);
        Assert.Equal("invalid_request", invalid.ErrorCode);
        Assert.Equal(0, api.RuntimeOpenCalls);

        api.PayloadToReturn = """{"status":"ok","text":"Total groceries: INR 4,500"}""";
        var ok = await service.TryExecuteLocalTextAsync(new AvaLocalRequestDto("summarize", "Groceries 4500"));
        Assert.True(ok.Succeeded);
        Assert.Equal(AvaRuntimeQualificationState.Ready, ok.QualificationState);
        Assert.Equal("Total groceries: INR 4,500", ok.OutputText);
        Assert.Equal(1, api.RuntimeOpenCalls);
        Assert.Equal(1, api.SubmitCalls);
        Assert.Equal(1, api.NextEventCalls);
        Assert.Equal(1, api.BufferReleaseCalls);
        Assert.Equal(1, api.ShutdownCalls);
        Assert.Equal(1, api.CloseCalls);

        var failingReleaseApi = new FakeQualifiedAvaNativeApi
        {
            PayloadToReturn = """{"status":"ok","text":"Should fail closed"}""",
            ReleaseStatus = AvaStatus.NotFound,
        };
        var failingReleaseService = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(IsEnabled: true, StatePath: "/tmp/kanakkupilla-mock-ava-state"),
            nativeApiOverride: failingReleaseApi,
            manifestOverride: manifest);

        var releaseFailed = await failingReleaseService.TryExecuteLocalTextAsync(new AvaLocalRequestDto("summarize", "Groceries"));
        Assert.False(releaseFailed.Succeeded);
        Assert.Equal("buffer_release_failed", releaseFailed.ErrorCode);
        Assert.Equal(1, failingReleaseApi.ShutdownCalls);
        Assert.Equal(1, failingReleaseApi.CloseCalls);
    }

    [Fact]
    public void StagedOsxArm64NativeRuntime_ExecutesBoundedEngineLifetimeMockSmoke_DirectAndViaService()
    {
        if (!IsOsxArm64Host)
            return;

        var root = Directory.CreateTempSubdirectory("kp-ava-smoke-");
        try
        {
            var directStateDir = Path.Combine(root.FullName, "direct-state");
            var directWorkspaceDir = Path.Combine(root.FullName, "direct-workspace");
            Directory.CreateDirectory(directStateDir);
            Directory.CreateDirectory(directWorkspaceDir);

            Assert.True(AvaNativeLibraryApi.TryLoadDefault(out var nativeApi, out var loadError), loadError);
            Assert.NotNull(nativeApi);
            Assert.True(nativeApi.HasMemKernelExports);
            Assert.True(nativeApi.HasFirecrawlExports);

            var directReport = AvaRuntimeSmokeRunner.RunMockSmoke(
                nativeApi,
                new AvaRuntimeSmokeOptions(
                    StatePath: directStateDir,
                    WorkspacePath: directWorkspaceDir,
                    WorkspaceLabel: "Kanakkupilla Direct Smoke Workspace",
                    SessionTitle: "Kanakkupilla Direct Smoke Session",
                    Prompt: "ping",
                    Provider: "mock",
                    PollTimeoutMs: 250,
                    MaxPollsPerCommand: 128));

            Assert.True(directReport.Succeeded, $"{directReport.FailureStep}: {directReport.FailureReason}");
            Assert.Equal(AvaStatus.Ok, directReport.OpenStatus);
            Assert.Equal(AvaStatus.Ok, directReport.ShutdownStatus);
            Assert.Equal(AvaStatus.Ok, directReport.CloseStatus);
            Assert.False(string.IsNullOrWhiteSpace(directReport.WorkspaceId));
            Assert.False(string.IsNullOrWhiteSpace(directReport.SessionId));
            Assert.False(string.IsNullOrWhiteSpace(directReport.RunId));
            Assert.True(directReport.StreamedEventCount >= 1);
            Assert.True(directReport.SawTerminalRunEvent);
            Assert.False(directReport.IsOwnershipUnresolved);
            Assert.Empty(directReport.UnresolvedBufferIds);
            Assert.True(nativeApi.IsPinnedForProcessLifetime);
            Assert.False(nativeApi.TryReleaseUnenteredLibrary());

            var serviceStateDir = Path.Combine(root.FullName, "service-state");
            var serviceWorkspaceDir = Path.Combine(root.FullName, "service-workspace");
            Directory.CreateDirectory(serviceStateDir);
            Directory.CreateDirectory(serviceWorkspaceDir);

            var missingWorkspaceService = new AvaLocalRuntimeService(
                new AvaLocalRuntimeOptions(IsEnabled: true, StatePath: serviceStateDir));
            var missingWorkspaceResult = missingWorkspaceService.RunMockSmoke();
            Assert.False(missingWorkspaceResult.Succeeded);
            Assert.Equal("missing_workspace_path", missingWorkspaceResult.FailureStep);

            var service = new AvaLocalRuntimeService(
                new AvaLocalRuntimeOptions(
                    IsEnabled: true,
                    StatePath: serviceStateDir,
                    WorkspacePath: serviceWorkspaceDir,
                    PollTimeoutMs: 250,
                    MaxPollAttempts: 128));

            var invalidPromptResult = service.RunMockSmoke("   ");
            Assert.False(invalidPromptResult.Succeeded);
            Assert.Equal("invalid_request", invalidPromptResult.FailureStep);

            var serviceResult = service.RunMockSmoke("Summarize INR 4500 grocery ledger entry");
            Assert.True(serviceResult.Succeeded, $"{serviceResult.FailureStep}: {serviceResult.FailureReason}");
            Assert.Equal(AvaRuntimeQualificationState.Ready, serviceResult.QualificationState);
            Assert.Null(serviceResult.FailureStep);
            Assert.False(string.IsNullOrWhiteSpace(serviceResult.WorkspaceId));
            Assert.False(string.IsNullOrWhiteSpace(serviceResult.SessionId));
            Assert.False(string.IsNullOrWhiteSpace(serviceResult.RunId));
            Assert.True(serviceResult.StreamedEventCount >= 1);
            Assert.True(serviceResult.SawTerminalRunEvent);
            Assert.False(serviceResult.IsOwnershipUnresolved);
        }
        finally
        {
            if (root.Exists)
                root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ListCapabilitiesAndManagedSessionTurn_FailClosed_WhenDisabled_LoaderStageOnly_OrPreCanceled()
    {
        var disabledService = new AvaLocalRuntimeService();
        var disabledCaps = await disabledService.ListCapabilitiesAsync();
        Assert.False(disabledCaps.Succeeded);
        Assert.Equal(AvaRuntimeQualificationState.Disabled, disabledCaps.QualificationState);
        Assert.Equal("ava_disabled", disabledCaps.ErrorCode);
        Assert.Empty(disabledCaps.Tools);
        Assert.Empty(disabledCaps.SupportedProtocolVersions);
        Assert.Empty(disabledCaps.ProviderDescriptors);

        var disabledTurn = await disabledService.RunManagedSessionTurnAsync(
            new AvaManagedSessionTurnRequestDto("Summarize groceries"));
        Assert.False(disabledTurn.Succeeded);
        Assert.Equal(AvaRuntimeQualificationState.Disabled, disabledTurn.QualificationState);
        Assert.Equal("ava_disabled", disabledTurn.FailureStep);

        using var stageApi = new FakeProtocolAvaNativeApi();
        var loaderOnlyService = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(
                IsEnabled: true,
                StatePath: "/tmp/unused-kanakkupilla-ava-state",
                WorkspacePath: "/tmp/unused-kanakkupilla-ava-workspace",
                PollTimeoutMs: 25),
            nativeApiOverride: stageApi,
            manifestOverride: CreateLoaderStageOnlyManifest(runtimeOpenQualified: false, boundedEngineLifetimeQualified: false));

        var loaderOnlyCaps = await loaderOnlyService.ListCapabilitiesAsync();
        Assert.False(loaderOnlyCaps.Succeeded);
        Assert.Equal(AvaRuntimeQualificationState.LoaderStageOnly, loaderOnlyCaps.QualificationState);
        Assert.Equal("runtime_open_unqualified", loaderOnlyCaps.ErrorCode);
        Assert.Equal(0, stageApi.RuntimeOpenCalls);

        var loaderOnlyTurn = await loaderOnlyService.RunManagedSessionTurnAsync(
            new AvaManagedSessionTurnRequestDto("Summarize groceries"));
        Assert.False(loaderOnlyTurn.Succeeded);
        Assert.Equal(AvaRuntimeQualificationState.LoaderStageOnly, loaderOnlyTurn.QualificationState);
        Assert.Equal("runtime_open_unqualified", loaderOnlyTurn.FailureStep);
        Assert.Equal(0, stageApi.RuntimeOpenCalls);

        var qualifiedService = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(
                IsEnabled: true,
                StatePath: "/tmp/unused-kanakkupilla-ava-state",
                WorkspacePath: "/tmp/unused-kanakkupilla-ava-workspace",
                PollTimeoutMs: 25),
            nativeApiOverride: stageApi,
            manifestOverride: CreateQualifiedManifest());

        using (var preCts = new CancellationTokenSource())
        {
            preCts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => qualifiedService.ListCapabilitiesAsync(preCts.Token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => qualifiedService.RunManagedSessionTurnAsync(
                new AvaManagedSessionTurnRequestDto("hello"),
                preCts.Token));
            Assert.Equal(0, stageApi.RuntimeOpenCalls);
        }

        var emptyPrompt = await qualifiedService.RunManagedSessionTurnAsync(
            new AvaManagedSessionTurnRequestDto("   "));
        Assert.False(emptyPrompt.Succeeded);
        Assert.Equal("invalid_request", emptyPrompt.FailureStep);
        Assert.Equal(0, stageApi.RuntimeOpenCalls);

        var oversizedPrompt = await qualifiedService.RunManagedSessionTurnAsync(
            new AvaManagedSessionTurnRequestDto(new string('x', AvaLocalRuntimeService.MaximumPromptUtf8Bytes + 1)));
        Assert.False(oversizedPrompt.Succeeded);
        Assert.Equal("invalid_request", oversizedPrompt.FailureStep);
        Assert.Equal(0, stageApi.RuntimeOpenCalls);

        var missingPathsService = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(IsEnabled: true, PollTimeoutMs: 25),
            nativeApiOverride: stageApi,
            manifestOverride: CreateQualifiedManifest());

        var missingStateCaps = await missingPathsService.ListCapabilitiesAsync();
        Assert.False(missingStateCaps.Succeeded);
        Assert.Equal("missing_state_path", missingStateCaps.ErrorCode);

        var missingStateTurn = await missingPathsService.RunManagedSessionTurnAsync(
            new AvaManagedSessionTurnRequestDto("hello"));
        Assert.False(missingStateTurn.Succeeded);
        Assert.Equal("missing_state_path", missingStateTurn.FailureStep);
        Assert.Equal(0, stageApi.RuntimeOpenCalls);

        var missingWorkspaceService = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(IsEnabled: true, StatePath: "/tmp/unused-state", PollTimeoutMs: 25),
            nativeApiOverride: stageApi,
            manifestOverride: CreateQualifiedManifest());
        var missingWorkspaceTurn = await missingWorkspaceService.RunManagedSessionTurnAsync(
            new AvaManagedSessionTurnRequestDto("hello"));
        Assert.False(missingWorkspaceTurn.Succeeded);
        Assert.Equal("missing_workspace_path", missingWorkspaceTurn.FailureStep);
        Assert.Equal(0, stageApi.RuntimeOpenCalls);
    }

    [Fact]
    public async Task ListCapabilitiesAsync_Projects03EvaCapabilitiesProtocolAndStructuredAndLegacyDescriptors()
    {
        var mockSha = new string('1', 64);
        var localSha = new string('2', 64);
        var appleSha = new string('3', 64);
        var mockFixtureSha = new string('7', 64);

        var v03Payload = $$"""
            {
              "providers": {
                "mock": { "tools": false, "vision": false, "structured_output": false, "streaming": true },
                "local": { "tools": false, "vision": false, "structured_output": false, "streaming": true },
                "apple": { "tools": false, "vision": false, "structured_output": true, "streaming": true },
                "unknown": { "tools": false, "vision": false, "structured_output": false, "streaming": true }
              },
              "tools": ["file_read", "directory_list", "task_delegate"],
              "task_delegate_scope": "actual_task_bound_normal_run_with_family_policy_review",
              "desktop_automation": false,
              "process_execution": false,
              "autonomy": "supervised",
              "provider_descriptors": {
                "unknown": null,
                "mock": {
                  "kind": "legacy",
                  "fingerprint": "{{mockSha}}",
                  "snapshot": {
                    "descriptor_version": 1,
                    "adapter_revision": "ava-scripted-mock-v1",
                    "identity": { "backend": "mock", "fixture_sha256": "{{mockFixtureSha}}" },
                    "capabilities": { "tools": false, "vision": false, "structured_output": false, "streaming": true },
                    "declared_limits": { "context_request_bytes": null, "output_tokens": null }
                  }
                },
                "local": {
                  "kind": "legacy",
                  "fingerprint": "{{localSha}}",
                  "snapshot": {
                    "descriptor_version": 1,
                    "adapter_revision": "ava-http-json-stream-v2",
                    "identity": {
                      "backend": "http",
                      "kind": "ollama",
                      "normalized_base_endpoint": "http://127.0.0.1:11434",
                      "model": "llama-fixture"
                    },
                    "capabilities": { "tools": false, "vision": false, "structured_output": false, "streaming": true },
                    "declared_limits": {
                      "context_request_bytes": null,
                      "output_tokens": { "value": 256, "provenance": "http-owner" }
                    }
                  }
                },
                "apple": {
                  "kind": "native",
                  "fingerprint": "{{appleSha}}",
                  "snapshot": {
                    "native_descriptor_version": 1,
                    "adapter_selection": "apple_foundation_models",
                    "adapter_implementation_revision": "adapter-rev-7",
                    "configuration": {
                      "config_version": 1,
                      "profile": "apple_on_device_system_default",
                      "declared_limits": {
                        "context_request_bytes": { "value": 16384, "provenance": "owner-byte-ceiling" },
                        "output_tokens": { "value": 512, "provenance": "owner-output-ceiling" }
                      }
                    },
                    "capabilities": { "tools": false, "vision": false, "structured_output": true, "streaming": true }
                  }
                }
              },
              "eva_capabilities_protocol": {
                "supported_versions": [[0, 2], [0, 3]],
                "default_version": [0, 2],
                "negotiated_native_schema": "urn:eva:proposal:provider-capabilities:0.3",
                "profiles": {
                  "unknown": {
                    "binding_kind": null,
                    "descriptor_kind": null,
                    "fingerprint": null,
                    "capabilities": { "tools": false, "vision": false, "structured_output": false, "streaming": true },
                    "declared_limits": { "context_request_bytes": null, "output_tokens": null }
                  },
                  "mock": {
                    "binding_kind": "model",
                    "descriptor_kind": "legacy",
                    "fingerprint": "{{mockSha}}",
                    "fixture_sha256": "{{mockFixtureSha}}",
                    "model_id": null,
                    "capabilities": { "tools": false, "vision": false, "structured_output": false, "streaming": true },
                    "declared_limits": { "context_request_bytes": null, "output_tokens": null }
                  },
                  "local": {
                    "binding_kind": "model",
                    "descriptor_kind": "legacy",
                    "fingerprint": "{{localSha}}",
                    "provider_kind": "ollama",
                    "model_id": "llama-fixture",
                    "capabilities": { "tools": false, "vision": false, "structured_output": false, "streaming": true },
                    "declared_limits": {
                      "context_request_bytes": null,
                      "output_tokens": { "value": 256, "provenance": "http-owner" }
                    }
                  },
                  "apple": {
                    "binding_kind": "selected_native_runtime",
                    "descriptor_kind": "native",
                    "fingerprint": "{{appleSha}}",
                    "runtime_profile_ref": "apple_on_device_system_default",
                    "adapter_id": "apple_foundation_models",
                    "adapter_revision": "adapter-rev-7",
                    "model_id": null,
                    "model_revision": null,
                    "capabilities": { "tools": false, "vision": false, "structured_output": true, "streaming": true },
                    "declared_limits": {
                      "context_request_bytes": { "value": 16384, "provenance": "owner-byte-ceiling" },
                      "output_tokens": { "value": 512, "provenance": "owner-output-ceiling" }
                    },
                    "declared_limit_units": {
                      "context_request_bytes": "neutral_request_json_utf8",
                      "output_tokens": "tokens"
                    }
                  }
                }
              }
            }
            """;

        using var api = new FakeProtocolAvaNativeApi
        {
            CapabilitiesResultJson = v03Payload,
        };
        var service = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(IsEnabled: true, StatePath: "/tmp/kp-v03-state", PollTimeoutMs: 20),
            nativeApiOverride: api,
            manifestOverride: CreateQualifiedManifest());

        var snapshot = await service.ListCapabilitiesAsync();
        Assert.True(snapshot.Succeeded, snapshot.ErrorMessage);
        Assert.Equal(AvaRuntimeQualificationState.Ready, snapshot.QualificationState);
        Assert.Equal(["file_read", "directory_list", "task_delegate"], snapshot.Tools);
        Assert.Equal("supervised", snapshot.Autonomy);
        Assert.False(snapshot.DesktopAutomation);
        Assert.False(snapshot.ProcessExecution);
        Assert.Equal(["0.2", "0.3"], snapshot.SupportedProtocolVersions);
        Assert.Equal("0.2", snapshot.DefaultProtocolVersion);
        Assert.True(snapshot.SupportsV02);
        Assert.True(snapshot.SupportsV03);
        Assert.Equal(AvaCapabilitiesProtocolConstants.NegotiatedNativeSchemaId, snapshot.NegotiatedNativeSchema);

        Assert.Equal(4, snapshot.ProviderDescriptors.Count);

        var mock = snapshot.ProviderDescriptors["mock"];
        Assert.Equal("mock", mock.ProviderName);
        Assert.Equal("legacy", mock.DescriptorKind);
        Assert.Equal("model", mock.BindingKind);
        Assert.Equal(mockSha, mock.Fingerprint);
        Assert.True(mock.Streaming);
        Assert.Null(mock.ModelId);

        var local = snapshot.ProviderDescriptors["local"];
        Assert.Equal("legacy", local.DescriptorKind);
        Assert.Equal("model", local.BindingKind);
        Assert.Equal(localSha, local.Fingerprint);
        Assert.Equal("ollama", local.ProviderKind);
        Assert.Equal("llama-fixture", local.ModelId);
        Assert.Null(local.ContextRequestBytesLimit);
        Assert.Equal(256L, local.OutputTokensLimit);

        var apple = snapshot.ProviderDescriptors["apple"];
        Assert.Equal("native", apple.DescriptorKind);
        Assert.Equal("selected_native_runtime", apple.BindingKind);
        Assert.Equal(appleSha, apple.Fingerprint);
        Assert.Equal("apple_on_device_system_default", apple.RuntimeProfileRef);
        Assert.Equal("apple_foundation_models", apple.AdapterId);
        Assert.Null(apple.ModelId);
        Assert.True(apple.StructuredOutput);
        Assert.Equal(16_384L, apple.ContextRequestBytesLimit);
        Assert.Equal(512L, apple.OutputTokensLimit);

        var unknown = snapshot.ProviderDescriptors["unknown"];
        Assert.Equal("unknown", unknown.DescriptorKind);
        Assert.Null(unknown.BindingKind);
        Assert.Null(unknown.Fingerprint);

        Assert.Equal(1, api.RuntimeOpenCalls);
        Assert.Equal(1, api.ShutdownCalls);
        Assert.Equal(1, api.CloseCalls);
    }

    [Fact]
    public async Task RunManagedSessionTurnAsync_MockProtocolHost_ExtractsTextAndReportsUnresolvedOwnershipHonestly()
    {
        using var okApi = new FakeProtocolAvaNativeApi
        {
            AssistantDeltaText = "Budget summary ready.",
        };
        var okService = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(
                IsEnabled: true,
                StatePath: "/tmp/kp-turn-state",
                WorkspacePath: "/tmp/kp-turn-ws",
                PollTimeoutMs: 20),
            nativeApiOverride: okApi,
            manifestOverride: CreateQualifiedManifest());

        var okResult = await okService.RunManagedSessionTurnAsync(
            new AvaManagedSessionTurnRequestDto("Summarize INR 4500", Provider: "mock"));
        Assert.True(okResult.Succeeded, $"{okResult.FailureStep}: {okResult.FailureReason}");
        Assert.Equal(AvaRuntimeQualificationState.Ready, okResult.QualificationState);
        Assert.Equal("ws-mock-1", okResult.WorkspaceId);
        Assert.Equal("sess-mock-1", okResult.SessionId);
        Assert.Equal("run-mock-1", okResult.RunId);
        Assert.Equal(2, okResult.StreamedEventCount);
        Assert.True(okResult.SawTerminalRunEvent);
        Assert.Equal("completed", okResult.TerminalStatus);
        Assert.Equal("Budget summary ready.", okResult.AssistantText);
        Assert.False(okResult.IsOwnershipUnresolved);
        Assert.Equal(1, okApi.ShutdownCalls);
        Assert.Equal(1, okApi.CloseCalls);

        using var busyCloseApi = new FakeProtocolAvaNativeApi
        {
            NextCloseStatus = AvaStatus.Busy,
        };
        var busyService = new AvaLocalRuntimeService(
            new AvaLocalRuntimeOptions(
                IsEnabled: true,
                StatePath: "/tmp/kp-turn-busy-state",
                WorkspacePath: "/tmp/kp-turn-busy-ws",
                PollTimeoutMs: 20),
            nativeApiOverride: busyCloseApi,
            manifestOverride: CreateQualifiedManifest());

        var unresolvedResult = await busyService.RunManagedSessionTurnAsync(
            new AvaManagedSessionTurnRequestDto("Summarize INR 4500"));
        Assert.False(unresolvedResult.Succeeded);
        Assert.True(unresolvedResult.IsOwnershipUnresolved);
        Assert.Equal("ownership_unresolved", unresolvedResult.FailureStep);
    }

    [Fact]
    public async Task StagedOsxArm64NativeRuntime_ListCapabilitiesAsync_Verifies03ProtocolAndMockDescriptor()
    {
        if (!IsOsxArm64Host)
            return;

        var root = Directory.CreateTempSubdirectory("kp-ava-caps-03-");
        try
        {
            var stateDir = Path.Combine(root.FullName, "state");
            Directory.CreateDirectory(stateDir);

            var service = new AvaLocalRuntimeService(
                new AvaLocalRuntimeOptions(
                    IsEnabled: true,
                    StatePath: stateDir,
                    PollTimeoutMs: 50));

            var snapshot = await service.ListCapabilitiesAsync();
            Assert.True(snapshot.Succeeded, $"{snapshot.ErrorCode}: {snapshot.ErrorMessage}");
            Assert.Equal(AvaRuntimeQualificationState.Ready, snapshot.QualificationState);
            Assert.True(snapshot.MediaArtifactsV1);
            Assert.True(snapshot.SupportsV02);
            Assert.True(snapshot.SupportsV03);
            Assert.Equal("0.2", snapshot.DefaultProtocolVersion);
            Assert.Contains("0.2", snapshot.SupportedProtocolVersions);
            Assert.Contains("0.3", snapshot.SupportedProtocolVersions);
            Assert.Equal(AvaCapabilitiesProtocolConstants.NegotiatedNativeSchemaId, snapshot.NegotiatedNativeSchema);
            Assert.NotEmpty(snapshot.Tools);
            Assert.Contains("file_read", snapshot.Tools);
            Assert.True(snapshot.ProviderDescriptors.TryGetValue("mock", out var mockDescriptor));
            Assert.NotNull(mockDescriptor);
            Assert.Equal("legacy", mockDescriptor.DescriptorKind);
            Assert.Equal("model", mockDescriptor.BindingKind);
            Assert.True(mockDescriptor.Streaming);
            Assert.False(string.IsNullOrWhiteSpace(mockDescriptor.Fingerprint));
        }
        finally
        {
            if (root.Exists)
                root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task StagedOsxArm64NativeRuntime_RunManagedSessionTurnAsync_ExecutesFullTurnAndClosesCleanly()
    {
        if (!IsOsxArm64Host)
            return;

        var root = Directory.CreateTempSubdirectory("kp-ava-managed-turn-");
        try
        {
            var stateDir = Path.Combine(root.FullName, "state");
            var workspaceDir = Path.Combine(root.FullName, "workspace");
            Directory.CreateDirectory(stateDir);
            Directory.CreateDirectory(workspaceDir);

            var service = new AvaLocalRuntimeService(
                new AvaLocalRuntimeOptions(
                    IsEnabled: true,
                    StatePath: stateDir,
                    WorkspacePath: workspaceDir,
                    PollTimeoutMs: 50));

            var result = await service.RunManagedSessionTurnAsync(
                new AvaManagedSessionTurnRequestDto(
                    PromptText: "Summarize INR 4500 grocery ledger entry",
                    Provider: "mock",
                    WorkspaceLabel: "Kanakkupilla Managed Workspace",
                    SessionTitle: "Kanakkupilla Managed Session"));

            Assert.True(result.Succeeded, $"{result.FailureStep}: {result.FailureReason}");
            Assert.Equal(AvaRuntimeQualificationState.Ready, result.QualificationState);
            Assert.Null(result.FailureStep);
            Assert.False(string.IsNullOrWhiteSpace(result.WorkspaceId));
            Assert.False(string.IsNullOrWhiteSpace(result.SessionId));
            Assert.False(string.IsNullOrWhiteSpace(result.RunId));
            Assert.True(result.StreamedEventCount >= 1);
            Assert.True(result.SawTerminalRunEvent);
            Assert.Equal("completed", result.TerminalStatus);
            Assert.False(string.IsNullOrWhiteSpace(result.AssistantText));
            Assert.False(result.IsOwnershipUnresolved);
        }
        finally
        {
            if (root.Exists)
                root.Delete(recursive: true);
        }
    }

    private static AvaNativeManifest CreateLoaderStageOnlyManifest(
        bool runtimeOpenQualified,
        bool boundedEngineLifetimeQualified) => new(
        Schema: AvaNativeManifest.ExpectedSchema,
        AbiVersion: AvaAbiConstants.ExpectedAbiVersion,
        ProtocolVersion: AvaAbiConstants.ExpectedProtocolVersion,
        MetadataVersion: AvaAbiConstants.MetadataVersion,
        PackageVersion: "0.1.0",
        TargetTriple: "aarch64-apple-darwin",
        Architecture: "arm64",
        Rid: "osx-arm64",
        MinimumOs: "14.0",
        LibraryFilename: "libava_mobile_ffi.dylib",
        ArtifactPath: "osx-arm64/libava_mobile_ffi.dylib",
        InstallName: "@rpath/libava_mobile_ffi.dylib",
        LibraryBytes: 128,
        LibrarySha256: new string('0', 64),
        ExportedSymbols:
        [
            "ava_abi_version", "ava_runtime_open", "ava_submit", "ava_next_event",
            "ava_cancel", "ava_buffer_release", "ava_runtime_shutdown", "ava_runtime_close"
        ],
        QualificationStage: "loader-and-ABI",
        RuntimeOpenQualified: runtimeOpenQualified,
        BoundedEngineLifetimeQualified: boundedEngineLifetimeQualified,
        LoaderSmokeVerified: true);

    private static AvaNativeManifest CreateQualifiedManifest() => new(
        Schema: AvaNativeManifest.ExpectedSchema,
        AbiVersion: AvaAbiConstants.ExpectedAbiVersion,
        ProtocolVersion: AvaAbiConstants.ExpectedProtocolVersion,
        MetadataVersion: AvaAbiConstants.MetadataVersion,
        PackageVersion: "0.1.0",
        TargetTriple: "aarch64-apple-darwin",
        Architecture: "arm64",
        Rid: "osx-arm64",
        MinimumOs: "14.0",
        LibraryFilename: "libava_mobile_ffi.dylib",
        ArtifactPath: "osx-arm64/libava_mobile_ffi.dylib",
        InstallName: "@rpath/libava_mobile_ffi.dylib",
        LibraryBytes: 128,
        LibrarySha256: new string('0', 64),
        ExportedSymbols:
        [
            "ava_abi_version", "ava_runtime_open", "ava_submit", "ava_next_event",
            "ava_cancel", "ava_buffer_release", "ava_runtime_shutdown", "ava_runtime_close"
        ],
        QualificationStage: "bounded-engine-lifetime",
        RuntimeOpenQualified: true,
        BoundedEngineLifetimeQualified: true,
        LoaderSmokeVerified: true);

    private sealed class FakeQualifiedAvaNativeApi : IAvaNativeApi
    {
        private nint _allocatedPtr;

        public AvaModuleGeneration Generation { get; } = new(1);
        public bool IsPinnedForProcessLifetime { get; private set; }
        public string PayloadToReturn { get; set; } = """{"status":"ok","text":"ok"}""";
        public AvaStatus ReleaseStatus { get; set; } = AvaStatus.Ok;
        public int RuntimeOpenCalls { get; private set; }
        public int SubmitCalls { get; private set; }
        public int NextEventCalls { get; private set; }
        public int BufferReleaseCalls { get; private set; }
        public int ShutdownCalls { get; private set; }
        public int CloseCalls { get; private set; }

        public uint AbiVersion() => AvaAbiConstants.ExpectedAbiVersion;

        public AvaStatus RuntimeOpen(ReadOnlySpan<byte> utf8Path, out ulong handle)
        {
            RuntimeOpenCalls++;
            IsPinnedForProcessLifetime = true;
            handle = 101;
            return AvaStatus.Ok;
        }

        public AvaStatus Submit(ulong handle, ReadOnlySpan<byte> utf8Json, out ulong operation)
        {
            SubmitCalls++;
            operation = 202;
            return AvaStatus.Ok;
        }

        public AvaStatus NextEvent(ulong handle, uint timeoutMs, out AvaNativeBuffer buffer)
        {
            NextEventCalls++;
            var bytes = Encoding.UTF8.GetBytes(PayloadToReturn);
            _allocatedPtr = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, _allocatedPtr, bytes.Length);
            buffer = new AvaNativeBuffer(303, _allocatedPtr, (ulong)bytes.Length);
            return AvaStatus.Ok;
        }

        public AvaStatus Cancel(ulong handle, ulong operation) => AvaStatus.Ok;

        public AvaStatus BufferRelease(ulong bufferId)
        {
            BufferReleaseCalls++;
            if (_allocatedPtr != 0)
            {
                Marshal.FreeHGlobal(_allocatedPtr);
                _allocatedPtr = 0;
            }
            return ReleaseStatus;
        }

        public AvaStatus RuntimeShutdown(ulong handle)
        {
            ShutdownCalls++;
            return AvaStatus.Ok;
        }

        public AvaStatus RuntimeClose(ulong handle)
        {
            CloseCalls++;
            return AvaStatus.Ok;
        }
    }

    private sealed class FakeProtocolAvaNativeApi : IAvaNativeApi, IDisposable
    {
        private static long s_gen = 900;
        private readonly object _lock = new();
        private readonly Queue<(ulong Id, byte[] Data)> _events = new();
        private readonly Dictionary<ulong, nint> _allocated = new();
        private ulong _nextOp = 10;
        private ulong _nextBuf = 1000;
        private bool _runtimeClosed;

        public AvaModuleGeneration Generation { get; } = new(Interlocked.Increment(ref s_gen));
        public bool IsPinnedForProcessLifetime { get; private set; }
        public AvaStatus NextCloseStatus { get; set; } = AvaStatus.Ok;
        public string CapabilitiesResultJson { get; set; } =
            """{"providers":{"mock":{"tools":false,"vision":false,"structured_output":false,"streaming":true}},"tools":["file_read"],"desktop_automation":false,"process_execution":false,"autonomy":"supervised"}""";
        public string AssistantDeltaText { get; set; } = "Mock assistant reply";

        public int RuntimeOpenCalls { get; private set; }
        public int SubmitCalls { get; private set; }
        public int ShutdownCalls { get; private set; }
        public int CloseCalls { get; private set; }

        public uint AbiVersion() => AvaAbiConstants.ExpectedAbiVersion;

        public AvaStatus RuntimeOpen(ReadOnlySpan<byte> utf8Path, out ulong handle)
        {
            lock (_lock)
            {
                RuntimeOpenCalls++;
                IsPinnedForProcessLifetime = true;
                _runtimeClosed = false;
                handle = 777;
                return AvaStatus.Ok;
            }
        }

        public AvaStatus Submit(ulong handle, ReadOnlySpan<byte> utf8Json, out ulong operation)
        {
            var json = Encoding.UTF8.GetString(utf8Json);
            using var doc = JsonDocument.Parse(json);
            var reqId = doc.RootElement.GetProperty("id").GetString()!;
            var method = doc.RootElement.GetProperty("command").GetProperty("method").GetString()!;

            ulong op;
            lock (_lock)
            {
                SubmitCalls++;
                op = _nextOp++;

                var resultJson = method switch
                {
                    "hello" => """{"protocol_version":1}""",
                    "capabilities_list" => CapabilitiesResultJson,
                    "workspace_open" => """{"id":"ws-mock-1"}""",
                    "session_create" => """{"id":"sess-mock-1"}""",
                    "run_submit" => """{"id":"run-mock-1"}""",
                    _ => "{}"
                };

                var opText = op.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var reqIdJson = JsonSerializer.Serialize(reqId);
                EnqueueLocked(string.Concat(
                    """{"version":1,"kind":"response","operation_id":""",
                    opText,
                    ""","response":{"version":1,"id":""",
                    reqIdJson,
                    ""","result":""",
                    resultJson,
                    """}}"""));

                if (method == "run_submit")
                {
                    EnqueueLocked(string.Concat(
                        """{"version":1,"kind":"event","operation_id":""",
                        opText,
                        ""","event":{"sequence":1,"entity_id":"run-mock-1","kind":"model.event","data":{"run_id":"run-mock-1","session_id":"sess-mock-1","event":{"type":"text_delta","delta":""",
                        JsonSerializer.Serialize(AssistantDeltaText),
                        """}}}}"""));
                    EnqueueLocked(string.Concat(
                        """{"version":1,"kind":"event","operation_id":""",
                        opText,
                        ""","event":{"sequence":2,"entity_id":"run-mock-1","kind":"run.finished","data":{"run_id":"run-mock-1","session_id":"sess-mock-1","status":"completed","error":null}}}"""));
                }

                EnqueueLocked(string.Concat(
                    """{"version":1,"kind":"operation_finished","operation_id":""",
                    opText,
                    ""","request_id":""",
                    reqIdJson,
                    ""","cancel_requested":false}"""));
            }

            operation = op;
            return AvaStatus.Ok;
        }

        public AvaStatus NextEvent(ulong handle, uint timeoutMs, out AvaNativeBuffer buffer)
        {
            lock (_lock)
            {
                if (_events.Count == 0 && !_runtimeClosed && timeoutMs > 0)
                    Monitor.Wait(_lock, (int)timeoutMs);

                if (_events.Count == 0)
                {
                    buffer = default;
                    return _runtimeClosed ? AvaStatus.Closed : AvaStatus.Empty;
                }

                var item = _events.Dequeue();
                var ptr = item.Data.Length == 0 ? 0 : Marshal.AllocHGlobal(item.Data.Length);
                if (item.Data.Length > 0)
                    Marshal.Copy(item.Data, 0, ptr, item.Data.Length);

                _allocated[item.Id] = ptr;
                buffer = new AvaNativeBuffer(item.Id, ptr, (ulong)item.Data.Length);
                return AvaStatus.Ok;
            }
        }

        public AvaStatus Cancel(ulong handle, ulong operation) => AvaStatus.Ok;

        public AvaStatus BufferRelease(ulong bufferId)
        {
            lock (_lock)
            {
                if (_allocated.Remove(bufferId, out var ptr) && ptr != 0)
                    Marshal.FreeHGlobal(ptr);
                return AvaStatus.Ok;
            }
        }

        public AvaStatus RuntimeShutdown(ulong handle)
        {
            lock (_lock)
            {
                ShutdownCalls++;
                _runtimeClosed = true;
                Monitor.PulseAll(_lock);
            }
            return AvaStatus.Ok;
        }

        public AvaStatus RuntimeClose(ulong handle)
        {
            lock (_lock)
            {
                CloseCalls++;
                return NextCloseStatus;
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                foreach (var ptr in _allocated.Values)
                {
                    if (ptr != 0)
                        Marshal.FreeHGlobal(ptr);
                }
                _allocated.Clear();
                _runtimeClosed = true;
                Monitor.PulseAll(_lock);
            }
        }

        private void EnqueueLocked(string json)
        {
            _events.Enqueue((++_nextBuf, Encoding.UTF8.GetBytes(json)));
            Monitor.PulseAll(_lock);
        }
    }
}
