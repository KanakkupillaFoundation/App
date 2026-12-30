using System.Security.Cryptography;
using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

public sealed class PhaseOneAlertService : IPhaseOneAlertService
{
    private readonly ICurrentUserProvider _currentUser;
    private readonly IFinancialAlertRepository _alerts;
    private readonly IBudgetService _budgets;
    private readonly IGoalService? _goals;
    private readonly IAccountBalanceAlertService? _accountBalanceAlerts;
    private readonly TimeProvider _timeProvider;

    public PhaseOneAlertService(
        ICurrentUserProvider currentUser,
        IFinancialAlertRepository alerts,
        IBudgetService budgets,
        TimeProvider timeProvider,
        IGoalService? goals = null,
        IAccountBalanceAlertService? accountBalanceAlerts = null)
    {
        _currentUser = currentUser;
        _alerts = alerts;
        _budgets = budgets;
        _timeProvider = timeProvider;
        _goals = goals;
        _accountBalanceAlerts = accountBalanceAlerts;
    }

    public async Task<IReadOnlyList<FinancialAlertDto>> GetActiveAlertsAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null)
            return [];

        await ReconcileBudgetAlertsAsync(userId.Value, ct);
        if (_goals is not null)
            await ReconcileGoalAlertsAsync(userId.Value, ct);
        if (_accountBalanceAlerts is not null)
            await _accountBalanceAlerts.ReconcileAsync(ct);
        var alerts = await _alerts.GetActiveByUserIdAsync(userId.Value, ct);
        return alerts
            .Select(alert => new FinancialAlertDto(
                alert.Id,
                alert.AlertType,
                alert.Severity,
                alert.Title,
                alert.Message,
                alert.DueDate,
                alert.IsRead,
                alert.RelatedEntityId,
                alert.CreatedAtUtc))
            .ToList();
    }

    private async Task ReconcileGoalAlertsAsync(Guid userId, CancellationToken ct)
    {
        foreach (var goal in await _goals!.GetAllProgressAsync(ct))
        {
            var existing = await _alerts.GetByRelatedEntityAsync(
                userId,
                AlertType.GoalRisk,
                goal.Id,
                ct);
            if (goal.AlertState == GoalAlertState.None)
            {
                await _alerts.DismissByRelatedEntityAsync(
                    userId,
                    AlertType.GoalRisk,
                    goal.Id,
                    ct);
                continue;
            }

            var severity = goal.AlertState is GoalAlertState.DueToday or GoalAlertState.Overdue
                ? AlertSeverity.Critical
                : AlertSeverity.Warning;
            var title = goal.AlertState switch
            {
                GoalAlertState.Overdue => $"{goal.Name} goal is overdue",
                GoalAlertState.DueToday => $"{goal.Name} goal is due today",
                _ => $"{goal.Name} goal is behind pace",
            };
            var message = goal.AlertState switch
            {
                GoalAlertState.Overdue =>
                    $"{goal.RemainingAmount:N2} remains after the target date.",
                GoalAlertState.DueToday =>
                    $"{goal.RemainingAmount:N2} remains to reach the target today.",
                _ => goal.RequiredMonthlySavings.HasValue
                    ? $"The current recorded progress needs about {goal.RequiredMonthlySavings:N2} per month to reach the target."
                    : "Recorded progress is behind the target pace.",
            };
            var dueDate = goal.TargetDate!.Value;

            if (existing is not null && existing.DueDate == dueDate)
            {
                var stateChanged = existing.Title != title;
                var severityChanged = existing.Severity != severity;
                if (existing.Title != title || existing.Message != message || existing.Severity != severity)
                {
                    existing.Title = title;
                    existing.Message = message;
                    existing.Severity = severity;
                    if (stateChanged || severityChanged)
                    {
                        existing.IsDismissed = false;
                        existing.IsRead = false;
                    }
                    await _alerts.UpdateAsync(existing, ct);
                }

                continue;
            }

            await _alerts.DismissByRelatedEntityAsync(
                userId,
                AlertType.GoalRisk,
                goal.Id,
                ct);
            await _alerts.AddAsync(new FinancialAlert
            {
                Id = CreateGoalAlertId(goal.Id, dueDate),
                UserId = userId,
                AlertType = AlertType.GoalRisk,
                Severity = severity,
                Title = title,
                Message = message,
                DueDate = dueDate,
                RelatedEntityId = goal.Id,
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            }, ct);
        }
    }

    public Task DismissAlertAsync(Guid id, CancellationToken ct = default)
        => _alerts.DismissAsync(id, ct);

    private async Task ReconcileBudgetAlertsAsync(Guid userId, CancellationToken ct)
    {
        foreach (var budget in await _budgets.GetAllStatusAsync(ct))
        {
            var existing = await _alerts.GetByRelatedEntityAsync(
                userId,
                AlertType.BudgetRisk,
                budget.Id,
                ct);
            if (budget.AlertState is BudgetAlertState.None or BudgetAlertState.CurrencyIncomplete)
            {
                if (existing is not null &&
                    existing.DueDate == budget.PeriodEnd &&
                    !existing.IsDismissed)
                {
                    existing.Severity = AlertSeverity.Info;
                    existing.IsDismissed = true;
                    await _alerts.UpdateAsync(existing, ct);
                }
                else
                {
                    await _alerts.DismissByRelatedEntityAsync(
                        userId,
                        AlertType.BudgetRisk,
                        budget.Id,
                        ct);
                }

                continue;
            }

            var severity = budget.AlertState == BudgetAlertState.OverBudget
                ? AlertSeverity.Critical
                : AlertSeverity.Warning;
            var title = budget.AlertState == BudgetAlertState.OverBudget
                ? $"{budget.CategoryDisplayName} budget exceeded"
                : $"{budget.CategoryDisplayName} budget near limit";
            var message = budget.AlertState == BudgetAlertState.OverBudget
                ? $"Recorded spending is {budget.UsagePercentage:P0} of this period's limit."
                : $"Recorded spending has reached {budget.UsagePercentage:P0} of this period's limit.";

            if (existing is not null && existing.DueDate == budget.PeriodEnd)
            {
                if (existing.Severity == severity)
                {
                    if (existing.Title != title || existing.Message != message)
                    {
                        existing.Title = title;
                        existing.Message = message;
                        await _alerts.UpdateAsync(existing, ct);
                    }

                    continue;
                }

                existing.Severity = severity;
                existing.Title = title;
                existing.Message = message;
                existing.IsDismissed = false;
                existing.IsRead = false;
                await _alerts.UpdateAsync(existing, ct);
                continue;
            }

            await _alerts.DismissByRelatedEntityAsync(
                userId,
                AlertType.BudgetRisk,
                budget.Id,
                ct);
            await _alerts.AddAsync(new FinancialAlert
            {
                Id = CreateBudgetAlertId(budget.Id, budget.PeriodStart),
                UserId = userId,
                AlertType = AlertType.BudgetRisk,
                Severity = severity,
                Title = title,
                Message = message,
                DueDate = budget.PeriodEnd,
                RelatedEntityId = budget.Id,
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            }, ct);
        }
    }

    private static Guid CreateBudgetAlertId(Guid budgetId, DateOnly periodStart)
    {
        var purpose = Encoding.UTF8.GetBytes($"kanakkupilla:budget-alert:{periodStart:yyyy-MM-dd}");
        Span<byte> input = stackalloc byte[16 + purpose.Length];
        budgetId.TryWriteBytes(input[..16]);
        purpose.CopyTo(input[16..]);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        return new Guid(hash[..16]);
    }

    private static Guid CreateGoalAlertId(Guid goalId, DateOnly targetDate)
    {
        var purpose = Encoding.UTF8.GetBytes($"kanakkupilla:goal-alert:{targetDate:yyyy-MM-dd}");
        Span<byte> input = stackalloc byte[16 + purpose.Length];
        goalId.TryWriteBytes(input[..16]);
        purpose.CopyTo(input[16..]);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        return new Guid(hash[..16]);
    }
}
