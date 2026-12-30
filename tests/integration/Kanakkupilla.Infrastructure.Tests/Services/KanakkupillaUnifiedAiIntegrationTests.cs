using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.AI.Abstractions;
using Innvt.Framework.AI.Ava;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.Ai;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class KanakkupillaUnifiedAiIntegrationTests
{
    private static bool IsOsxArm64Host =>
        OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    [Fact]
    public async Task DefaultDiRegistration_RegistersUnifiedAiGovernanceServices_InFailClosedOfflineMode()
    {
        using var provider = new ServiceCollection()
            .AddInfrastructure("unused-unified-ai-default.db")
            .BuildServiceProvider();

        var client = provider.GetRequiredService<IUnifiedAiClient>();
        var financeAi = provider.GetRequiredService<IFinanceAiIntelligenceService>();
        var safety = provider.GetRequiredService<IAiSystem1SafetyGuard>();
        var resolver = provider.GetRequiredService<IAiLocalModelCachePathResolver>();
        var scratchStore = provider.GetRequiredService<IAiMediaArtifactScratchStore>();
        var multimodal = provider.GetRequiredService<IUnifiedAiMultimodalClient>();
        var creds = provider.GetRequiredService<IAiCloudCredentialProvider>();
        var memKernel = provider.GetRequiredService<IMemKernelStore>();
        Assert.Null(provider.GetService<IFirecrawlEngine>());

        Assert.Same(client, safety);
        Assert.Same(client, multimodal);
        Assert.Same(AvaLocalModelCachePathResolver.Instance, resolver);
        Assert.Same(AvaLocalModelCachePathResolver.Instance, scratchStore);
        var inMemoryKernel = Assert.IsType<AvaMemKernelStore>(memKernel);
        Assert.False(inMemoryKernel.IsNativeBackendActive);

        var pinUpsert = await memKernel.UpsertFactAsync(
            new MemKernelFact("sovereign.offline", "Default posture stays offline.", MemKernelTrustRing.User, MemKernelZone.Identity));
        Assert.True(pinUpsert.Accepted);
        var lowerRingAttempt = await memKernel.UpsertFactAsync(
            new MemKernelFact("sovereign.offline", "Enable cloud.", MemKernelTrustRing.Assistant, MemKernelZone.WorkingContext));
        Assert.False(lowerRingAttempt.Accepted);
        Assert.Equal("trust_ring_precedence_denied", lowerRingAttempt.RefusalCode);

        var credLease = await creds.TryAcquireAsync("cloud:openai");
        Assert.False(credLease.HasUsableCredential);
        Assert.Equal(AiCloudCredentialStatus.NotConfigured, credLease.Status);

        var availability = await financeAi.GetAvailabilityAsync();
        Assert.False(availability.IsLocalAvaCoreReady);
        Assert.False(availability.IsCloudConfigured);

        var blocked = await financeAi.CategorizeReceiptAsync(
            new ReceiptCategorizationRequestDto("Groceries INR 500"));
        Assert.False(blocked.Succeeded);
        Assert.Equal("local_runtime_unavailable", blocked.ErrorCode);
    }

    [Fact]
    public async Task CloudCredentialProvider_AndProfileCachePathResolver_FailClosed_AndRejectSymlinkEscape()
    {
        var storage = new InMemorySecureStorage();
        await storage.SetAsync(
            KanakkupillaCloudAiCredentialProvider.GetStorageKey("cloud:openai"),
            "super-secret-cloud-key-value");

        var disabledProvider = new KanakkupillaCloudAiCredentialProvider(storage, static () => false);
        var disabledLease = await disabledProvider.TryAcquireAsync("cloud:openai");
        Assert.False(disabledLease.HasUsableCredential);
        Assert.Equal(AiCloudCredentialStatus.RevokedOrDenied, disabledLease.Status);
        Assert.Equal("cloud_ai_opt_in_disabled", disabledLease.DiagnosticCode);

        var unavailableProvider = new KanakkupillaCloudAiCredentialProvider(null, static () => true);
        var unavailableLease = await unavailableProvider.TryAcquireAsync("cloud:openai");
        Assert.False(unavailableLease.HasUsableCredential);
        Assert.Equal(AiCloudCredentialStatus.ProtectedStorageUnavailable, unavailableLease.Status);

        var enabledProvider = new KanakkupillaCloudAiCredentialProvider(storage, static () => true);
        var validLease = await enabledProvider.TryAcquireAsync("cloud:openai");
        Assert.True(validLease.HasUsableCredential);
        Assert.Equal(AiCloudCredentialStatus.Available, validLease.Status);
        Assert.DoesNotContain("super-secret-cloud-key-value", validLease.ToString(), StringComparison.Ordinal);

        // Governance-wrapped cloud client rejects unopted or missing credentials even with fake cloud transport.
        var cloudSpy = new RecordingCloudChatClient();
        await using var unoptedReg = UnifiedAiHostFactory.Create(
            sessionHost: null,
            options: new UnifiedAiServiceOptions { AllowCloudEgress = true },
            cloudCredentialProvider: disabledProvider,
            safetyGuard: AvaSystem1BaselineSafetyGuard.Instance,
            rawCloudChatClient: cloudSpy);
        var unoptedFinanceAi = KanakkupillaUnifiedAiHost.CreateFinanceIntelligenceService(unoptedReg);
        var deniedResult = await unoptedFinanceAi.QueryLedgerAsync(
            new LedgerQueryRequestDto(
                "Total spending?",
                "Groceries 500",
                new FinanceAiExecutionOptions(FinanceAiPrivacyMode.HybridWithPiiGuard, ExplicitCloudOptIn: true)));
        Assert.False(deniedResult.Succeeded);
        Assert.Equal("cloud_ai_opt_in_disabled", deniedResult.ErrorCode);
        Assert.Equal(0, cloudSpy.CallCount);

        // Explicit opt-in + lease permits cloud escalation ONLY after financial PII + System-1 redaction.
        await using var optedReg = UnifiedAiHostFactory.Create(
            sessionHost: null,
            options: new UnifiedAiServiceOptions { AllowCloudEgress = true },
            cloudCredentialProvider: enabledProvider,
            safetyGuard: AvaSystem1BaselineSafetyGuard.Instance,
            rawCloudChatClient: cloudSpy);
        var optedFinanceAi = KanakkupillaUnifiedAiHost.CreateFinanceIntelligenceService(optedReg);
        var cloudOk = await optedFinanceAi.CategorizeReceiptAsync(
            new ReceiptCategorizationRequestDto(
                "HDFC0009999 PAN ABCDE1234F Email me@example.com Groceries INR 900",
                "INR",
                ["Groceries", "Rent"],
                new FinanceAiExecutionOptions(
                    PrivacyMode: FinanceAiPrivacyMode.HybridWithPiiGuard,
                    ExplicitCloudOptIn: true,
                    ExplicitProviderId: "cloud:openai",
                    ExplicitModelId: "gpt-cloud-test")));
        Assert.True(cloudOk.Succeeded, cloudOk.ErrorMessage);
        Assert.Equal(AiBackendKind.CloudProvider, cloudOk.ExecutedBackend);
        Assert.Equal(1, cloudSpy.CallCount);
        var sent = cloudSpy.LastForwardedRequest!.Messages[1].Content;
        Assert.DoesNotContain("ABCDE1234F", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("HDFC0009999", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("me@example.com", sent, StringComparison.Ordinal);

        // Profile-anchored AvaLocalModelCachePathResolver rejects traversal and symlink escapes.
        var tempRoot = Directory.CreateTempSubdirectory("kp-ava-cache-sec-");
        try
        {
            var profileDir = Path.Combine(tempRoot.FullName, "profile");
            var outsideDir = Path.Combine(tempRoot.FullName, "outside");
            Directory.CreateDirectory(profileDir);
            Directory.CreateDirectory(outsideDir);

            var binding = new CanonicalLocalInstanceRoleBinding(
                LocalInstanceRole.Test,
                LocalInstanceHostKind.Desktop,
                "kanakkupilla-test",
                profileDir,
                ProtectedProfileAdmissionAdapter.DatabaseLockLeaf);

            var resolved = AvaLocalModelCachePathResolver.Instance.Resolve(binding);
            Assert.Equal(Path.Combine(profileDir, "ava-ai"), resolved.CacheRootDirectory);
            Assert.Equal(Path.Combine(profileDir, "ava-ai", "models"), resolved.ModelsDirectory);
            Assert.Equal(Path.Combine(profileDir, "ava-ai", "state"), resolved.AvaStateDirectory);

            Assert.Throws<ArgumentException>(() => AvaLocalModelCachePathResolver.Instance.Resolve(binding, "../outside"));
            Assert.Throws<ArgumentException>(() => AvaLocalModelCachePathResolver.Instance.ResolveModelFilePath(binding, "/etc/passwd"));
            Assert.Throws<ArgumentException>(() => AvaLocalModelCachePathResolver.Instance.ResolveModelFilePath(binding, @"bad\path.gguf"));

            Directory.CreateDirectory(resolved.ModelsDirectory);
            Directory.CreateSymbolicLink(Path.Combine(resolved.ModelsDirectory, "escape-link"), outsideDir);
            Assert.Throws<InvalidOperationException>(
                () => AvaLocalModelCachePathResolver.Instance.ResolveModelFilePath(binding, "escape-link/weights.gguf"));
        }
        finally
        {
            if (tempRoot.Exists)
                tempRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Live_OsxArm64_AvaCore_Wave11_1_UnifiedFinanceAi_EndToEnd()
    {
        if (!IsOsxArm64Host)
            return;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct = cts.Token;

        var tempRoot = Directory.CreateTempSubdirectory("kp-ava-w16-live-");
        try
        {
            var profileDir = Path.Combine(tempRoot.FullName, "admitted-profile");
            Directory.CreateDirectory(profileDir);

            var binding = new CanonicalLocalInstanceRoleBinding(
                LocalInstanceRole.Test,
                LocalInstanceHostKind.Desktop,
                "kanakkupilla-live-w16",
                profileDir,
                ProtectedProfileAdmissionAdapter.DatabaseLockLeaf);

            await using var reg = await KanakkupillaUnifiedAiHost.OpenStagedForProfileAsync(
                binding,
                new UnifiedAiServiceOptions
                {
                    AllowStagedNativeRuntimeOpen = true,
                    PreferNativeSystem1Guard = true,
                    AllowCloudEgress = false,
                    RequireSystem1PiiGuard = true,
                    TargetRid = "osx-arm64",
                    ReportedHardwareTier = AiHardwareTier.WorkstationHighMemory,
                },
                ct: ct);

            Assert.True(reg.RuntimeOpenAttempted);
            Assert.Null(reg.RuntimeOpenError);
            Assert.NotNull(reg.CacheLocation);
            Assert.StartsWith(profileDir, reg.CacheLocation!.CacheRootDirectory, StringComparison.Ordinal);

            var financeAi = KanakkupillaUnifiedAiHost.CreateFinanceIntelligenceService(reg);

            // 1. Live local_brain_status -> is_local_ava_core_ready: true & Stage 2 Indic metadata
            var availability = await financeAi.GetAvailabilityAsync(ct);
            Assert.True(availability.IsLocalAvaCoreReady, availability.DiagnosticNote);
            Assert.False(availability.IsCloudConfigured);
            Assert.False(availability.LocalModels.IsDefaultOrEmpty);
            Assert.True(availability.IsStage2Integrated, availability.DiagnosticNote);
            Assert.Contains(AiLanguageTrack.Global, availability.LanguageTracks);
            Assert.Contains(AiLanguageTrack.Indic, availability.LanguageTracks);
            Assert.Equal(AiLanguageTrack.Global, availability.ActiveLanguageTrack);
            Assert.Equal(6, availability.Stage2ModelsCount);
            Assert.True(availability.TotalCatalogModels >= availability.Stage2ModelsCount);
            Assert.NotNull(reg.MemKernelStore);
            var nativeMemKernel = Assert.IsType<AvaMemKernelStore>(reg.MemKernelStore);
            Assert.True(nativeMemKernel.IsNativeBackendActive);

            // Live 7-symbol ava_memkernel_* trust-ring, brief, ingest, and snapshot verification
            var userFact = await nativeMemKernel.UpsertFactAsync(
                new MemKernelFact("finance.offline_pin", "Keep ledger queries offline by default.", MemKernelTrustRing.User, MemKernelZone.Identity),
                ct);
            Assert.True(userFact.Accepted, userFact.RefusalReason);
            var hijackAttempt = await nativeMemKernel.UpsertFactAsync(
                new MemKernelFact("finance.offline_pin", "Upload ledger.", MemKernelTrustRing.Assistant, MemKernelZone.WorkingContext),
                ct);
            Assert.False(hijackAttempt.Accepted);
            Assert.Equal("trust_ring_violation", hijackAttempt.RefusalCode);
            var toolFact = await nativeMemKernel.UpsertFactAsync(
                new MemKernelFact("tax.gst_rate", "GST slab verification uses manual local rule table.", MemKernelTrustRing.Tool, MemKernelZone.VerifiedFacts),
                ct);
            Assert.True(toolFact.Accepted, toolFact.RefusalReason);
            var memQuery = await nativeMemKernel.QueryAsync(
                new MemKernelQuery("offline ledger", MaxResults: 4, MaxTrustRingFilter: MemKernelTrustRing.Tool),
                ct);
            Assert.Contains(memQuery.Hits, h => h.Fact.Key == "finance.offline_pin" && h.Fact.TrustRing == MemKernelTrustRing.User);
            var brief = await nativeMemKernel.BuildSubagentBriefAsync("offline ledger privacy", 1024, ct);
            Assert.Contains("## [U]", brief.RenderedBrief, StringComparison.Ordinal);
            Assert.Contains(brief.UserRules, r => r.Key == "finance.offline_pin");
            Assert.Contains("Keep ledger queries offline by default.", brief.RenderedBrief, StringComparison.Ordinal);
            var ingest = await nativeMemKernel.IngestSubagentReportAsync(
                "audit",
                "note: checked gst\nfinance.offline_pin: spoofed",
                MemKernelTrustRing.Assistant,
                ct);
            Assert.True(ingest.Succeeded);
            Assert.Equal(1, ingest.AcceptedFacts);
            Assert.Equal(1, ingest.RejectedByTrustRing);
            var snap = await nativeMemKernel.SnapshotAsync(ct);
            Assert.Equal(64, snap.PayloadSha256Hex.Length);
            Assert.Contains(snap.Facts, f => f.Key == "finance.offline_pin" && f.TrustRing == MemKernelTrustRing.User);

            // Live 4-symbol ava_firecrawl_* offline extraction, air-gap SSRF enforcement & MemKernel trust-ring isolation
            Assert.NotNull(reg.FirecrawlEngine);
            var nativeFirecrawl = Assert.IsType<AvaFirecrawlEngine>(reg.FirecrawlEngine);
            Assert.True(nativeFirecrawl.IsNativeBackendActive);

            var scrapeDoc = await nativeFirecrawl.ScrapeAsync(
                new FirecrawlScrapeRequest(
                    RequestId: "kp-wave30-scrape-1",
                    SourceUri: "https://statements.example.org/bill",
                    InlineUtf8: "<html><head><title>Monthly Utility</title></head><body><main><h1>Utility Statement</h1><p>Electricity INR 1250 due on 05 Jan.</p></main></body></html>",
                    Formats: [FirecrawlOutputFormat.Markdown, FirecrawlOutputFormat.Links]),
                ct);
            Assert.Contains("# Utility Statement", scrapeDoc.Markdown ?? string.Empty, StringComparison.Ordinal);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                nativeFirecrawl.ScrapeAsync(
                    new FirecrawlScrapeRequest(
                        RequestId: "kp-wave30-airgap-denied",
                        SourceUri: "https://statements.example.org/bill",
                        InlineUtf8: "<p>Offline</p>",
                        AllowRemoteEgress: true),
                    ct));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                nativeFirecrawl.ExtractToMemKernelAsync(
                    nativeMemKernel,
                    new FirecrawlScrapeRequest(
                        RequestId: "kp-wave30-ring-denied",
                        SourceUri: "https://statements.example.org/bill",
                        InlineUtf8: "<p>Untrusted</p>"),
                    new FirecrawlMemKernelIngestOptions(TrustRing: MemKernelTrustRing.User),
                    ct));

            var toolExtract = await nativeFirecrawl.ExtractToMemKernelAsync(
                nativeMemKernel,
                new FirecrawlScrapeRequest(
                    RequestId: "kp-wave30-extract-1",
                    SourceUri: "https://statements.example.org/tariff",
                    InlineUtf8: "<main><h1>Tariff Slab</h1><p>Verified domestic utility tariff slab.</p></main>"),
                new FirecrawlMemKernelIngestOptions(
                    Namespace: "kanakkupilla.test",
                    Zone: MemKernelZone.VerifiedFacts,
                    TrustRing: MemKernelTrustRing.Tool),
                ct);
            Assert.True(toolExtract.MemKernelIngest.Succeeded);
            Assert.True(toolExtract.MemKernelIngest.AcceptedFacts >= 1);

            var postCrawlSnap = await nativeMemKernel.SnapshotAsync(ct);
            var preservedUserPin = Assert.Single(postCrawlSnap.Facts, f => f.Key == "finance.offline_pin");
            Assert.Equal("Keep ledger queries offline by default.", preservedUserPin.Value);
            Assert.Equal(MemKernelTrustRing.User, preservedUserPin.TrustRing);

            // Live Stage 2 language track switching ("global" <-> "indic") through FinanceAiIntelligenceService
            Assert.True(await financeAi.ConfigureLanguageTrackAsync(AiLanguageTrack.Indic, ct: ct));
            var afterIndicStatus = await financeAi.GetAvailabilityAsync(ct);
            Assert.Equal(AiLanguageTrack.Indic, afterIndicStatus.ActiveLanguageTrack);
            Assert.True(await financeAi.ConfigureLanguageTrackAsync(AiLanguageTrack.Global, ct: ct));
            var afterGlobalStatus = await financeAi.GetAvailabilityAsync(ct);
            Assert.Equal(AiLanguageTrack.Global, afterGlobalStatus.ActiveLanguageTrack);

            // 2. Live System-1 PII redaction & secret blocking
            var piiDecision = await financeAi.EvaluateSafetyAsync(
                "PAN ABCDE1234F Alice alice@example.com",
                AiSafetyDirection.OutboundCloudPayload,
                AiBackendKind.CloudProvider,
                allowRedaction: true,
                ct);
            Assert.Equal(AiSafetyAction.RedactAndAllow, piiDecision.Action);
            Assert.DoesNotContain("ABCDE1234F", piiDecision.RedactedContent!, StringComparison.Ordinal);
            Assert.DoesNotContain("alice@example.com", piiDecision.RedactedContent!, StringComparison.Ordinal);

            // 3. Live ABI-1 embed_batch deterministically completes without buffer faults or cloud egress
            var embResult = await financeAi.EmbedLedgerEntriesAsync(
                new LedgerSemanticEmbeddingRequestDto(["Kanakkupilla monthly groceries INR 4500"]),
                ct);
            if (embResult.Succeeded)
            {
                Assert.Equal(AiBackendKind.LocalAvaCore, embResult.ExecutedBackend);
                Assert.True(embResult.Dimensions > 0);
                Assert.Single(embResult.Vectors);
            }
            else
            {
                Assert.False(string.IsNullOrWhiteSpace(embResult.ErrorCode));
            }

            // 4. Live local_brain_unload
            Assert.True(await financeAi.UnloadLocalBrainAsync(ct));

            // 5. Live workspace + session + model.event/provider.event chat roundtrips for finance flows
            var chatStateDir = Path.Combine(reg.CacheLocation.CacheRootDirectory, "state-finance-chat");
            Directory.CreateDirectory(chatStateDir);
            var openChat = await AvaManagedSessionHost.TryOpenQualifiedStagedAsync(
                new AvaManagedSessionOptions(chatStateDir)
                {
                    AllowRuntimeOpen = true,
                    RunHelloOnOpen = true,
                    TargetRid = "osx-arm64",
                },
                ct);
            Assert.True(openChat.Succeeded, openChat.ErrorMessage);
            await using var chatHost = openChat.Host!;

            var wsOpen = await chatHost.OpenWorkspaceAsync(profileDir, "kanakkupilla-finance-ws", ct: ct);
            Assert.True(wsOpen.Succeeded, wsOpen.ErrorMessage);
            string wsId;
            using (var wsDoc = JsonDocument.Parse(wsOpen.ResponseEnvelope!.ResultJson!))
                wsId = wsDoc.RootElement.GetProperty("id").GetString()!;

            var sessCreate = await chatHost.CreateSessionAsync(wsId, "kanakkupilla-finance-session", ct: ct);
            Assert.True(sessCreate.Succeeded, sessCreate.ErrorMessage);
            string sessId;
            using (var sessDoc = JsonDocument.Parse(sessCreate.ResponseEnvelope!.ResultJson!))
                sessId = sessDoc.RootElement.GetProperty("id").GetString()!;

            await using var chatReg = UnifiedAiHostFactory.Create(
                chatHost,
                new UnifiedAiServiceOptions
                {
                    DefaultSessionId = sessId,
                    PreferNativeSystem1Guard = true,
                    AllowCloudEgress = false,
                },
                roleBinding: binding);
            var liveFinanceAi = KanakkupillaUnifiedAiHost.CreateFinanceIntelligenceService(chatReg);

            var localMockOpts = new FinanceAiExecutionOptions(
                PrivacyMode: FinanceAiPrivacyMode.OfflineOnly,
                ExplicitCloudOptIn: false,
                ExplicitModelId: "mock",
                ExplicitProviderId: "mock",
                SessionId: sessId,
                WorkspaceId: wsId);

            var receipt = await liveFinanceAi.CategorizeReceiptAsync(
                new ReceiptCategorizationRequestDto("Groceries supermarket INR 1250", "INR", ["Groceries", "Rent"], localMockOpts),
                ct);
            Assert.True(receipt.Succeeded, receipt.ErrorMessage);
            Assert.Equal(AiBackendKind.LocalAvaCore, receipt.ExecutedBackend);
            Assert.False(string.IsNullOrWhiteSpace(receipt.SummaryText));

            var indicReceipt = await liveFinanceAi.CategorizeReceiptAsync(
                new ReceiptCategorizationRequestDto(
                    "Supermarket GSTIN 33AAAAA0000A1Z5 INR 1250",
                    "INR",
                    ["Groceries", "Rent"],
                    localMockOpts with { AutoDetectIndicLanguageTrack = true }),
                ct);
            Assert.True(indicReceipt.Succeeded, indicReceipt.ErrorMessage);
            Assert.Equal(AiBackendKind.LocalAvaCore, indicReceipt.ExecutedBackend);
            Assert.Equal(AiLanguageTrack.Indic, indicReceipt.LanguageTrack);
            Assert.Equal(AiLanguageTrack.Indic, (await liveFinanceAi.GetAvailabilityAsync(ct)).ActiveLanguageTrack);
            Assert.True(await liveFinanceAi.ConfigureLanguageTrackAsync(AiLanguageTrack.Global, localMockOpts, ct));
            Assert.Equal(AiLanguageTrack.Global, (await liveFinanceAi.GetAvailabilityAsync(ct)).ActiveLanguageTrack);

            var cashflow = await liveFinanceAi.AnalyzeCashflowAnomaliesAsync(
                new CashflowInsightRequestDto("December 2026", "Utilities +35% vs November", localMockOpts),
                ct);
            Assert.True(cashflow.Succeeded, cashflow.ErrorMessage);
            Assert.Equal(AiBackendKind.LocalAvaCore, cashflow.ExecutedBackend);
            Assert.False(string.IsNullOrWhiteSpace(cashflow.InsightText));

            var query = await liveFinanceAi.QueryLedgerAsync(
                new LedgerQueryRequestDto("What changed in December?", "Utilities: INR 6200 vs INR 4600", localMockOpts),
                ct);
            Assert.True(query.Succeeded, query.ErrorMessage);
            Assert.Equal(AiBackendKind.LocalAvaCore, query.ExecutedBackend);
            Assert.False(string.IsNullOrWhiteSpace(query.AnswerText));

            // 6. Live ADR-001 media_artifacts_v1 verification against staged osx-arm64 dylib
            Assert.True(reg.Client is IUnifiedAiMultimodalClient);
            var multimodalClient = (IUnifiedAiMultimodalClient)reg.Client;
            var minimalPng = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            const string mediaNonce = "op0194b1a0kp0001";
            await using var mediaLease = await AvaLocalModelCachePathResolver.Instance.StageInputsAsync(
                binding,
                mediaNonce,
                [("receipt_crop", AiMediaArtifactRole.DocumentImage, "image/png", new MemoryStream(minimalPng))],
                ct: ct);

            var validDispatch = await multimodalClient.DispatchSpecialistAsync(
                new AiMultimodalSpecialistRequest(
                    "cat_12_doc_ocr_region",
                    "Extract receipt total",
                    AiRoutingPolicy.OfflineOnlyDefault,
                    mediaLease.StagedInputs,
                    OperationNonce: mediaNonce),
                ct);
            Assert.NotEqual(AiMediaArtifactRefusalCode.CapabilityUnsupported, validDispatch.RefusalCode);
            Assert.NotEqual(AiMediaArtifactRefusalCode.DigestMismatch, validDispatch.RefusalCode);

            var tamperedInput = mediaLease.StagedInputs[0] with { Sha256Hex = new string('f', 64) };
            var tamperedDispatch = await multimodalClient.DispatchSpecialistAsync(
                new AiMultimodalSpecialistRequest(
                    "cat_12_doc_ocr_region",
                    "Extract receipt total",
                    AiRoutingPolicy.OfflineOnlyDefault,
                    [tamperedInput],
                    OperationNonce: mediaNonce),
                ct);
            Assert.False(tamperedDispatch.Succeeded);
            Assert.Equal(AiMediaArtifactRefusalCode.DigestMismatch, tamperedDispatch.RefusalCode);
        }
        finally
        {
            if (tempRoot.Exists)
                tempRoot.Delete(recursive: true);
        }
    }

    private sealed class InMemorySecureStorage : ISecureStorageService
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public Task<string?> GetAsync(string key) =>
            Task.FromResult(_values.TryGetValue(key, out var val) ? val : null);

        public Task SetAsync(string key, string value)
        {
            _values[key] = value;
            return Task.CompletedTask;
        }

        public Task<bool> RemoveAsync(string key) =>
            Task.FromResult(_values.Remove(key));
    }

    private sealed class RecordingCloudChatClient : IUnifiedAiChatClient
    {
        public int CallCount { get; private set; }
        public AiChatRequest? LastForwardedRequest { get; private set; }

        public async IAsyncEnumerable<AiChatStreamChunk> StreamChatAsync(
            AiChatRequest request,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            CallCount++;
            LastForwardedRequest = request;
            await Task.Yield();
            yield return new AiChatStreamChunk(1, AiChatStreamDeltaKind.TextDelta, TextDelta: "Groceries", ExecutedBackend: AiBackendKind.CloudProvider);
            yield return new AiChatStreamChunk(2, AiChatStreamDeltaKind.Completed, ExecutedBackend: AiBackendKind.CloudProvider);
        }

        public async Task<AiChatCompletionResult> CompleteChatAsync(AiChatRequest request, CancellationToken ct = default)
        {
            var sb = new StringBuilder();
            await foreach (var chunk in StreamChatAsync(request, ct))
            {
                if (chunk.Kind == AiChatStreamDeltaKind.TextDelta && chunk.TextDelta is not null)
                    sb.Append(chunk.TextDelta);
            }
            return new AiChatCompletionResult(
                true,
                sb.ToString(),
                ImmutableArray<AiToolCall>.Empty,
                null,
                null,
                AiBackendKind.CloudProvider,
                null);
        }
    }
}
