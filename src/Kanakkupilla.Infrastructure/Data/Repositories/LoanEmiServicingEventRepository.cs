using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class LoanEmiServicingEventRepository(KanakkupillaDbContext context,
    DatabaseRequestConnection? request = null)
    : ILoanEmiServicingEventRepository
{
    public async Task<IReadOnlyList<LoanEmiServicingEvent>> GetByUserIdAsync(
        Guid userId,
        CancellationToken ct = default)
        => await context.LoanEmiServicingEvents.AsNoTracking()
            .Where(item => item.UserId == userId)
            .OrderByDescending(item => item.RecordedAtUtc)
            .ThenByDescending(item => item.Id)
            .ToListAsync(ct);

    public Task<bool> ExistsScheduledPaymentAsync(
        Guid loanEmiId,
        DateOnly occurrenceDate,
        CancellationToken ct = default)
        => context.LoanEmiServicingEvents.AsNoTracking().AnyAsync(
            item => item.LoanEmiId == loanEmiId &&
                item.EventType == LoanEmiEventType.ScheduledPayment &&
                item.EffectiveDate == occurrenceDate,
            ct);

    public Task<bool> AnyForLoanAsync(Guid loanEmiId, CancellationToken ct = default)
        => context.LoanEmiServicingEvents.AsNoTracking().AnyAsync(
            item => item.LoanEmiId == loanEmiId,
            ct);

    public async Task AddAsync(LoanEmiServicingEvent servicingEvent, CancellationToken ct = default)
    {
        await context.LoanEmiServicingEvents.AddAsync(servicingEvent, ct);
        request?.RevalidateAtEffect();
        await context.SaveChangesAsync(ct);
    }
}
