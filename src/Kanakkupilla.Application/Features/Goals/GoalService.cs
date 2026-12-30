using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

/// <summary>Manages goal definitions and reports auditable goal progress.</summary>
public sealed class GoalService : IGoalService
{
    private readonly IGoalRepository _goals;
    private readonly IGoalRevisionRepository _revisions;
    private readonly IRecurringContributionRepository _contributions;
    private readonly IFinancialAlertRepository _alerts;
    private readonly ICurrentUserProvider _currentUser;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public GoalService(
        IGoalRepository goals,
        IGoalRevisionRepository revisions,
        IRecurringContributionRepository contributions,
        IFinancialAlertRepository alerts,
        ICurrentUserProvider currentUser,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        _goals = goals;
        _revisions = revisions;
        _contributions = contributions;
        _alerts = alerts;
        _currentUser = currentUser;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<GoalProgressDto>> GetAllProgressAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (!userId.HasValue)
            return [];

        var goals = await _goals.GetVisibleByUserIdAsync(userId.Value, ct);
        var contributions = (await _contributions.GetByUserIdAsync(userId.Value, ct))
            .Where(item => item.GoalId.HasValue)
            .GroupBy(item => item.GoalId!.Value)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<RecurringContribution>)group.ToList());
        var revisionCounts = (await _revisions.GetByUserIdAsync(userId.Value, ct))
            .GroupBy(revision => revision.GoalId)
            .ToDictionary(group => group.Key, group => group.Count());
        var today = Today();

        return goals.Select(goal => MapToDto(
                goal,
                today,
                contributions.GetValueOrDefault(goal.Id) ?? [],
                revisionCounts.GetValueOrDefault(goal.Id)))
            .ToList();
    }

    public async Task<GoalProgressDto?> GetProgressByIdAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (!userId.HasValue)
            return null;

        var goal = await _goals.GetByIdAsync(id, ct);
        if (goal is null || goal.UserId != userId.Value)
            return null;

        var contributions = await _contributions.GetByGoalIdAsync(goal.Id, ct);
        var revisionCount = (await _revisions.GetByGoalIdAsync(goal.Id, ct)).Count;
        return MapToDto(goal, Today(), contributions, revisionCount);
    }

    public async Task<IReadOnlyList<GoalRevisionDto>> GetHistoryAsync(
        Guid id,
        CancellationToken ct = default)
    {
        await GetOwnedGoalAsync(id, ct);
        return (await _revisions.GetByGoalIdAsync(id, ct))
            .Select(revision => new GoalRevisionDto(
                revision.Id,
                revision.Sequence,
                revision.RevisionKind,
                revision.Name,
                revision.TargetAmount,
                revision.ManualSavedAmount,
                revision.Currency,
                revision.StartDate,
                revision.TargetDate,
                revision.IconKey,
                revision.IsArchived,
                revision.EffectiveFromDate,
                revision.RecordedAtUtc))
            .ToList();
    }

    public async Task<IReadOnlyList<GoalContributionDto>> GetContributionHistoryAsync(
        Guid id,
        CancellationToken ct = default)
    {
        await GetOwnedGoalAsync(id, ct);
        return (await _contributions.GetByGoalIdAsync(id, ct))
            .Select(contribution => new GoalContributionDto(
                contribution.Id,
                contribution.TransactionId,
                contribution.OccurrenceDate,
                contribution.Amount,
                contribution.Currency,
                contribution.GoalAmount!.Value,
                contribution.GoalCurrency!.Value,
                contribution.RecurringInvestmentId.HasValue ? "Investment" : "Saving",
                contribution.GoalName,
                contribution.SourceRateToInr,
                contribution.GoalRateToInr,
                contribution.CreatedAtUtc))
            .ToList();
    }

    public async Task<Guid> AddAsync(
        string name,
        decimal targetAmount,
        Currency currency = Currency.INR,
        DateOnly? targetDate = null,
        string? iconKey = null,
        decimal manualSavedAmount = 0m,
        CancellationToken ct = default)
    {
        GoalPolicy.ValidateAmounts(targetAmount, manualSavedAmount);
        if (!Enum.IsDefined(currency))
            throw new ArgumentOutOfRangeException(nameof(currency), "Choose a supported currency.");

        var startDate = Today();
        GoalPolicy.ValidateDateRange(startDate, targetDate);
        var userId = await GetRequiredUserIdAsync(ct);
        var recordedAt = _timeProvider.GetUtcNow().UtcDateTime;
        var goal = new Goal
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = GoalPolicy.NormalizeName(name),
            TargetAmount = targetAmount,
            SavedAmount = manualSavedAmount,
            ManualSavedAmount = manualSavedAmount,
            Currency = currency,
            StartDate = startDate,
            TargetDate = targetDate,
            IconKey = GoalPolicy.NormalizeIconKey(iconKey),
            IsCompleted = manualSavedAmount >= targetAmount,
            CreatedAtUtc = recordedAt,
        };

        await _unitOfWork.ExecuteAsync(async token =>
        {
            await _goals.AddAsync(goal, token);
            await _revisions.AddAsync(
                GoalPolicy.CreateRevision(goal, 1, GoalRevisionKind.Created, startDate, recordedAt),
                token);
        }, ct);
        return goal.Id;
    }

    public async Task UpdateAsync(
        Guid id,
        string name,
        decimal targetAmount,
        DateOnly? targetDate = null,
        string? iconKey = null,
        decimal manualSavedAmount = 0m,
        CancellationToken ct = default)
    {
        GoalPolicy.ValidateAmounts(targetAmount, manualSavedAmount);
        var goal = await GetOwnedGoalAsync(id, ct);
        if (goal.IsArchived)
            throw new InvalidOperationException("Archived goals cannot be edited.");
        GoalPolicy.ValidateDateRange(goal.StartDate, targetDate);

        var normalizedName = GoalPolicy.NormalizeName(name);
        var normalizedIconKey = GoalPolicy.NormalizeIconKey(iconKey);
        if (goal.Name != normalizedName ||
            goal.ManualSavedAmount != manualSavedAmount ||
            goal.IconKey != normalizedIconKey)
        {
            throw new InvalidOperationException(
                "Goal name, icon, and manual baseline are fixed after creation.");
        }

        if (goal.Name == normalizedName &&
            goal.TargetAmount == targetAmount &&
            goal.TargetDate == targetDate &&
            goal.IconKey == normalizedIconKey &&
            goal.ManualSavedAmount == manualSavedAmount)
        {
            return;
        }

        goal.TargetAmount = targetAmount;
        goal.TargetDate = targetDate;
        goal.IsCompleted = goal.SavedAmount >= goal.TargetAmount;

        var history = await _revisions.GetByGoalIdAsync(id, ct);
        var recordedAt = _timeProvider.GetUtcNow().UtcDateTime;
        var effectiveDate = Today();
        await _unitOfWork.ExecuteAsync(async token =>
        {
            await _goals.UpdateAsync(goal, token);
            await _revisions.AddAsync(
                GoalPolicy.CreateRevision(
                    goal,
                    history.Count + 1,
                    GoalRevisionKind.Updated,
                    effectiveDate,
                    recordedAt),
                token);
            await _alerts.DismissByRelatedEntityAsync(
                goal.UserId,
                AlertType.GoalRisk,
                goal.Id,
                token);
        }, ct);
    }

    public async Task ArchiveAsync(Guid id, CancellationToken ct = default)
    {
        var goal = await GetOwnedGoalAsync(id, ct);
        if (goal.IsArchived)
            return;

        var history = await _revisions.GetByGoalIdAsync(id, ct);
        var recordedAt = _timeProvider.GetUtcNow().UtcDateTime;
        var effectiveDate = Today();
        goal.IsArchived = true;
        await _unitOfWork.ExecuteAsync(async token =>
        {
            await _goals.UpdateAsync(goal, token);
            await _revisions.AddAsync(
                GoalPolicy.CreateRevision(
                    goal,
                    history.Count + 1,
                    GoalRevisionKind.Archived,
                    effectiveDate,
                    recordedAt),
                token);
            await _alerts.DismissByRelatedEntityAsync(
                goal.UserId,
                AlertType.GoalRisk,
                goal.Id,
                token);
        }, ct);
    }

    private async Task<Goal> GetOwnedGoalAsync(Guid id, CancellationToken ct)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var goal = await _goals.GetByIdAsync(id, ct);
        if (goal is null || goal.UserId != userId)
            throw new KeyNotFoundException($"Goal {id} not found.");
        return goal;
    }

    private async Task<Guid> GetRequiredUserIdAsync(CancellationToken ct)
        => await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");

    private DateOnly Today()
        => DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

    private static GoalProgressDto MapToDto(
        Goal goal,
        DateOnly today,
        IReadOnlyList<RecurringContribution> contributions,
        int revisionCount)
    {
        var recordedAmount = SumRecordedContributions(goal, contributions);
        var canonicalSavedAmount = goal.ManualSavedAmount + recordedAmount;
        if (goal.SavedAmount != canonicalSavedAmount)
            throw new InvalidOperationException("Goal progress evidence does not match its cached total.");

        var calculatedGoal = new Goal
        {
            TargetAmount = goal.TargetAmount,
            SavedAmount = canonicalSavedAmount,
            StartDate = goal.StartDate,
            TargetDate = goal.TargetDate,
        };
        var lifecycle = GoalProgressCalculator.GetLifecycleState(calculatedGoal, today);
        var completionPct = GoalProgressCalculator.GetCompletionPercentage(calculatedGoal);
        var remaining = GoalProgressCalculator.GetRemainingAmount(calculatedGoal);
        var isOnTrack = GoalProgressCalculator.IsOnTrack(calculatedGoal, today);

        return new GoalProgressDto(
            goal.Id,
            goal.Name,
            goal.TargetAmount,
            canonicalSavedAmount,
            remaining,
            goal.Currency,
            completionPct,
            goal.TargetDate,
            goal.IconKey,
            isOnTrack,
            GoalProgressCalculator.GetRequiredMonthlySavings(calculatedGoal, today),
            lifecycle == GoalLifecycleState.Completed,
            goal.ManualSavedAmount,
            recordedAmount,
            contributions.Count,
            goal.StartDate,
            lifecycle,
            GoalProgressCalculator.GetAlertState(calculatedGoal, today),
            GoalProgressCalculator.GetRequiredDailySavings(calculatedGoal, today),
            GoalProgressCalculator.MethodVersion,
            revisionCount);
    }

    private static decimal SumRecordedContributions(
        Goal goal,
        IEnumerable<RecurringContribution> contributions)
    {
        decimal total = 0m;
        foreach (var contribution in contributions)
        {
            if (contribution.GoalId != goal.Id ||
                contribution.GoalAmount is not > 0m ||
                contribution.GoalCurrency != goal.Currency)
            {
                throw new InvalidOperationException("Goal contribution evidence is incomplete or inconsistent.");
            }

            total += contribution.GoalAmount.Value;
        }

        return total;
    }
}
