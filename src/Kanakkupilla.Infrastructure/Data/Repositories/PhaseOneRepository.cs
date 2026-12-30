using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class PhaseOneRepository :
    IIncomeSourceRepository,
    ILoanEmiRepository,
    ISubscriptionRepository,
    IRecurringExpenseRepository,
    IHouseholdMemberRepository,
    IExchangeRateRepository,
    IRecurringInvestmentRepository,
    IRecurringSavingRepository,
    IFinancialAlertRepository,
    IWhatIfScenarioRepository,
    IAuditLogRepository
{
    private readonly KanakkupillaDbContext _context;
    private readonly TimeProvider _timeProvider;
    private readonly DatabaseRequestConnection? _request;

    public PhaseOneRepository(KanakkupillaDbContext context, TimeProvider timeProvider,
        DatabaseRequestConnection? request = null)
    {
        _context = context;
        _timeProvider = timeProvider;
        _request = request;
    }

    public async Task<IReadOnlyList<IncomeSource>> GetByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.IncomeSources.AsNoTracking()
            .Where(i => i.UserId == userId)
            .OrderBy(i => i.Name)
            .ToListAsync(ct);

    public async Task AddAsync(IncomeSource item, CancellationToken ct = default)
    {
        await _context.IncomeSources.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(IncomeSource item, CancellationToken ct = default)
    {
        item.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        DetachTrackedIncomeSource(item.Id, item);
        _context.IncomeSources.Update(item);
        await SaveChangesAsync(ct);
    }

    async Task IIncomeSourceRepository.DeleteAsync(Guid id, CancellationToken ct)
    {
        var item = await _context.IncomeSources.FindAsync([id], ct);
        if (item is null) return;

        _context.IncomeSources.Remove(item);
        await SaveChangesAsync(ct);
    }

    async Task<IReadOnlyList<LoanEmi>> ILoanEmiRepository.GetByUserIdAsync(Guid userId, CancellationToken ct)
        => await _context.LoanEmis.AsNoTracking()
            .Where(e => e.UserId == userId)
            .OrderBy(e => e.DueDayOfMonth)
            .ThenBy(e => e.Name)
            .ToListAsync(ct);

    public async Task AddAsync(LoanEmi item, CancellationToken ct = default)
    {
        await _context.LoanEmis.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(LoanEmi item, CancellationToken ct = default)
    {
        item.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        DetachTrackedLoanEmi(item.Id, item);
        _context.LoanEmis.Update(item);
        await SaveChangesAsync(ct);
    }

    async Task ILoanEmiRepository.DeleteAsync(Guid id, CancellationToken ct)
    {
        var item = await _context.LoanEmis.FindAsync([id], ct);
        if (item is null) return;

        _context.LoanEmis.Remove(item);
        await SaveChangesAsync(ct);
    }

    async Task<IReadOnlyList<Subscription>> ISubscriptionRepository.GetByUserIdAsync(Guid userId, CancellationToken ct)
        => await _context.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.NextBillingDate)
            .ThenBy(s => s.Name)
            .ToListAsync(ct);

    public async Task AddAsync(Subscription item, CancellationToken ct = default)
    {
        await _context.Subscriptions.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Subscription item, CancellationToken ct = default)
    {
        item.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        DetachTrackedSubscription(item.Id, item);
        _context.Subscriptions.Update(item);
        await SaveChangesAsync(ct);
    }

    async Task ISubscriptionRepository.DeleteAsync(Guid id, CancellationToken ct)
    {
        var item = await _context.Subscriptions.FindAsync([id], ct);
        if (item is null) return;

        _context.Subscriptions.Remove(item);
        await SaveChangesAsync(ct);
    }

    async Task<IReadOnlyList<RecurringExpense>> IRecurringExpenseRepository.GetByUserIdAsync(Guid userId, CancellationToken ct)
        => await _context.RecurringExpenses.AsNoTracking()
            .Where(e => e.UserId == userId)
            .OrderBy(e => e.DueDayOfMonth)
            .ThenBy(e => e.Name)
            .ToListAsync(ct);

    public async Task AddAsync(RecurringExpense item, CancellationToken ct = default)
    {
        await _context.RecurringExpenses.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(RecurringExpense item, CancellationToken ct = default)
    {
        item.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        DetachTrackedRecurringExpense(item.Id, item);
        _context.RecurringExpenses.Update(item);
        await SaveChangesAsync(ct);
    }

    async Task IRecurringExpenseRepository.DeleteAsync(Guid id, CancellationToken ct)
    {
        var item = await _context.RecurringExpenses.FindAsync([id], ct);
        if (item is null) return;

        _context.RecurringExpenses.Remove(item);
        await SaveChangesAsync(ct);
    }

    async Task<IReadOnlyList<HouseholdMember>> IHouseholdMemberRepository.GetByUserIdAsync(Guid userId, CancellationToken ct)
        => await _context.HouseholdMembers.AsNoTracking()
            .Where(m => m.UserId == userId && !m.IsArchived)
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.Name)
            .ToListAsync(ct);

    public async Task AddAsync(HouseholdMember item, CancellationToken ct = default)
    {
        await _context.HouseholdMembers.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(HouseholdMember item, CancellationToken ct = default)
    {
        item.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        DetachTrackedHouseholdMember(item.Id, item);
        _context.HouseholdMembers.Update(item);
        await SaveChangesAsync(ct);
    }

    async Task<IReadOnlyList<ExchangeRate>> IExchangeRateRepository.GetByUserIdAsync(Guid userId, CancellationToken ct)
        => await _context.ExchangeRates.AsNoTracking()
            .Where(r => r.UserId == userId && r.IsActive)
            .OrderBy(r => r.Currency)
            .ToListAsync(ct);

    async Task IExchangeRateRepository.UpsertAsync(ExchangeRate item, CancellationToken ct)
    {
        var existing = await _context.ExchangeRates
            .FirstOrDefaultAsync(r => r.UserId == item.UserId && r.Currency == item.Currency, ct);

        if (existing is null)
        {
            await _context.ExchangeRates.AddAsync(item, ct);
        }
        else
        {
            existing.RateToInr = item.RateToInr;
            existing.Notes = item.Notes;
            existing.IsActive = true;
            existing.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        }

        await SaveChangesAsync(ct);
    }

    async Task<IReadOnlyList<RecurringInvestment>> IRecurringInvestmentRepository.GetByUserIdAsync(Guid userId, CancellationToken ct)
        => await _context.RecurringInvestments.AsNoTracking()
            .Where(i => i.UserId == userId)
            .OrderBy(i => i.Name)
            .ToListAsync(ct);

    public async Task AddAsync(RecurringInvestment item, CancellationToken ct = default)
    {
        await _context.RecurringInvestments.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(RecurringInvestment item, CancellationToken ct = default)
    {
        item.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        DetachTrackedRecurringInvestment(item.Id, item);
        _context.RecurringInvestments.Update(item);
        await SaveChangesAsync(ct);
    }

    async Task IRecurringInvestmentRepository.DeleteAsync(Guid id, CancellationToken ct)
    {
        var item = await _context.RecurringInvestments.FindAsync([id], ct);
        if (item is null) return;

        _context.RecurringInvestments.Remove(item);
        await SaveChangesAsync(ct);
    }

    async Task<IReadOnlyList<RecurringSaving>> IRecurringSavingRepository.GetByUserIdAsync(Guid userId, CancellationToken ct)
        => await _context.RecurringSavings.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.Name)
            .ToListAsync(ct);

    public async Task AddAsync(RecurringSaving item, CancellationToken ct = default)
    {
        await _context.RecurringSavings.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(RecurringSaving item, CancellationToken ct = default)
    {
        item.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        DetachTrackedRecurringSaving(item.Id, item);
        _context.RecurringSavings.Update(item);
        await SaveChangesAsync(ct);
    }

    async Task IRecurringSavingRepository.DeleteAsync(Guid id, CancellationToken ct)
    {
        var item = await _context.RecurringSavings.FindAsync([id], ct);
        if (item is null) return;

        _context.RecurringSavings.Remove(item);
        await SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<FinancialAlert>> GetActiveByUserIdAsync(Guid userId, CancellationToken ct = default)
        => await _context.FinancialAlerts.AsNoTracking()
            .Where(a => a.UserId == userId && !a.IsDismissed)
            .OrderBy(a => a.IsRead)
            .ThenByDescending(a => a.Severity)
            .ThenBy(a => a.DueDate)
            .ToListAsync(ct);

    public Task<FinancialAlert?> GetByRelatedEntityAsync(
        Guid userId,
        AlertType alertType,
        Guid relatedEntityId,
        CancellationToken ct = default)
        => _context.FinancialAlerts.AsNoTracking()
            .Where(a => a.UserId == userId
                && a.AlertType == alertType
                && a.RelatedEntityId == relatedEntityId)
            .OrderByDescending(a => a.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

    public async Task AddAsync(FinancialAlert item, CancellationToken ct = default)
    {
        await _context.FinancialAlerts.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(FinancialAlert item, CancellationToken ct = default)
    {
        DetachTrackedFinancialAlert(item.Id, item);
        _context.FinancialAlerts.Update(item);
        await SaveChangesAsync(ct);
    }

    public async Task UpsertAsync(FinancialAlert item, CancellationToken ct = default)
    {
        var existing = await _context.FinancialAlerts.FindAsync([item.Id], ct);
        if (existing is null)
        {
            await _context.FinancialAlerts.AddAsync(item, ct);
        }
        else
        {
            existing.UserId = item.UserId;
            existing.AlertType = item.AlertType;
            existing.Severity = item.Severity;
            existing.Title = item.Title;
            existing.Message = item.Message;
            existing.DueDate = item.DueDate;
            existing.RelatedEntityId = item.RelatedEntityId;
            existing.IsRead = item.IsRead;
            existing.IsDismissed = false;
        }

        await SaveChangesAsync(ct);
    }

    public async Task DismissAsync(Guid id, CancellationToken ct = default)
    {
        var alert = await _context.FinancialAlerts.FindAsync([id], ct);
        if (alert is null) return;

        alert.IsDismissed = true;
        await SaveChangesAsync(ct);
    }

    public async Task DismissByRelatedEntityAsync(
        Guid userId,
        AlertType alertType,
        Guid relatedEntityId,
        CancellationToken ct = default)
    {
        var alerts = await _context.FinancialAlerts
            .Where(a => a.UserId == userId
                && a.AlertType == alertType
                && a.RelatedEntityId == relatedEntityId
                && !a.IsDismissed)
            .ToListAsync(ct);

        foreach (var alert in alerts)
            alert.IsDismissed = true;

        if (alerts.Count > 0)
            await SaveChangesAsync(ct);
    }

    async Task<IReadOnlyList<WhatIfScenario>> IWhatIfScenarioRepository.GetByUserIdAsync(Guid userId, CancellationToken ct)
        => await _context.WhatIfScenarios.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAtUtc)
            .ToListAsync(ct);

    public async Task AddAsync(WhatIfScenario item, CancellationToken ct = default)
    {
        await _context.WhatIfScenarios.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(WhatIfScenario item, CancellationToken ct = default)
    {
        item.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        DetachTrackedWhatIfScenario(item.Id, item);
        _context.WhatIfScenarios.Update(item);
        await SaveChangesAsync(ct);
    }

    public async Task AddAsync(AuditLogEntry item, CancellationToken ct = default)
    {
        await _context.AuditLogEntries.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task AddIfMissingAsync(AuditLogEntry item, CancellationToken ct = default)
    {
        if (await _context.AuditLogEntries.AsNoTracking().AnyAsync(entry => entry.Id == item.Id, ct))
            return;

        await _context.AuditLogEntries.AddAsync(item, ct);
        await SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AuditLogEntry>> GetRecentAsync(Guid? userId, int count, CancellationToken ct = default)
    {
        var query = _context.AuditLogEntries.AsNoTracking();
        if (userId.HasValue)
            query = query.Where(a => a.UserId == userId.Value);

        return await query
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(Math.Clamp(count, 1, 200))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AuditLogEntry>> GetRecentByUserAndEntityTypeAsync(
        Guid userId,
        string entityType,
        int count,
        CancellationToken ct = default)
        => await _context.AuditLogEntries.AsNoTracking()
            .Where(entry => entry.UserId == userId
                && entry.EntityType == entityType)
            .OrderByDescending(entry => entry.CreatedAtUtc)
            .ThenByDescending(entry => entry.Id)
            .Take(Math.Clamp(count, 1, 200))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<AuditLogEntry>> GetByUserAndEntityTypeAndEntityIdsAsync(
        Guid userId,
        string entityType,
        IReadOnlyCollection<Guid> entityIds,
        CancellationToken ct = default)
    {
        var ids = entityIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
            return [];

        return await _context.AuditLogEntries.AsNoTracking()
            .Where(entry => entry.UserId == userId
                && entry.EntityType == entityType
                && entry.EntityId.HasValue
                && ids.Contains(entry.EntityId.Value))
            .OrderByDescending(entry => entry.CreatedAtUtc)
            .ThenByDescending(entry => entry.Id)
            .ToListAsync(ct);
    }

    private Task<int> SaveChangesAsync(CancellationToken ct)
    {
        _request?.RevalidateAtEffect();
        return _context.SaveChangesAsync(ct);
    }

    private void DetachTrackedIncomeSource(Guid id, IncomeSource item)
    {
        var tracked = _context.IncomeSources.Local.FirstOrDefault(e => e.Id == id);
        if (tracked is not null && !ReferenceEquals(tracked, item))
            _context.Entry(tracked).State = EntityState.Detached;
    }

    private void DetachTrackedLoanEmi(Guid id, LoanEmi item)
    {
        var tracked = _context.LoanEmis.Local.FirstOrDefault(e => e.Id == id);
        if (tracked is not null && !ReferenceEquals(tracked, item))
            _context.Entry(tracked).State = EntityState.Detached;
    }

    private void DetachTrackedSubscription(Guid id, Subscription item)
    {
        var tracked = _context.Subscriptions.Local.FirstOrDefault(e => e.Id == id);
        if (tracked is not null && !ReferenceEquals(tracked, item))
            _context.Entry(tracked).State = EntityState.Detached;
    }

    private void DetachTrackedFinancialAlert(Guid id, FinancialAlert item)
    {
        var tracked = _context.FinancialAlerts.Local.FirstOrDefault(e => e.Id == id);
        if (tracked is not null && !ReferenceEquals(tracked, item))
            _context.Entry(tracked).State = EntityState.Detached;
    }

    private void DetachTrackedRecurringExpense(Guid id, RecurringExpense item)
    {
        var tracked = _context.RecurringExpenses.Local.FirstOrDefault(e => e.Id == id);
        if (tracked is not null && !ReferenceEquals(tracked, item))
            _context.Entry(tracked).State = EntityState.Detached;
    }

    private void DetachTrackedWhatIfScenario(Guid id, WhatIfScenario item)
    {
        var tracked = _context.WhatIfScenarios.Local.FirstOrDefault(e => e.Id == id);
        if (tracked is not null && !ReferenceEquals(tracked, item))
            _context.Entry(tracked).State = EntityState.Detached;
    }

    private void DetachTrackedHouseholdMember(Guid id, HouseholdMember item)
    {
        var tracked = _context.HouseholdMembers.Local.FirstOrDefault(e => e.Id == id);
        if (tracked is not null && !ReferenceEquals(tracked, item))
            _context.Entry(tracked).State = EntityState.Detached;
    }

    private void DetachTrackedRecurringInvestment(Guid id, RecurringInvestment item)
    {
        var tracked = _context.RecurringInvestments.Local.FirstOrDefault(e => e.Id == id);
        if (tracked is not null && !ReferenceEquals(tracked, item))
            _context.Entry(tracked).State = EntityState.Detached;
    }

    private void DetachTrackedRecurringSaving(Guid id, RecurringSaving item)
    {
        var tracked = _context.RecurringSavings.Local.FirstOrDefault(e => e.Id == id);
        if (tracked is not null && !ReferenceEquals(tracked, item))
            _context.Entry(tracked).State = EntityState.Detached;
    }
}
