using System.Globalization;
using System.Text;
using System.Text.Json;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Produces privacy-bounded companion (watchOS, Wear OS) and spatial (visionOS, Android XR)
/// projections plus validated uncommitted quick-capture handoffs while preserving on-device custody.
/// </summary>
public sealed class CompanionExperienceService : ICompanionExperienceService
{
    private const string ContinuitySchemaVersion = "1";
    private const string KanakkupillaAppId = "kanakkupilla";
    private const string MaskedAmountPlaceholder = "••••";
    private const int DefaultStaleAfterMinutes = 30;
    private const int MaxWristDueItems = 3;
    private const int MaxCategoryLength = 64;
    private const int MaxNoteLength = 160;
    private const decimal MaxQuickCaptureAmount = 1_000_000_000m;

    private readonly IPhaseOneDashboardService _dashboardService;
    private readonly IPhaseOnePlanService _planService;
    private readonly IPhaseOneAlertService _alertService;
    private readonly IReportService _reportService;
    private readonly TimeProvider _timeProvider;

    public CompanionExperienceService(
        IPhaseOneDashboardService dashboardService,
        IPhaseOnePlanService planService,
        IPhaseOneAlertService alertService,
        IReportService reportService,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dashboardService);
        ArgumentNullException.ThrowIfNull(planService);
        ArgumentNullException.ThrowIfNull(alertService);
        ArgumentNullException.ThrowIfNull(reportService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dashboardService = dashboardService;
        _planService = planService;
        _alertService = alertService;
        _reportService = reportService;
        _timeProvider = timeProvider;
    }

    public async Task<WristGlanceSnapshotDto> GetWristGlanceAsync(
        CompanionDeviceKind deviceKind,
        CompanionConnectionState connectionState,
        bool isUnlocked,
        bool revealAmounts,
        DateTimeOffset? lastSyncUtc = null,
        CancellationToken ct = default)
    {
        if (!Enum.IsDefined(deviceKind))
            throw new ArgumentOutOfRangeException(nameof(deviceKind));
        if (!Enum.IsDefined(connectionState))
            throw new ArgumentOutOfRangeException(nameof(connectionState));

        var nowUtc = _timeProvider.GetUtcNow();
        var effectiveState = ResolveEffectiveConnectionState(connectionState, isUnlocked, lastSyncUtc, nowUtc);
        var routeKey = deviceKind == CompanionDeviceKind.WatchOs ? "watch/watchos" : "watch/wearos";

        if (effectiveState is CompanionConnectionState.Locked or CompanionConnectionState.AuthExpired or CompanionConnectionState.Unavailable)
        {
            var statusMessage = effectiveState switch
            {
                CompanionConnectionState.Locked => "Unlock Kanakkupilla on companion phone to reveal balances.",
                CompanionConnectionState.AuthExpired => "Companion authorization expired. Re-authenticate on companion phone.",
                _ => "Companion connection is unavailable.",
            };

            return new WristGlanceSnapshotDto(
                DeviceKind: deviceKind,
                ConnectionState: effectiveState,
                IsStandaloneCapable: false,
                IsLocked: true,
                AreAmountsRevealed: false,
                HeadlineStatus: statusMessage,
                NetFlowDisplay: MaskedAmountPlaceholder,
                CommittedObligationsDisplay: MaskedAmountPlaceholder,
                ActiveAlertCount: 0,
                DueItems: [],
                ActionPrompt: "Continue on phone",
                ContinuityEnvelopeJson: SerializeContinuityEnvelope(routeKey, "Watch", nowUtc, selectionId: null, cursorAnchor: effectiveState.ToString()),
                CapturedAtUtc: nowUtc,
                StaleAfterMinutes: DefaultStaleAfterMinutes);
        }

        var dashboard = await _dashboardService.GetSummaryAsync(ct);
        var plan = await _planService.GetPlanSummaryAsync(ct);
        var alerts = await _alertService.GetActiveAlertsAsync(ct);

        var canReveal = isUnlocked && revealAmounts && effectiveState != CompanionConnectionState.AuthExpired;
        var netFlowDisplay = canReveal
            ? CurrencyFormatter.Format(dashboard.MonthlyCashFlow, dashboard.Currency)
            : MaskedAmountPlaceholder;
        var committedTotal = plan.MonthlyEmiTotal + plan.MonthlySubscriptionTotal + plan.MonthlyRecurringExpenseTotal;
        var obligationsDisplay = canReveal
            ? (plan.IsCurrencyComplete
                ? CurrencyFormatter.Format(committedTotal, dashboard.Currency)
                : "Unavailable (missing FX)")
            : MaskedAmountPlaceholder;

        var unreadAlerts = alerts
            .Where(alert => !alert.IsRead)
            .OrderByDescending(alert => alert.Severity)
            .ThenBy(alert => alert.DueDate ?? DateOnly.MaxValue)
            .ToArray();

        var dueItems = unreadAlerts
            .Take(MaxWristDueItems)
            .Select(alert => new WristDueItemDto(
                alert.Id,
                alert.Title,
                canReveal ? alert.Message : "Protected reminder — tap Reveal on wrist.",
                alert.DueDate,
                alert.Severity >= AlertSeverity.Warning))
            .ToArray();

        var headline = effectiveState switch
        {
            CompanionConnectionState.PhoneAbsentCached => "Phone unreachable · showing cached wrist snapshot.",
            CompanionConnectionState.Offline => "Offline · manual phone sync required for updates.",
            CompanionConnectionState.Stale => "Cached wrist snapshot is older than 30 minutes.",
            _ => canReveal ? "Synced with phone · Private amounts revealed." : "Synced with phone · Private amounts masked.",
        };

        var prompt = effectiveState is CompanionConnectionState.PhoneAbsentCached or CompanionConnectionState.Offline or CompanionConnectionState.Stale
            ? "Continue on phone when nearby"
            : (canReveal ? "Hide amounts" : "Tap to reveal");

        return new WristGlanceSnapshotDto(
            DeviceKind: deviceKind,
            ConnectionState: effectiveState,
            IsStandaloneCapable: false,
            IsLocked: false,
            AreAmountsRevealed: canReveal,
            HeadlineStatus: headline,
            NetFlowDisplay: netFlowDisplay,
            CommittedObligationsDisplay: obligationsDisplay,
            ActiveAlertCount: unreadAlerts.Length,
            DueItems: dueItems,
            ActionPrompt: prompt,
            ContinuityEnvelopeJson: SerializeContinuityEnvelope(
                routeKey,
                "Watch",
                nowUtc,
                selectionId: dueItems.FirstOrDefault()?.AlertId.ToString("N"),
                cursorAnchor: effectiveState.ToString()),
            CapturedAtUtc: nowUtc,
            StaleAfterMinutes: DefaultStaleAfterMinutes);
    }

    public WristQuickCaptureValidationResultDto CreateWristQuickCaptureDraft(
        CompanionDeviceKind sourceDevice,
        decimal amount,
        Currency currency,
        TransactionType transactionType,
        string categoryKey,
        string? note = null,
        DateOnly? transactionDate = null)
    {
        if (!Enum.IsDefined(sourceDevice))
            throw new ArgumentOutOfRangeException(nameof(sourceDevice));
        if (!Enum.IsDefined(currency))
            throw new ArgumentOutOfRangeException(nameof(currency));
        if (!Enum.IsDefined(transactionType))
            throw new ArgumentOutOfRangeException(nameof(transactionType));

        if (amount <= 0m || amount > MaxQuickCaptureAmount)
        {
            return new WristQuickCaptureValidationResultDto(
                IsValid: false,
                Draft: null,
                ErrorCode: "invalid_amount",
                StatusMessage: "Enter a positive quick-capture amount within supported wrist limits.");
        }

        var normalizedCategory = categoryKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedCategory) || normalizedCategory.Length > MaxCategoryLength)
        {
            return new WristQuickCaptureValidationResultDto(
                IsValid: false,
                Draft: null,
                ErrorCode: "invalid_category",
                StatusMessage: "Select a valid category before handing off the quick-capture draft.");
        }

        var normalizedNote = note?.Trim() ?? string.Empty;
        if (normalizedNote.Length > MaxNoteLength)
            normalizedNote = normalizedNote[..MaxNoteLength];

        var nowUtc = _timeProvider.GetUtcNow();
        var effectiveDate = transactionDate ?? DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var draft = new WristQuickCaptureHandoffDto(
            HandoffId: Guid.NewGuid().ToString("N"),
            SourceDevice: sourceDevice,
            Amount: decimal.Round(amount, 2, MidpointRounding.AwayFromZero),
            Currency: currency,
            TransactionType: transactionType,
            CategoryKey: normalizedCategory,
            Note: normalizedNote,
            TransactionDate: effectiveDate,
            RequiresPhoneReviewConfirmation: true,
            CreatedAtUtc: nowUtc);

        return new WristQuickCaptureValidationResultDto(
            IsValid: true,
            Draft: draft,
            ErrorCode: null,
            StatusMessage: "Uncommitted draft prepared. Open on phone to review and save.");
    }

    public async Task<SpatialReportsWorkspaceDto> GetSpatialReportsWorkspaceAsync(
        SpatialHostKind hostKind,
        CompanionConnectionState connectionState,
        bool isUnlocked,
        bool revealAmounts,
        int? year = null,
        int? month = null,
        CancellationToken ct = default)
    {
        if (!Enum.IsDefined(hostKind))
            throw new ArgumentOutOfRangeException(nameof(hostKind));
        if (!Enum.IsDefined(connectionState))
            throw new ArgumentOutOfRangeException(nameof(connectionState));

        var nowUtc = _timeProvider.GetUtcNow();
        var localNow = _timeProvider.GetLocalNow().DateTime;
        var targetYear = year is >= 2000 and <= 2100 ? year.Value : localNow.Year;
        var targetMonth = month is >= 1 and <= 12 ? month.Value : localNow.Month;

        var effectiveState = ResolveEffectiveConnectionState(connectionState, isUnlocked, lastSyncUtc: null, nowUtc);
        var isLightweightEyewear = hostKind == SpatialHostKind.LightweightEyewear;
        var routeKey = hostKind == SpatialHostKind.VisionOs ? "spatial/visionos" : "spatial/android-xr";
        var formFactorName = isLightweightEyewear ? "Watch" : "SpatialWindow";
        var periodLabel = new DateOnly(targetYear, targetMonth, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture);

        if (effectiveState is CompanionConnectionState.Locked or CompanionConnectionState.AuthExpired or CompanionConnectionState.Unavailable)
        {
            var brief = isLightweightEyewear
                ? new LightweightEyewearBriefDto("Locked", "Unlock companion device before viewing totals.", AmountsMasked: true)
                : null;

            return new SpatialReportsWorkspaceDto(
                HostKind: hostKind,
                ConnectionState: effectiveState,
                SupportsMultiWindow: !isLightweightEyewear,
                SupportsDepthGlass: !isLightweightEyewear,
                IsLightweightEyewearSeparated: isLightweightEyewear,
                PeriodLabel: periodLabel,
                IncomeDisplay: MaskedAmountPlaceholder,
                ExpenseDisplay: MaskedAmountPlaceholder,
                NetDisplay: MaskedAmountPlaceholder,
                CompletenessStatus: effectiveState == CompanionConnectionState.Locked
                    ? "Session locked. Authenticate to view Reports workspace."
                    : "Workspace connection unavailable.",
                Categories: [],
                ContinuityEnvelopeJson: SerializeContinuityEnvelope(routeKey, formFactorName, nowUtc, $"{targetYear:D4}-{targetMonth:D2}", effectiveState.ToString()),
                CapturedAtUtc: nowUtc,
                EyewearBrief: brief);
        }

        var report = await _reportService.GetMonthlyReportAsync(targetYear, targetMonth, ct);
        var alerts = await _alertService.GetActiveAlertsAsync(ct);
        var canReveal = isUnlocked && revealAmounts;

        if (isLightweightEyewear)
        {
            var unreadCount = alerts.Count(alert => !alert.IsRead);
            var eyewearBrief = new LightweightEyewearBriefDto(
                HeadlineText: canReveal ? $"Monthly net: {CurrencyFormatter.Format(report.NetAmount, report.Currency)}" : "Privacy shield active",
                DueSummaryText: unreadCount == 0 ? "No pending alerts" : $"{unreadCount} pending alert(s)",
                AmountsMasked: !canReveal);

            return new SpatialReportsWorkspaceDto(
                HostKind: hostKind,
                ConnectionState: effectiveState,
                SupportsMultiWindow: false,
                SupportsDepthGlass: false,
                IsLightweightEyewearSeparated: true,
                PeriodLabel: periodLabel,
                IncomeDisplay: MaskedAmountPlaceholder,
                ExpenseDisplay: MaskedAmountPlaceholder,
                NetDisplay: canReveal ? CurrencyFormatter.Format(report.NetAmount, report.Currency) : MaskedAmountPlaceholder,
                CompletenessStatus: "Lightweight display eyewear uses companion-projected summary cards separately from spatial panels.",
                Categories: [],
                ContinuityEnvelopeJson: SerializeContinuityEnvelope(routeKey, formFactorName, nowUtc, "eyewear-brief", periodLabel),
                CapturedAtUtc: nowUtc,
                EyewearBrief: eyewearBrief);
        }

        var incomeDisplay = canReveal ? CurrencyFormatter.Format(report.TotalIncome, report.Currency) : MaskedAmountPlaceholder;
        var expenseDisplay = canReveal ? CurrencyFormatter.Format(report.TotalExpense, report.Currency) : MaskedAmountPlaceholder;
        var netDisplay = canReveal ? CurrencyFormatter.Format(report.NetAmount, report.Currency) : MaskedAmountPlaceholder;
        var completeness = report.IsComplete
            ? $"{report.TransactionCount} recorded transaction{(report.TransactionCount == 1 ? string.Empty : "s")}."
            : $"Incomplete: {report.ExcludedTransactionCount} excluded (missing FX for {string.Join(", ", report.MissingExchangeRates ?? [])}).";
        var categories = report.SpendingByCategory
            .Take(8)
            .Select(category => new SpatialCategoryBreakdownDto(
                category.CategoryDisplayName,
                canReveal ? CurrencyFormatter.Format(category.TotalAmount, report.Currency) : MaskedAmountPlaceholder))
            .ToArray();

        return new SpatialReportsWorkspaceDto(
            HostKind: hostKind,
            ConnectionState: effectiveState,
            SupportsMultiWindow: true,
            SupportsDepthGlass: true,
            IsLightweightEyewearSeparated: false,
            PeriodLabel: periodLabel,
            IncomeDisplay: incomeDisplay,
            ExpenseDisplay: expenseDisplay,
            NetDisplay: netDisplay,
            CompletenessStatus: completeness,
            Categories: categories,
            ContinuityEnvelopeJson: SerializeContinuityEnvelope(routeKey, formFactorName, nowUtc, $"{targetYear:D4}-{targetMonth:D2}", "reports-workspace"),
            CapturedAtUtc: nowUtc);
    }

    private static CompanionConnectionState ResolveEffectiveConnectionState(
        CompanionConnectionState requested,
        bool isUnlocked,
        DateTimeOffset? lastSyncUtc,
        DateTimeOffset nowUtc)
    {
        if (requested is CompanionConnectionState.Locked or CompanionConnectionState.AuthExpired or CompanionConnectionState.Unavailable)
            return requested;
        if (!isUnlocked)
            return CompanionConnectionState.Locked;
        if (lastSyncUtc.HasValue && (nowUtc - lastSyncUtc.Value) > TimeSpan.FromMinutes(DefaultStaleAfterMinutes))
            return CompanionConnectionState.Stale;
        return requested;
    }

    private static string SerializeContinuityEnvelope(
        string routeKey,
        string formFactorName,
        DateTimeOffset capturedAtUtc,
        string? selectionId,
        string? cursorAnchor)
    {
        using var stream = new MemoryStream(256);
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("schemaVersion", ContinuitySchemaVersion);
            writer.WriteString("appId", KanakkupillaAppId);
            writer.WriteString("routeKey", routeKey);
            writer.WriteString("selectionId", selectionId);
            writer.WriteString("cursorAnchor", cursorAnchor);
            writer.WriteString("sourceFormFactor", formFactorName);
            writer.WriteString("capturedAtUtc", capturedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
