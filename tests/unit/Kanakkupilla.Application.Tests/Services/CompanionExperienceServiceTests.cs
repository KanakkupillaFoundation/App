using System.Text.Json;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class CompanionExperienceServiceTests
{
    [Fact]
    public async Task WristGlance_MasksSensitiveAmountsByDefault_EvenWhenUnlocked()
    {
        var service = CreateService();

        var snapshot = await service.GetWristGlanceAsync(
            CompanionDeviceKind.WatchOs,
            CompanionConnectionState.Connected,
            isUnlocked: true,
            revealAmounts: false);

        Assert.False(snapshot.IsStandaloneCapable);
        Assert.False(snapshot.IsLocked);
        Assert.False(snapshot.AreAmountsRevealed);
        Assert.Equal("••••", snapshot.NetFlowDisplay);
        Assert.Equal("••••", snapshot.CommittedObligationsDisplay);
        Assert.Equal(3, snapshot.DueItems.Count);
        Assert.Equal(4, snapshot.ActiveAlertCount);
        Assert.All(snapshot.DueItems, item => Assert.Contains("Reveal on wrist", item.DetailText, StringComparison.Ordinal));

        using var envelope = JsonDocument.Parse(snapshot.ContinuityEnvelopeJson);
        Assert.Equal("1", envelope.RootElement.GetProperty("schemaVersion").GetString());
        Assert.Equal("kanakkupilla", envelope.RootElement.GetProperty("appId").GetString());
        Assert.Equal("watch/watchos", envelope.RootElement.GetProperty("routeKey").GetString());
        Assert.Equal("Watch", envelope.RootElement.GetProperty("sourceFormFactor").GetString());
    }

    [Fact]
    public async Task WristGlance_RevealsAmountsOnlyWhenUnlockedAndExplicitlyRequested()
    {
        var service = CreateService();

        var revealed = await service.GetWristGlanceAsync(
            CompanionDeviceKind.WearOs,
            CompanionConnectionState.Connected,
            isUnlocked: true,
            revealAmounts: true);

        Assert.True(revealed.AreAmountsRevealed);
        Assert.Contains("₹", revealed.NetFlowDisplay, StringComparison.Ordinal);
        Assert.Contains("₹", revealed.CommittedObligationsDisplay, StringComparison.Ordinal);
        Assert.All(revealed.DueItems, item => Assert.DoesNotContain("Reveal on wrist", item.DetailText, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(CompanionConnectionState.Locked)]
    [InlineData(CompanionConnectionState.AuthExpired)]
    [InlineData(CompanionConnectionState.Unavailable)]
    public async Task WristGlance_FailsClosedOnLockedOrExpiredStates(CompanionConnectionState state)
    {
        var service = CreateService();

        var snapshot = await service.GetWristGlanceAsync(
            CompanionDeviceKind.WatchOs,
            state,
            isUnlocked: true,
            revealAmounts: true);

        Assert.True(snapshot.IsLocked);
        Assert.False(snapshot.AreAmountsRevealed);
        Assert.Equal("••••", snapshot.NetFlowDisplay);
        Assert.Empty(snapshot.DueItems);
        Assert.Equal(0, snapshot.ActiveAlertCount);
    }

    [Fact]
    public async Task WristGlance_MarksOlderThanThirtyMinutesSyncAsStale()
    {
        var service = CreateService();
        var oldSync = new DateTimeOffset(2026, 8, 2, 8, 0, 0, TimeSpan.Zero);

        var snapshot = await service.GetWristGlanceAsync(
            CompanionDeviceKind.WearOs,
            CompanionConnectionState.Connected,
            isUnlocked: true,
            revealAmounts: true,
            lastSyncUtc: oldSync);

        Assert.Equal(CompanionConnectionState.Stale, snapshot.ConnectionState);
        Assert.Contains("30 minutes", snapshot.HeadlineStatus, StringComparison.Ordinal);
    }

    [Fact]
    public void QuickCaptureDraft_ValidatesInputsAndAlwaysRequiresPhoneReviewConfirmation()
    {
        var service = CreateService();

        var invalidAmount = service.CreateWristQuickCaptureDraft(
            CompanionDeviceKind.WatchOs,
            amount: 0m,
            Currency.INR,
            TransactionType.Expense,
            categoryKey: "groceries");
        Assert.False(invalidAmount.IsValid);
        Assert.Null(invalidAmount.Draft);
        Assert.Equal("invalid_amount", invalidAmount.ErrorCode);

        var valid = service.CreateWristQuickCaptureDraft(
            CompanionDeviceKind.WearOs,
            amount: 245.55m,
            Currency.INR,
            TransactionType.Expense,
            categoryKey: "groceries",
            note: "  Milk & bread  ");
        Assert.True(valid.IsValid);
        Assert.NotNull(valid.Draft);
        Assert.True(valid.Draft!.RequiresPhoneReviewConfirmation);
        Assert.Equal("groceries", valid.Draft.CategoryKey);
        Assert.Equal("Milk & bread", valid.Draft.Note);
    }

    [Fact]
    public async Task SpatialReportsWorkspace_SeparatesHeadsetMultiWindowFromLightweightEyewear()
    {
        var service = CreateService();

        var visionWorkspace = await service.GetSpatialReportsWorkspaceAsync(
            SpatialHostKind.VisionOs,
            CompanionConnectionState.Connected,
            isUnlocked: true,
            revealAmounts: true,
            year: 2026,
            month: 8);

        Assert.True(visionWorkspace.SupportsMultiWindow);
        Assert.True(visionWorkspace.SupportsDepthGlass);
        Assert.False(visionWorkspace.IsLightweightEyewearSeparated);
        Assert.NotEmpty(visionWorkspace.Categories);
        Assert.Null(visionWorkspace.EyewearBrief);

        var eyewear = await service.GetSpatialReportsWorkspaceAsync(
            SpatialHostKind.LightweightEyewear,
            CompanionConnectionState.Connected,
            isUnlocked: true,
            revealAmounts: false,
            year: 2026,
            month: 8);

        Assert.False(eyewear.SupportsMultiWindow);
        Assert.False(eyewear.SupportsDepthGlass);
        Assert.True(eyewear.IsLightweightEyewearSeparated);
        Assert.Empty(eyewear.Categories);
        Assert.NotNull(eyewear.EyewearBrief);
        Assert.True(eyewear.EyewearBrief!.AmountsMasked);
    }

    private static CompanionExperienceService CreateService()
    {
        var alerts = new FinancialAlertDto[]
        {
            new(Guid.NewGuid(), AlertType.EmiDue, AlertSeverity.Critical, "Home EMI", "INR 25,000 due tomorrow", new(2026, 8, 3), false),
            new(Guid.NewGuid(), AlertType.SubscriptionDue, AlertSeverity.Warning, "Broadband", "INR 999 renewal", new(2026, 8, 5), false),
            new(Guid.NewGuid(), AlertType.BudgetRisk, AlertSeverity.Warning, "Dining", "85% used", new(2026, 8, 6), false),
            new(Guid.NewGuid(), AlertType.GoalRisk, AlertSeverity.Info, "Emergency Fund", "On track", new(2026, 8, 12), false),
        };
        var dashboardDto = new DashboardSummaryDto(
            Currency.INR,
            500_000m,
            90_000m,
            35_000m,
            55_000m,
            78,
            3,
            1,
            25_000m,
            1,
            999m,
            alerts,
            new(true, true, 1, 3, 1, 1, 1, 1));
        var planDto = new PlanSummaryDto(
            25_000m,
            999m,
            9_001m,
            1,
            1,
            1,
            [new(1, 55_000m)]);
        var reportDto = new MonthlyReportDto(
            2026,
            8,
            Currency.INR,
            90_000m,
            35_000m,
            55_000m,
            0.61d,
            [new CategorySummaryDto("groceries", "Groceries", 12_500m, Currency.INR, 0.35d, "#fff", "#eee")],
            14,
            IsComplete: true);

        return new CompanionExperienceService(
            ServiceTestDoubles.Proxy<IPhaseOneDashboardService>((m, _) =>
                m == nameof(IPhaseOneDashboardService.GetSummaryAsync) ? Task.FromResult(dashboardDto) : throw new NotSupportedException(m)),
            ServiceTestDoubles.Proxy<IPhaseOnePlanService>((m, _) =>
                m == nameof(IPhaseOnePlanService.GetPlanSummaryAsync) ? Task.FromResult(planDto) : throw new NotSupportedException(m)),
            ServiceTestDoubles.Proxy<IPhaseOneAlertService>((m, _) =>
                m == nameof(IPhaseOneAlertService.GetActiveAlertsAsync) ? Task.FromResult<IReadOnlyList<FinancialAlertDto>>(alerts) : throw new NotSupportedException(m)),
            ServiceTestDoubles.Proxy<IReportService>((m, _) =>
                m == nameof(IReportService.GetMonthlyReportAsync) ? Task.FromResult(reportDto) : throw new NotSupportedException(m)),
            new ServiceTestDoubles.Clock());
    }
}
