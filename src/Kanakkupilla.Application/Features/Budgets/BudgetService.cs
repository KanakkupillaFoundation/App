using System.Collections.Immutable;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Application service for budget management.
/// Uses <see cref="BudgetCalculationService"/> for spending/remaining/percentage calculations.
/// </summary>
public sealed class BudgetService : IBudgetService
{
    private readonly IBudgetRepository _budgetRepo;
    private readonly IBudgetRevisionRepository _budgetRevisions;
    private readonly ITransactionRepository _transactionRepo;
    private readonly IExchangeRateRepository _exchangeRates;
    private readonly IFinancialAlertRepository _alerts;
    private readonly ICurrentUserProvider _currentUser;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;
    private readonly ICategoryPresentationService? _categoryPresentation;
    private readonly IValuationExchangeRateSource? _valuationExchangeRates;

    public BudgetService(
        IBudgetRepository budgetRepo,
        IBudgetRevisionRepository budgetRevisions,
        ITransactionRepository transactionRepo,
        IExchangeRateRepository exchangeRates,
        IFinancialAlertRepository alerts,
        ICurrentUserProvider currentUser,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        ICategoryPresentationService? categoryPresentation = null,
        IValuationExchangeRateSource? valuationExchangeRates = null)
    {
        _budgetRepo = budgetRepo;
        _budgetRevisions = budgetRevisions;
        _transactionRepo = transactionRepo;
        _exchangeRates = exchangeRates;
        _alerts = alerts;
        _currentUser = currentUser;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
        _categoryPresentation = categoryPresentation;
        _valuationExchangeRates = valuationExchangeRates;
    }

    public async Task<IReadOnlyList<BudgetStatusDto>> GetAllStatusAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var budgets = await _budgetRepo.GetActiveByUserIdAsync(userId.Value, ct);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var rateSnapshot = await GetRateSnapshotAsync(userId.Value, ct);
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            _categoryPresentation,
            [TransactionType.Expense],
            ct);
        var result = new List<BudgetStatusDto>(budgets.Count);

        foreach (var budget in budgets)
        {
            var dto = await BuildStatusDtoAsync(budget, userId.Value, today, rateSnapshot, categories, ct);
            result.Add(dto);
        }

        return result;
    }

    public async Task<BudgetStatusDto?> GetStatusByIdAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null)
            return null;

        var budget = await _budgetRepo.GetByIdAsync(id, ct);
        if (budget is null || budget.UserId != userId.Value)
            return null;

        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var rateSnapshot = await GetRateSnapshotAsync(userId.Value, ct);
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            _categoryPresentation,
            [TransactionType.Expense],
            ct);
        return await BuildStatusDtoAsync(budget, userId.Value, today, rateSnapshot, categories, ct);
    }

    public async Task<IReadOnlyList<BudgetRevisionDto>> GetHistoryAsync(
        Guid id,
        CancellationToken ct = default)
    {
        await GetOwnedBudgetAsync(id, ct);
        return (await _budgetRevisions.GetByBudgetIdAsync(id, ct))
            .Select(revision => new BudgetRevisionDto(
                revision.Id,
                revision.Sequence,
                revision.RevisionKind,
                revision.Category,
                revision.LimitAmount,
                revision.Currency,
                revision.Frequency,
                revision.StartDate,
                revision.EndDate,
                revision.IsActive,
                revision.EffectiveFromDate,
                revision.RecordedAtUtc))
            .ToList();
    }

    public async Task<Guid> AddAsync(
        string category, decimal limitAmount,
        Frequency frequency = Frequency.Monthly,
        Currency currency = Currency.INR,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        CancellationToken ct = default)
    {
        ValidateLimit(limitAmount);
        if (!Enum.IsDefined(frequency))
            throw new ArgumentOutOfRangeException(nameof(frequency), "Choose a supported budget frequency.");
        if (!Enum.IsDefined(currency))
            throw new ArgumentOutOfRangeException(nameof(currency), "Choose a supported currency.");

        var normalizedCategory = BudgetCategoryPolicy.NormalizeForCreate(category);
        var effectiveStartDate = startDate ?? DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (endDate.HasValue && endDate.Value < effectiveStartDate)
            throw new ArgumentException("Budget end date cannot precede its start date.", nameof(endDate));

        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
        if (await _budgetRepo.GetByCategoryAsync(userId, normalizedCategory, ct) is not null)
            throw new InvalidOperationException("An active budget already exists for this category.");

        var recordedAt = _timeProvider.GetUtcNow().UtcDateTime;
        var budget = new Budget
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Category = normalizedCategory,
            LimitAmount = limitAmount,
            Currency = currency,
            Frequency = frequency,
            StartDate = effectiveStartDate,
            EndDate = endDate,
            CreatedAtUtc = recordedAt,
        };

        await _unitOfWork.ExecuteAsync(async token =>
        {
            await _budgetRepo.AddAsync(budget, token);
            await _budgetRevisions.AddAsync(
                CreateRevision(
                    budget,
                    1,
                    BudgetRevisionKind.Created,
                    effectiveStartDate,
                    recordedAt),
                token);
        }, ct);
        return budget.Id;
    }

    public async Task UpdateAsync(
        Guid id, decimal limitAmount,
        Frequency frequency,
        DateOnly? endDate = null,
        CancellationToken ct = default)
    {
        ValidateLimit(limitAmount);
        if (!Enum.IsDefined(frequency))
            throw new ArgumentOutOfRangeException(nameof(frequency), "Choose a supported budget frequency.");

        var budget = await GetOwnedBudgetAsync(id, ct);
        if (!budget.IsActive)
            throw new InvalidOperationException("Archived budgets cannot be edited.");
        if (endDate.HasValue && endDate.Value < budget.StartDate)
            throw new ArgumentException("Budget end date cannot precede its start date.", nameof(endDate));

        if (budget.LimitAmount == limitAmount &&
            budget.Frequency == frequency &&
            budget.EndDate == endDate)
        {
            return;
        }

        budget.LimitAmount = limitAmount;
        budget.Frequency = frequency;
        budget.EndDate = endDate;

        var history = await _budgetRevisions.GetByBudgetIdAsync(id, ct);
        var recordedAt = _timeProvider.GetUtcNow().UtcDateTime;
        var effectiveDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        await _unitOfWork.ExecuteAsync(async token =>
        {
            await _budgetRepo.UpdateAsync(budget, token);
            await _budgetRevisions.AddAsync(
                CreateRevision(
                    budget,
                    history.Count + 1,
                    BudgetRevisionKind.Updated,
                    effectiveDate,
                    recordedAt),
                token);
            await _alerts.DismissByRelatedEntityAsync(
                budget.UserId,
                AlertType.BudgetRisk,
                budget.Id,
                token);
        }, ct);
    }

    public async Task ArchiveAsync(Guid id, CancellationToken ct = default)
    {
        var budget = await GetOwnedBudgetAsync(id, ct);
        if (!budget.IsActive)
            return;

        var history = await _budgetRevisions.GetByBudgetIdAsync(id, ct);
        var recordedAt = _timeProvider.GetUtcNow().UtcDateTime;
        var effectiveDate = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        budget.IsActive = false;
        await _unitOfWork.ExecuteAsync(async token =>
        {
            await _budgetRepo.UpdateAsync(budget, token);
            await _budgetRevisions.AddAsync(
                CreateRevision(
                    budget,
                    history.Count + 1,
                    BudgetRevisionKind.Archived,
                    effectiveDate,
                    recordedAt),
                token);
            await _alerts.DismissByRelatedEntityAsync(
                budget.UserId,
                AlertType.BudgetRisk,
                budget.Id,
                token);
        }, ct);
    }

    private async Task<Budget> GetOwnedBudgetAsync(Guid id, CancellationToken ct)
    {
        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
        var budget = await _budgetRepo.GetByIdAsync(id, ct);
        if (budget is null || budget.UserId != userId)
            throw new KeyNotFoundException($"Budget {id} not found.");

        return budget;
    }

    private async Task<BudgetStatusDto> BuildStatusDtoAsync(
        Budget budget,
        Guid userId,
        DateOnly today,
        ValuationExchangeRateSnapshotDto rateSnapshot,
        CategoryPresentationSnapshot categories,
        CancellationToken ct)
    {
        var rates = rateSnapshot.RatesToInr;
        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        var expenses = await _transactionRepo.GetExpensesByCategoryAsync(
            userId, budget.Category, period.Start, period.End, ct);

        var spending = BudgetCalculationService.CalculateSpending(budget, expenses, rates);
        var remaining = spending.IsCurrencyComplete
            ? budget.LimitAmount - spending.Spent.Amount
            : 0m;
        var usagePct = spending.IsCurrencyComplete
            ? (double)(spending.Spent.Amount / budget.LimitAmount)
            : 0d;
        var lifecycle = BudgetCalculationService.GetLifecycleState(budget, today);
        var alertState = BudgetCalculationService.GetAlertState(
            lifecycle,
            spending.IsCurrencyComplete,
            usagePct);
        var presentation = categories.Resolve(TransactionType.Expense, budget.Category);
        var revisionCount = (await _budgetRevisions.GetByBudgetIdAsync(budget.Id, ct)).Count;
        var periodProgress = BudgetCalculationService.GetPeriodProgress(period, today);
        var previousPeriod = BudgetCalculationService.GetPreviousPeriod(budget, period);
        BudgetPeriodComparisonDto? comparison = null;
        if (previousPeriod is { } previous)
        {
            var previousExpenses = await _transactionRepo.GetExpensesByCategoryAsync(
                userId,
                budget.Category,
                previous.Start,
                previous.End,
                ct);
            var previousSpending = BudgetCalculationService.CalculateSpending(
                budget,
                previousExpenses,
                rates);
            comparison = new BudgetPeriodComparisonDto(
                previous.Start,
                previous.End,
                previousSpending.Spent.Amount,
                spending.IsCurrencyComplete && previousSpending.IsCurrencyComplete
                    ? spending.Spent.Amount - previousSpending.Spent.Amount
                    : null,
                previousSpending.IsCurrencyComplete,
                previousSpending.MissingExchangeRates);
        }

        return new BudgetStatusDto(
            budget.Id,
            budget.Category,
            presentation.DisplayName,
            budget.LimitAmount,
            spending.Spent.Amount,
            remaining,
            budget.Currency,
            budget.Frequency,
            usagePct,
            period.Start,
            period.End,
            budget.EndDate,
            spending.IsCurrencyComplete,
            spending.MissingExchangeRates,
            lifecycle,
            alertState,
            BudgetCalculationService.MethodVersion,
            revisionCount,
            budget.StartDate,
            new BudgetPacingDto(
                today,
                periodProgress.ElapsedDays,
                periodProgress.TotalDays,
                periodProgress.ElapsedPercentage,
                BudgetCalculationService.PacingMethodVersion,
                comparison),
            rateSnapshot.Provenance);
    }

    private static void ValidateLimit(decimal limitAmount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limitAmount);
        if (limitAmount > 999_999_999_999_999.99m)
            throw new ArgumentOutOfRangeException(nameof(limitAmount), "Budget amount is too large.");
        if (decimal.Round(limitAmount, 2, MidpointRounding.AwayFromZero) != limitAmount)
            throw new ArgumentException("Budget amount supports at most two decimal places.", nameof(limitAmount));
    }

    private static BudgetRevision CreateRevision(
        Budget budget,
        int sequence,
        BudgetRevisionKind kind,
        DateOnly effectiveDate,
        DateTime recordedAt)
        => new()
        {
            Id = Guid.NewGuid(),
            BudgetId = budget.Id,
            UserId = budget.UserId,
            Sequence = sequence,
            RevisionKind = kind,
            Category = budget.Category,
            LimitAmount = budget.LimitAmount,
            Currency = budget.Currency,
            Frequency = budget.Frequency,
            StartDate = budget.StartDate,
            EndDate = budget.EndDate,
            IsActive = budget.IsActive,
            EffectiveFromDate = effectiveDate,
            RecordedAtUtc = recordedAt,
        };

    private async Task<ValuationExchangeRateSnapshotDto> GetRateSnapshotAsync(Guid userId, CancellationToken ct)
    {
        if (_valuationExchangeRates is not null)
            return await _valuationExchangeRates.GetSnapshotAsync(userId, ct);

        var rates = (await _exchangeRates.GetByUserIdAsync(userId, ct))
            .Where(rate => rate.IsActive && rate.RateToInr > 0m)
            .GroupBy(rate => rate.Currency)
            .ToImmutableDictionary(group => group.Key, group => group.Last().RateToInr)
            .SetItem(Currency.INR, 1m);
        return new ValuationExchangeRateSnapshotDto(rates, ValuationExchangeRateProvenanceDto.Manual);
    }
}
