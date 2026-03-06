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
    private readonly ITransactionRepository _transactionRepo;
    private readonly ICurrentUserProvider _currentUser;
    private readonly TimeProvider _timeProvider;

    public BudgetService(
        IBudgetRepository budgetRepo,
        ITransactionRepository transactionRepo,
        ICurrentUserProvider currentUser,
        TimeProvider timeProvider)
    {
        _budgetRepo = budgetRepo;
        _transactionRepo = transactionRepo;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<BudgetStatusDto>> GetAllStatusAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var budgets = await _budgetRepo.GetActiveByUserIdAsync(userId.Value, ct);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var result = new List<BudgetStatusDto>(budgets.Count);

        foreach (var budget in budgets)
        {
            var dto = await BuildStatusDtoAsync(budget, userId.Value, today, ct);
            result.Add(dto);
        }

        return result;
    }

    public async Task<BudgetStatusDto?> GetStatusByIdAsync(Guid id, CancellationToken ct = default)
    {
        var budget = await _budgetRepo.GetByIdAsync(id, ct);
        if (budget is null) return null;

        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        return await BuildStatusDtoAsync(budget, budget.UserId, today, ct);
    }

    public async Task<Guid> AddAsync(
        string category, decimal limitAmount,
        Frequency frequency = Frequency.Monthly,
        Currency currency = Currency.INR,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limitAmount);

        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");

        var budget = new Budget
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Category = category,
            LimitAmount = limitAmount,
            Currency = currency,
            Frequency = frequency,
            StartDate = startDate ?? DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime),
            EndDate = endDate,
        };

        await _budgetRepo.AddAsync(budget, ct);
        return budget.Id;
    }

    public async Task UpdateAsync(
        Guid id, decimal limitAmount,
        Frequency frequency,
        DateOnly? endDate = null,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limitAmount);

        var budget = await _budgetRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Budget {id} not found.");

        budget.LimitAmount = limitAmount;
        budget.Frequency = frequency;
        budget.EndDate = endDate;

        await _budgetRepo.UpdateAsync(budget, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await _budgetRepo.DeleteAsync(id, ct);
    }

    private async Task<BudgetStatusDto> BuildStatusDtoAsync(
        Budget budget, Guid userId, DateOnly today, CancellationToken ct)
    {
        var period = BudgetCalculationService.GetCurrentPeriod(budget, today);
        var expenses = await _transactionRepo.GetExpensesByCategoryAsync(
            userId, budget.Category, period.Start, period.End, ct);

        var spent = BudgetCalculationService.CalculateSpent(budget, expenses);
        var remaining = BudgetCalculationService.CalculateRemaining(budget, expenses);
        var usagePct = BudgetCalculationService.CalculateUsagePercentage(budget, expenses);
        var theme = CategoryThemeConfig.GetTheme(budget.Category);

        return new BudgetStatusDto(
            budget.Id,
            budget.Category,
            theme.DisplayName,
            budget.LimitAmount,
            spent.Amount,
            remaining.Amount,
            budget.Currency,
            budget.Frequency,
            usagePct,
            period.Start,
            period.End);
    }

}
