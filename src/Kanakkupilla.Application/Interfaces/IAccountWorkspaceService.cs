using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Read-optimized, local-only account workspace over canonical ledger postings.
/// Threshold settings are metadata and never mutate or overwrite a balance.
/// </summary>
public interface IAccountWorkspaceService
{
    Task<AccountWorkspaceDto> GetWorkspaceAsync(
        bool includeArchived = false,
        CancellationToken ct = default);

    Task<AccountWorkspaceDetailDto?> GetDetailAsync(
        Guid accountId,
        AccountTrendRange range = AccountTrendRange.NinetyDays,
        CancellationToken ct = default);

    Task SaveThresholdsAsync(
        Guid accountId,
        decimal? minimumBalance,
        decimal? maximumBalance,
        CancellationToken ct = default);

    Task RestoreArchivedAsync(Guid accountId, CancellationToken ct = default);
}

/// <summary>
/// Reconciles persisted in-app threshold alerts from canonical account balances.
/// </summary>
public interface IAccountBalanceAlertService
{
    Task ReconcileAsync(CancellationToken ct = default);
}
