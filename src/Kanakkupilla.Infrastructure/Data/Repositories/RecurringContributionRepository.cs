using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class RecurringContributionRepository(KanakkupillaDbContext context,
    DatabaseRequestConnection? request = null)
    : IRecurringContributionRepository
{
    public async Task<IReadOnlyList<RecurringContribution>> GetByUserIdAsync(
        Guid userId,
        CancellationToken ct = default)
        => await context.RecurringContributions.AsNoTracking()
            .Where(contribution => contribution.UserId == userId)
            .OrderByDescending(contribution => contribution.OccurrenceDate)
            .ThenByDescending(contribution => contribution.CreatedAtUtc)
            .ThenByDescending(contribution => contribution.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<RecurringContribution>> GetByGoalIdAsync(
        Guid goalId,
        CancellationToken ct = default)
        => await context.RecurringContributions.AsNoTracking()
            .Where(contribution => contribution.GoalId == goalId)
            .OrderByDescending(contribution => contribution.OccurrenceDate)
            .ThenByDescending(contribution => contribution.CreatedAtUtc)
            .ThenByDescending(contribution => contribution.Id)
            .ToListAsync(ct);

    public Task<bool> ExistsForInvestmentOccurrenceAsync(
        Guid recurringInvestmentId,
        DateOnly occurrenceDate,
        CancellationToken ct = default)
        => context.RecurringContributions.AnyAsync(
            contribution => contribution.RecurringInvestmentId == recurringInvestmentId &&
                            contribution.OccurrenceDate == occurrenceDate,
            ct);

    public Task<bool> ExistsForSavingOccurrenceAsync(
        Guid recurringSavingId,
        DateOnly occurrenceDate,
        CancellationToken ct = default)
        => context.RecurringContributions.AnyAsync(
            contribution => contribution.RecurringSavingId == recurringSavingId &&
                            contribution.OccurrenceDate == occurrenceDate,
            ct);

    public Task<bool> AnyForInvestmentAsync(
        Guid recurringInvestmentId,
        CancellationToken ct = default)
        => context.RecurringContributions.AnyAsync(
            contribution => contribution.RecurringInvestmentId == recurringInvestmentId,
            ct);

    public Task<bool> AnyForSavingAsync(
        Guid recurringSavingId,
        CancellationToken ct = default)
        => context.RecurringContributions.AnyAsync(
            contribution => contribution.RecurringSavingId == recurringSavingId,
            ct);

    public async Task AddAsync(
        RecurringContribution contribution,
        CancellationToken ct = default)
    {
        await context.RecurringContributions.AddAsync(contribution, ct);
        try
        {
            request?.RevalidateAtEffect();
            await context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            throw new InvalidOperationException(
                "This contribution occurrence was already recorded or no longer matches its schedule.",
                exception);
        }
    }
}
