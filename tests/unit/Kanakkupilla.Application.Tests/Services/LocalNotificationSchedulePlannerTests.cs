using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class LocalNotificationSchedulePlannerTests
{
    private static readonly TimeZoneInfo India = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");

    [Fact]
    public void OwnedIdentifiers_IncludePlannedAlertsAndAgendaWithoutRemovingOtherRequests()
    {
        var alertId = Guid.Parse("2cf50af0-350b-416d-bbae-6d105131d986");
        var agendaId = Guid.Parse("50e34514-6d83-4176-a465-90708d714fb7");
        var planned = LocalNotificationSchedulePlanner.Plan(
            [Alert(alertId, AlertType.EmiDue, new DateOnly(2026, 7, 25))],
            [AgendaItem(agendaId, AgendaItemKind.GoalReview, new DateOnly(2026, 7, 26))],
            new DateTimeOffset(2026, 7, 20, 0, 0, 0, TimeSpan.Zero),
            India);

        var alertIdentifier = $"kanakkupilla.alert.{alertId:N}";
        var agendaIdentifier = $"kanakkupilla.agenda.{(int)AgendaItemKind.GoalReview}.{agendaId:N}.20260726";
        Assert.Equal(new[] { alertIdentifier, agendaIdentifier }, planned.Select(request => request.Identifier));
        string[] pending = [alertIdentifier, agendaIdentifier, "another.app.reminder", "kanakkupilla.other.reminder"];

        Assert.Equal(new[] { alertIdentifier, agendaIdentifier }, pending.Where(LocalNotificationIdentifiers.IsOwned));
        Assert.Equal(new[] { "another.app.reminder", "kanakkupilla.other.reminder" },
            pending.Where(identifier => !LocalNotificationIdentifiers.IsOwned(identifier)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("kanakkupilla.alert")]
    [InlineData("kanakkupilla.agenda")]
    [InlineData("kanakkupilla.alert-other.123")]
    [InlineData("kanakkupilla.agenda-other.123")]
    [InlineData("Kanakkupilla.alert.123")]
    [InlineData("KANAKKUPILLA.agenda.123")]
    [InlineData("other.kanakkupilla.alert.123")]
    [InlineData(" kanakkupilla.agenda.123")]
    public void OwnedIdentifiers_RejectMissingAdjacentAndCaseChangedNamespaces(string? identifier)
        => Assert.False(LocalNotificationIdentifiers.IsOwned(identifier));

    [Fact]
    public void Plan_UsesStableIdentifiersPrivateContentAndRelevantRoute()
    {
        var alertId = Guid.Parse("2cf50af0-350b-416d-bbae-6d105131d986");
        var entityId = Guid.Parse("50e34514-6d83-4176-a465-90708d714fb7");
        var alert = Alert(alertId, AlertType.EmiDue, new DateOnly(2026, 7, 25), entityId);

        var result = LocalNotificationSchedulePlanner.Plan(
            [alert],
            new DateTimeOffset(2026, 7, 20, 0, 0, 0, TimeSpan.Zero),
            India);

        var request = Assert.Single(result);
        Assert.Equal("kanakkupilla.alert.2cf50af0350b416dbbae6d105131d986", request.Identifier);
        Assert.Equal(new DateTime(2026, 7, 24, 9, 0, 0, DateTimeKind.Unspecified), request.LocalDeliveryTime);
        Assert.Equal(new DateTimeOffset(2026, 7, 24, 3, 30, 0, TimeSpan.Zero), request.DeliverAt);
        Assert.Equal(LocalNotificationSchedulePlanner.PrivateTitle, request.Title);
        Assert.Equal(LocalNotificationSchedulePlanner.PrivateBody, request.Body);
        Assert.DoesNotContain("loan", request.Title + request.Body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("plans/emi/50e345146d834176a46590708d714fb7", request.Route);
    }

    [Fact]
    public void Plan_SkipsMissedAndUndatedAlertsAndDeduplicatesIds()
    {
        var duplicateId = Guid.NewGuid();
        var alerts = new[]
        {
            Alert(duplicateId, AlertType.SubscriptionDue, new DateOnly(2026, 7, 25), Guid.NewGuid()),
            Alert(duplicateId, AlertType.SubscriptionDue, new DateOnly(2026, 7, 25), Guid.NewGuid()),
            Alert(Guid.NewGuid(), AlertType.GoalRisk, new DateOnly(2026, 7, 19), Guid.NewGuid()),
            Alert(Guid.NewGuid(), AlertType.SetupIncomplete, null),
        };

        var result = LocalNotificationSchedulePlanner.Plan(
            alerts,
            new DateTimeOffset(2026, 7, 20, 0, 0, 0, TimeSpan.Zero),
            India);

        Assert.Single(result);
        Assert.Equal(duplicateId, result[0].AlertId);
    }

    [Fact]
    public void Plan_IsOrderedAndBoundedForApplePendingRequestLimit()
    {
        var alerts = Enumerable.Range(0, 75)
            .Select(index => Alert(
                Guid.Parse($"00000000-0000-0000-0000-{index + 1:000000000000}"),
                AlertType.BudgetRisk,
                new DateOnly(2026, 8, 1).AddDays(index),
                Guid.NewGuid()))
            .Reverse();

        var result = LocalNotificationSchedulePlanner.Plan(
            alerts,
            new DateTimeOffset(2026, 7, 20, 0, 0, 0, TimeSpan.Zero),
            India);

        Assert.Equal(LocalNotificationSchedulePlanner.MaximumPendingRequests, result.Count);
        Assert.True(result.Zip(result.Skip(1)).All(pair => pair.First.DeliverAt <= pair.Second.DeliverAt));
    }

    [Fact]
    public void Plan_RecomputesUtcInstantWhenDeviceTimeZoneChanges()
    {
        var alert = Alert(Guid.NewGuid(), AlertType.SubscriptionDue, new DateOnly(2026, 7, 25));
        var now = new DateTimeOffset(2026, 7, 20, 0, 0, 0, TimeSpan.Zero);
        var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

        var indiaRequest = Assert.Single(LocalNotificationSchedulePlanner.Plan([alert], now, India));
        var newYorkRequest = Assert.Single(LocalNotificationSchedulePlanner.Plan([alert], now, newYork));

        Assert.Equal(indiaRequest.LocalDeliveryTime, newYorkRequest.LocalDeliveryTime);
        Assert.Equal(new DateTimeOffset(2026, 7, 24, 3, 30, 0, TimeSpan.Zero), indiaRequest.DeliverAt);
        Assert.Equal(new DateTimeOffset(2026, 7, 24, 13, 0, 0, TimeSpan.Zero), newYorkRequest.DeliverAt);
    }

    [Fact]
    public void Plan_UsesApplicableDstOffsetAndPreservesLeapDayReminderDate()
    {
        var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var beforeDst = Alert(Guid.NewGuid(), AlertType.EmiDue, new DateOnly(2026, 3, 8));
        var afterDst = Alert(Guid.NewGuid(), AlertType.EmiDue, new DateOnly(2026, 3, 9));
        var leapDay = Alert(Guid.NewGuid(), AlertType.EmiDue, new DateOnly(2028, 3, 1));

        var requests = LocalNotificationSchedulePlanner.Plan(
            [beforeDst, afterDst, leapDay],
            new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero),
            newYork);

        Assert.Contains(requests, request =>
            request.LocalDeliveryTime == new DateTime(2026, 3, 7, 9, 0, 0, DateTimeKind.Unspecified) &&
            request.DeliverAt == new DateTimeOffset(2026, 3, 7, 14, 0, 0, TimeSpan.Zero));
        Assert.Contains(requests, request =>
            request.LocalDeliveryTime == new DateTime(2026, 3, 8, 9, 0, 0, DateTimeKind.Unspecified) &&
            request.DeliverAt == new DateTimeOffset(2026, 3, 8, 13, 0, 0, TimeSpan.Zero));
        Assert.Contains(requests, request =>
            request.LocalDeliveryTime == new DateTime(2028, 2, 29, 9, 0, 0, DateTimeKind.Unspecified));
    }

    [Fact]
    public void Plan_AddsPrivateAgendaRemindersWithoutDuplicatingCoveredAlerts()
    {
        var dueDate = new DateOnly(2026, 7, 25);
        var coveredId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var alert = Alert(Guid.NewGuid(), AlertType.EmiDue, dueDate, coveredId);
        var duplicateAgendaItem = AgendaItem(coveredId, AgendaItemKind.LoanEmi, dueDate);
        var goalAgendaItem = AgendaItem(goalId, AgendaItemKind.GoalReview, dueDate);

        var result = LocalNotificationSchedulePlanner.Plan(
            [alert],
            [duplicateAgendaItem, goalAgendaItem],
            new DateTimeOffset(2026, 7, 20, 0, 0, 0, TimeSpan.Zero),
            India);

        Assert.Equal(2, result.Count);
        Assert.Single(result, request => request.RelatedEntityId == coveredId);
        var goal = Assert.Single(result, request => request.RelatedEntityId == goalId);
        Assert.Equal($"goals/{goalId:N}", goal.Route);
        Assert.Equal($"kanakkupilla.agenda.{(int)AgendaItemKind.GoalReview}.{goalId:N}.20260725", goal.Identifier);
        Assert.All(result, request => Assert.True(LocalNotificationIdentifiers.IsOwned(request.Identifier)));
        Assert.All(result, request =>
        {
            Assert.Equal(LocalNotificationSchedulePlanner.PrivateTitle, request.Title);
            Assert.Equal(LocalNotificationSchedulePlanner.PrivateBody, request.Body);
            Assert.DoesNotContain("Sensitive", request.Title + request.Body, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(AlertType.LowBalance)]
    [InlineData(AlertType.HighBalance)]
    public void Plan_UsesOnePrivateDirectRouteForFreshAccountThresholdBreach(AlertType alertType)
    {
        var accountId = Guid.NewGuid();
        var alertId = Guid.NewGuid();
        var createdAtUtc = new DateTime(2026, 8, 3, 6, 0, 0, DateTimeKind.Utc);
        var alert = new FinancialAlertDto(
            alertId,
            alertType,
            AlertSeverity.Warning,
            "Sensitive account name",
            "Sensitive balance",
            null,
            false,
            accountId,
            createdAtUtc);

        var request = Assert.Single(LocalNotificationSchedulePlanner.Plan(
            [alert],
            new DateTimeOffset(2026, 8, 3, 6, 0, 30, TimeSpan.Zero),
            India));

        Assert.Equal(new DateTimeOffset(2026, 8, 3, 6, 1, 0, TimeSpan.Zero), request.DeliverAt);
        Assert.Equal(new DateTime(2026, 8, 3, 11, 31, 0, DateTimeKind.Unspecified), request.LocalDeliveryTime);
        Assert.Equal($"accounts/{accountId:N}", request.Route);
        Assert.Equal($"kanakkupilla.alert.{alertId:N}", request.Identifier);
        Assert.True(LocalNotificationIdentifiers.IsOwned(request.Identifier));
        Assert.Equal(LocalNotificationSchedulePlanner.PrivateTitle, request.Title);
        Assert.Equal(LocalNotificationSchedulePlanner.PrivateBody, request.Body);
        Assert.DoesNotContain("Sensitive", request.Title + request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Coordinator_DoesNotPromptOutsideExplicitEnableFlow()
    {
        var platform = new RecordingNotificationService(LocalNotificationAuthorizationStatus.NotDetermined);
        var coordinator = CreateCoordinator(platform);

        var result = await coordinator.RefreshAsync();

        Assert.Equal(LocalNotificationAuthorizationStatus.NotDetermined, result.AuthorizationStatus);
        Assert.False(result.IsEnabled);
        Assert.Equal(0, result.ScheduledCount);
        Assert.Equal(0, platform.AuthorizationRequests);
        Assert.Empty(platform.Scheduled);
    }

    [Fact]
    public async Task Coordinator_EnableRequestsInContextAndReconcilesAuthorizedAlerts()
    {
        var platform = new RecordingNotificationService(
            LocalNotificationAuthorizationStatus.NotDetermined,
            LocalNotificationAuthorizationStatus.Authorized);
        var coordinator = CreateCoordinator(platform);

        var result = await coordinator.EnableAsync();

        Assert.Equal(LocalNotificationAuthorizationStatus.Authorized, result.AuthorizationStatus);
        Assert.True(result.IsEnabled);
        Assert.Equal(1, result.ScheduledCount);
        Assert.Equal(1, platform.AuthorizationRequests);
        Assert.Single(platform.Scheduled);
    }

    [Fact]
    public async Task Coordinator_EnableRetriesAPlatformReportedRetryableDenial()
    {
        var platform = new RecordingNotificationService(
            LocalNotificationAuthorizationStatus.Denied,
            LocalNotificationAuthorizationStatus.Authorized);
        var coordinator = CreateCoordinator(platform);

        var result = await coordinator.EnableAsync();

        Assert.Equal(LocalNotificationAuthorizationStatus.Authorized, result.AuthorizationStatus);
        Assert.True(result.IsEnabled);
        Assert.Equal(1, platform.AuthorizationRequests);
    }

    [Fact]
    public async Task Coordinator_EnableDoesNotRepromptWhenSystemSettingsAreRequired()
    {
        var platform = new RecordingNotificationService(
            LocalNotificationAuthorizationStatus.SettingsRequired,
            LocalNotificationAuthorizationStatus.Authorized);
        var coordinator = CreateCoordinator(platform);

        var result = await coordinator.EnableAsync();

        Assert.Equal(LocalNotificationAuthorizationStatus.SettingsRequired, result.AuthorizationStatus);
        Assert.False(result.IsEnabled);
        Assert.Equal(0, platform.AuthorizationRequests);
        Assert.Empty(platform.Scheduled);
    }

    [Fact]
    public async Task Coordinator_EnableIncludesUpcomingAgendaAndDeduplicatesMonthQueries()
    {
        var platform = new RecordingNotificationService(LocalNotificationAuthorizationStatus.Authorized);
        var agenda = new StubAgendaService([
            AgendaItem(Guid.NewGuid(), AgendaItemKind.Income, new DateOnly(2026, 7, 25)),
        ]);
        var coordinator = new LocalNotificationCoordinator(
            new StubAlertService([]),
            new StubSetupService(),
            platform,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 7, 20, 0, 0, 0, TimeSpan.Zero),
                India),
            agenda);

        var result = await coordinator.EnableAsync();

        Assert.Equal(2, agenda.RequestCount);
        Assert.Equal(1, result.ScheduledCount);
        Assert.Single(platform.Scheduled);
    }

    private static LocalNotificationCoordinator CreateCoordinator(RecordingNotificationService platform)
        => new(
            new StubAlertService([
                Alert(Guid.NewGuid(), AlertType.SubscriptionDue, new DateOnly(2026, 7, 25), Guid.NewGuid()),
            ]),
            new StubSetupService(),
            platform,
            new FixedTimeProvider(
                new DateTimeOffset(2026, 7, 20, 0, 0, 0, TimeSpan.Zero),
                India));

    private static FinancialAlertDto Alert(
        Guid id,
        AlertType type,
        DateOnly? dueDate,
        Guid? relatedEntityId = null)
        => new(
            id,
            type,
            AlertSeverity.Warning,
            "Sensitive account name",
            "Sensitive amount 12345",
            dueDate,
            false,
            relatedEntityId);

    private static UnifiedAgendaItemDto AgendaItem(
        Guid sourceId,
        AgendaItemKind kind,
        DateOnly date)
        => new(
            $"{kind}:{sourceId:N}:{date:yyyyMMdd}",
            kind,
            sourceId,
            "Sensitive local name",
            date,
            12_345m,
            Currency.INR,
            AgendaAmountDirection.Outflow,
            false,
            AgendaAction.None,
            false,
            "Sensitive local context");

    private sealed class StubAlertService(IReadOnlyList<FinancialAlertDto> alerts)
        : IPhaseOneAlertService
    {
        public Task<IReadOnlyList<FinancialAlertDto>> GetActiveAlertsAsync(
            CancellationToken ct = default)
            => Task.FromResult(alerts);

        public Task DismissAlertAsync(Guid id, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class StubSetupService : IPhaseOneSetupService
    {
        private bool _enabled;

        public Task<QuickStartProgressDto> GetQuickStartProgressAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveQuickStartCurrencyAsync(Currency currency, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveQuickStartMethodAsync(QuickStartMethod method, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveQuickStartLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default) => throw new NotSupportedException();
        public Task CompleteQuickStartAsync(CancellationToken ct = default) => throw new NotSupportedException();

        public Task<bool> GetLocalNotificationsEnabledAsync(CancellationToken ct = default)
            => Task.FromResult(_enabled);

        public Task SetLocalNotificationsEnabledAsync(bool enabled, CancellationToken ct = default)
        {
            _enabled = enabled;
            return Task.CompletedTask;
        }

        public Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SetupProgressDto> GetProgressAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveProfileAsync(LocalProfileSetupDto profile, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupAccountAsync(AccountSetupDto account, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupGoalAsync(GoalSetupDto goal, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SkipSetupStepAsync(SetupStep step, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddAccountAsync(AccountSetupDto account, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddGoalAsync(GoalSetupDto goal, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> GetPreferredLanguageAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetPreferredLanguageAsync(string language, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ThemePreference> GetThemePreferenceAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetThemePreferenceAsync(ThemePreference preference, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AppStartupPreferencesDto> GetStartupPreferencesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SecuritySettingsDto> GetSecuritySettingsAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetPinLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PinVerificationResultDto> VerifyPinAsync(string pin, CancellationToken ct = default) => throw new NotSupportedException();
        public Task MarkSetupCompleteAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class RecordingNotificationService : ILocalNotificationService
    {
        private LocalNotificationAuthorizationStatus _status;
        private readonly LocalNotificationAuthorizationStatus _requestedStatus;

        public RecordingNotificationService(
            LocalNotificationAuthorizationStatus status,
            LocalNotificationAuthorizationStatus? requestedStatus = null)
        {
            _status = status;
            _requestedStatus = requestedStatus ?? status;
        }

        public bool IsSupported => true;
        public LocalNotificationActivation? PendingActivation => null;
        public int AuthorizationRequests { get; private set; }
        public IReadOnlyCollection<LocalNotificationRequest> Scheduled { get; private set; } = [];

        public event Action<LocalNotificationActivation>? Activated
        {
            add { }
            remove { }
        }

        public Task<LocalNotificationAuthorizationStatus> GetAuthorizationStatusAsync(
            CancellationToken ct = default)
            => Task.FromResult(_status);

        public Task<LocalNotificationAuthorizationStatus> RequestAuthorizationAsync(
            CancellationToken ct = default)
        {
            AuthorizationRequests++;
            _status = _requestedStatus;
            return Task.FromResult(_status);
        }

        public Task ReplaceScheduledAsync(
            IReadOnlyCollection<LocalNotificationRequest> requests,
            CancellationToken ct = default)
        {
            Scheduled = requests.ToArray();
            return Task.CompletedTask;
        }

        public void ClearPendingActivation()
        {
        }
    }

    private sealed class StubAgendaService(IReadOnlyList<UnifiedAgendaItemDto> items)
        : IUnifiedAgendaService
    {
        public int RequestCount { get; private set; }

        public Task<UnifiedAgendaDto> GetAsync(
            DateOnly anchorDate,
            AgendaPeriod period,
            CancellationToken ct = default)
        {
            RequestCount++;
            var range = AgendaDateRangeCalculator.GetRange(anchorDate, period);
            return Task.FromResult(new UnifiedAgendaDto(
                new DateOnly(2026, 7, 20),
                period,
                range.StartDate,
                range.EndDate,
                items,
                0,
                false));
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now, TimeZoneInfo timeZone) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => timeZone;
    }
}
