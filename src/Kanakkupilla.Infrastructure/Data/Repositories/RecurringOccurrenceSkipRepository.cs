using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class RecurringOccurrenceSkipRepository : IRecurringOccurrenceSkipRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly DatabaseRequestConnection? _request;

    public RecurringOccurrenceSkipRepository(
        KanakkupillaDbContext context, DatabaseRequestConnection? request = null)
    {
        _context = context;
        _request = request;
    }

    public async Task<IReadOnlyList<RecurringOccurrenceSkip>> GetByUserIdAsync(
        Guid userId,
        CancellationToken ct = default)
        => await _context.RecurringOccurrenceSkips.AsNoTracking()
            .Where(item => item.UserId == userId)
            .OrderByDescending(item => item.SkippedAtUtc)
            .ThenByDescending(item => item.OccurrenceDate)
            .ToListAsync(ct);

    public Task<bool> AnyForScheduleAsync(
        RecurringPlanKind kind,
        Guid scheduleId,
        CancellationToken ct = default)
        => kind switch
        {
            RecurringPlanKind.LoanEmi => _context.RecurringOccurrenceSkips
                .AnyAsync(item => item.LoanEmiId == scheduleId, ct),
            RecurringPlanKind.Subscription => _context.RecurringOccurrenceSkips
                .AnyAsync(item => item.SubscriptionId == scheduleId, ct),
            RecurringPlanKind.RecurringExpense => _context.RecurringOccurrenceSkips
                .AnyAsync(item => item.RecurringExpenseId == scheduleId, ct),
            RecurringPlanKind.RecurringInvestment => _context.RecurringOccurrenceSkips
                .AnyAsync(item => item.RecurringInvestmentId == scheduleId, ct),
            RecurringPlanKind.RecurringSaving => _context.RecurringOccurrenceSkips
                .AnyAsync(item => item.RecurringSavingId == scheduleId, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    public async Task AddAsync(RecurringOccurrenceSkip occurrenceSkip, CancellationToken ct = default)
    {
        await _context.RecurringOccurrenceSkips.AddAsync(occurrenceSkip, ct);
        try
        {
            _request?.RevalidateAtEffect();
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception)
        {
            _context.Entry(occurrenceSkip).State = EntityState.Detached;
            throw new InvalidOperationException(
                "That occurrence has already been skipped or the schedule changed. Refresh and try again.",
                exception);
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var item = await _context.RecurringOccurrenceSkips.FindAsync([id], ct);
        if (item is null)
            return;

        _context.RecurringOccurrenceSkips.Remove(item);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }
}
