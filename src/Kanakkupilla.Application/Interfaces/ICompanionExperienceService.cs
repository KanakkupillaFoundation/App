using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

public enum CompanionDeviceKind
{
    WatchOs = 0,
    WearOs = 1,
}

public enum SpatialHostKind
{
    VisionOs = 0,
    AndroidXrHeadset = 1,
    AndroidXrWiredGlasses = 2,
    LightweightEyewear = 3,
}

public enum CompanionConnectionState
{
    Connected = 0,
    PhoneAbsentCached = 1,
    Offline = 2,
    Stale = 3,
    Locked = 4,
    AuthExpired = 5,
    Unavailable = 6,
}

public sealed record WristDueItemDto(
    Guid AlertId,
    string Title,
    string DetailText,
    DateOnly? DueDate,
    bool IsUrgent);

public sealed record WristGlanceSnapshotDto(
    CompanionDeviceKind DeviceKind,
    CompanionConnectionState ConnectionState,
    bool IsStandaloneCapable,
    bool IsLocked,
    bool AreAmountsRevealed,
    string HeadlineStatus,
    string NetFlowDisplay,
    string CommittedObligationsDisplay,
    int ActiveAlertCount,
    IReadOnlyList<WristDueItemDto> DueItems,
    string ActionPrompt,
    string ContinuityEnvelopeJson,
    DateTimeOffset CapturedAtUtc,
    int StaleAfterMinutes = 30);

public sealed record WristQuickCaptureHandoffDto(
    string HandoffId,
    CompanionDeviceKind SourceDevice,
    decimal Amount,
    Currency Currency,
    TransactionType TransactionType,
    string CategoryKey,
    string Note,
    DateOnly TransactionDate,
    bool RequiresPhoneReviewConfirmation,
    DateTimeOffset CreatedAtUtc);

public sealed record WristQuickCaptureValidationResultDto(
    bool IsValid,
    WristQuickCaptureHandoffDto? Draft,
    string? ErrorCode,
    string StatusMessage);

public sealed record SpatialCategoryBreakdownDto(
    string CategoryName,
    string AmountDisplay);

public sealed record LightweightEyewearBriefDto(
    string HeadlineText,
    string DueSummaryText,
    bool AmountsMasked);

public sealed record SpatialReportsWorkspaceDto(
    SpatialHostKind HostKind,
    CompanionConnectionState ConnectionState,
    bool SupportsMultiWindow,
    bool SupportsDepthGlass,
    bool IsLightweightEyewearSeparated,
    string PeriodLabel,
    string IncomeDisplay,
    string ExpenseDisplay,
    string NetDisplay,
    string CompletenessStatus,
    IReadOnlyList<SpatialCategoryBreakdownDto> Categories,
    string ContinuityEnvelopeJson,
    DateTimeOffset CapturedAtUtc,
    LightweightEyewearBriefDto? EyewearBrief = null);

/// <summary>
/// Portable companion and spatial projection contract for watchOS, Wear OS, visionOS,
/// and Android XR targets. Keeps phone/desktop companion dependencies honest, masks
/// sensitive amounts by default until explicitly unlocked and revealed, and creates
/// non-mutating quick-capture drafts that still require user confirmation in the App.
/// </summary>
public interface ICompanionExperienceService
{
    Task<WristGlanceSnapshotDto> GetWristGlanceAsync(
        CompanionDeviceKind deviceKind,
        CompanionConnectionState connectionState,
        bool isUnlocked,
        bool revealAmounts,
        DateTimeOffset? lastSyncUtc = null,
        CancellationToken ct = default);

    WristQuickCaptureValidationResultDto CreateWristQuickCaptureDraft(
        CompanionDeviceKind sourceDevice,
        decimal amount,
        Currency currency,
        TransactionType transactionType,
        string categoryKey,
        string? note = null,
        DateOnly? transactionDate = null);

    Task<SpatialReportsWorkspaceDto> GetSpatialReportsWorkspaceAsync(
        SpatialHostKind hostKind,
        CompanionConnectionState connectionState,
        bool isUnlocked,
        bool revealAmounts,
        int? year = null,
        int? month = null,
        CancellationToken ct = default);
}
