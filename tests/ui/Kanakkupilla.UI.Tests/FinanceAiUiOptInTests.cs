using System.Collections.Immutable;
using Avalonia;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Innvt.Framework.AI.Abstractions;
using Innvt.Framework.Modules.Chat;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class FinanceAiUiOptInTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task LocalAssistant_RemainsDisabledByDefault_AndRoutesUnmatchedQueryThroughOfflineAvaOnlyAfterOptIn()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(FinanceAiUiOptInTests));
        await session.Dispatch<bool>(async () =>
        {
            var stubAi = new RecordingFinanceAiService();
            using var host = new LocalAssistantChatTestHost((input, _, _) =>
                Task.FromResult(new LocalAssistantResultDto("Rule fallback", Kanakkupilla.Application.Services.FeatureIds.More, false, false, false)));
            var optInActor = new LocalAssistantViewModel(
                RecordingServiceProxy.Create<ILocalAssistantService>((_, _) =>
                    Task.FromResult(new LocalAssistantResultDto("Rule fallback", Kanakkupilla.Application.Services.FeatureIds.More, false, false, false))),
                _ => { },
                host.Actor.Dashboard,
                host.Actor.HostServices,
                stubAi);

            host.Actor.Dashboard.SelectedFeatureId = Kanakkupilla.Application.Services.FeatureIds.Assistant;
            host.Actor.Dashboard.ActiveTab = optInActor;
            host.View.DataContext = optInActor;
            host.Show();
            await optInActor.OnNavigatedToAsync();

            var chatView = Assert.Single(host.View.GetVisualDescendants().OfType<ChatView>());
            Assert.Null(chatView.Presentation!.ObservedProviderCapabilities);
            Assert.False(optInActor.IsLocalAiOptedIn);

            // Without opt-in, unmatched query stays rule-based with zero AI calls.
            optInActor.InputText = "summarize my cashflow";
            await optInActor.SendCommand.ExecuteAsync(null);
            Assert.Equal(0, stubAi.QueryCalls);

            // Toggle explicit opt-in -> routes strictly OfflineOnly / ExplicitCloudOptIn=false.
            optInActor.ToggleLocalAiOptInCommand.Execute(null);
            Assert.True(optInActor.IsLocalAiOptedIn);

            optInActor.InputText = "which categories grew most?";
            await optInActor.SendCommand.ExecuteAsync(null);
            Assert.Equal(1, stubAi.QueryCalls);
            Assert.Equal(FinanceAiPrivacyMode.OfflineOnly, stubAi.LastQueryOptions!.PrivacyMode);
            Assert.False(stubAi.LastQueryOptions.ExplicitCloudOptIn);
            Assert.True(stubAi.LastQueryOptions.AutoDetectIndicLanguageTrack);
            Assert.Contains(optInActor.Messages, msg => msg.IsSensitive && msg.Text.Contains("Groceries accounted", StringComparison.Ordinal));
            Assert.Contains("LocalAvaCore", optInActor.AiProvenanceText, StringComparison.Ordinal);

            // Departure clears opt-in and sensitive AI provenance immediately.
            await optInActor.OnNavigatedFromAsync();
            Assert.False(optInActor.IsLocalAiOptedIn);
            Assert.Equal(string.Empty, optInActor.AiProvenanceText);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReportsAndStatementReview_ConsumeFinanceAiAsOfflineAdvisoryWithoutMutatingLedger()
    {
        var stubAi = new RecordingFinanceAiService();

        var reportDto = new MonthlyReportDto(2026, 8, Currency.INR, 50_000m, 20_000m, 30_000m, 0.60d, [], 5);
        var dashboardDto = new DashboardSummaryDto(Currency.INR, 100_000m, 50_000m, 20_000m, 30_000m, 80, 1, 0, 0m, 0, 0m, [], new(true, true, 1, 1, 0, 0, 0, 0));
        var reportsVm = new ReportsViewModel(
            RecordingServiceProxy.Create<IReportService>((m, _) =>
                m.Name == nameof(IReportService.GetMonthlyReportAsync) ? Task.FromResult(reportDto) : throw new NotSupportedException(m.Name)),
            RecordingServiceProxy.Create<IPhaseOneDashboardService>((m, _) =>
                m.Name == nameof(IPhaseOneDashboardService.GetSummaryAsync) ? Task.FromResult(dashboardDto) : throw new NotSupportedException(m.Name)),
            RecordingServiceProxy.Create<IPhaseOneReportExportService>((_, _) => Task.CompletedTask),
            RecordingServiceProxy.Create<IUserFileService>((_, _) => Task.FromResult<IUserFile?>(null)),
            TimeProvider.System,
            financeAi: stubAi);

        await reportsVm.OnNavigatedToAsync();
        await reportsVm.RequestLocalAiInsightCommand.ExecuteAsync(null);
        Assert.Equal(1, stubAi.InsightCalls);
        Assert.Contains("advisory only", reportsVm.AiInsightText, StringComparison.Ordinal);

        await reportsVm.OnNavigatedFromAsync();
        Assert.Equal(string.Empty, reportsVm.AiInsightText);

        var row = new StatementReviewItemDto(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Main",
            new DateOnly(2026, 8, 2),
            TransactionType.Expense,
            1_200m,
            Currency.INR,
            "STMT-1",
            "FRESH MART CHENNAI",
            "other",
            "Other",
            [],
            null,
            null,
            null,
            null,
            [],
            "No rule match",
            IsAmbiguous: false)
        {
            IsReviewEligible = true,
        };
        var reviewService = RecordingServiceProxy.Create<IStatementReviewService>((m, _) => m.Name switch
        {
            nameof(IStatementReviewService.GetQueueAsync) => Task.FromResult(new StatementReviewQueueDto(1, [row], [], [])),
            _ => throw new InvalidOperationException($"AI hint must not mutate statement review via {m.Name}."),
        });

        var statementVm = new StatementReviewViewModel(
            RecordingServiceProxy.Create<INavigationService>((_, _) => Task.CompletedTask),
            reviewService,
            financeAi: stubAi);
        await statementVm.OnNavigatedToAsync();
        await statementVm.SuggestSelectedCategoryWithAiCommand.ExecuteAsync(null);
        Assert.Equal(1, stubAi.CategorizeCalls);
        Assert.Contains("Advisory Ava category hint", statementVm.StatusText, StringComparison.Ordinal);
        Assert.Contains("food", statementVm.StatusText, StringComparison.Ordinal);
    }

    private sealed class RecordingFinanceAiService : IFinanceAiIntelligenceService
    {
        public int QueryCalls { get; private set; }
        public int InsightCalls { get; private set; }
        public int CategorizeCalls { get; private set; }
        public FinanceAiExecutionOptions? LastQueryOptions { get; private set; }

        public Task<AiRuntimeAvailabilitySnapshot> GetAvailabilityAsync(CancellationToken ct = default)
            => Task.FromResult(new AiRuntimeAvailabilitySnapshot(
                AiHardwareTier.DesktopUnifiedMemory,
                8192,
                IsLocalAvaCoreReady: true,
                IsCloudConfigured: false,
                LocalModels: ImmutableArray<AiLocalModelDescriptor>.Empty,
                ObservedAtUtc: DateTimeOffset.UtcNow));

        public Task<AiSafetyDecision> EvaluateSafetyAsync(string content, AiSafetyDirection direction, AiBackendKind targetBackend, bool allowRedaction = true, CancellationToken ct = default)
            => Task.FromResult(new AiSafetyDecision(AiSafetyAction.Allow, AiSafetyRiskCategory.None, AllowsCloudEgress: false));

        public Task<ReceiptCategorizationResultDto> CategorizeReceiptAsync(ReceiptCategorizationRequestDto request, CancellationToken ct = default)
        {
            CategorizeCalls++;
            return Task.FromResult(new ReceiptCategorizationResultDto(true, "food", "Local Ava merchant classification.", AiBackendKind.LocalAvaCore));
        }

        public Task<CashflowInsightResultDto> AnalyzeCashflowAnomaliesAsync(CashflowInsightRequestDto request, CancellationToken ct = default)
        {
            InsightCalls++;
            return Task.FromResult(new CashflowInsightResultDto(true, "Surplus stayed positive.", AiBackendKind.LocalAvaCore));
        }

        public Task<LedgerQueryResultDto> QueryLedgerAsync(LedgerQueryRequestDto request, CancellationToken ct = default)
        {
            QueryCalls++;
            LastQueryOptions = request.Options;
            return Task.FromResult(new LedgerQueryResultDto(true, "Groceries accounted for the largest category this month.", AiBackendKind.LocalAvaCore));
        }

        public Task<LedgerSemanticEmbeddingResultDto> EmbedLedgerEntriesAsync(LedgerSemanticEmbeddingRequestDto request, CancellationToken ct = default)
            => Task.FromResult(new LedgerSemanticEmbeddingResultDto(false, [], 0, AiBackendKind.Unknown));

        public Task<bool> ConfigureLanguageTrackAsync(AiLanguageTrack languageTrack, FinanceAiExecutionOptions? options = null, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<bool> UnloadLocalBrainAsync(CancellationToken ct = default) => Task.FromResult(true);
    }
}
