using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

/// <summary>
/// Repository for financial tips.
/// </summary>
public interface IFinancialTipRepository
{
    Task<int> GetCountAsync(CancellationToken ct = default);
    Task<IReadOnlyList<FinancialTip>> GetTodaysShownAsync(DateOnly today, CancellationToken ct = default);
    Task<IReadOnlyList<FinancialTip>> GetRandomUnshownAsync(int count, CancellationToken ct = default);
    Task<IReadOnlyList<FinancialTip>> GetRandomUnshownExcludingAsync(int count, IEnumerable<int> excludeIds, CancellationToken ct = default);
    Task MarkAsShownAsync(IEnumerable<int> tipIds, DateOnly date, CancellationToken ct = default);
    Task BulkInsertAsync(IEnumerable<FinancialTip> tips, CancellationToken ct = default);
    Task SynchronizeAsync(IEnumerable<FinancialTip> approvedTips, CancellationToken ct = default);
    Task ResetAllShownAsync(CancellationToken ct = default);
}
