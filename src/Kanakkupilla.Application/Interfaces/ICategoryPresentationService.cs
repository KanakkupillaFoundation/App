using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Profile-scoped visual and search metadata over immutable canonical accounting categories.
/// </summary>
public interface ICategoryPresentationService
{
    Task<CategoryPresentationCatalogDto> GetCatalogAsync(
        TransactionType transactionType,
        string? searchText = null,
        bool includeHidden = false,
        string? preserveCanonicalKey = null,
        CancellationToken ct = default);

    Task SaveAsync(CategoryPresentationUpdateDto update, CancellationToken ct = default);

    Task ResetAsync(
        TransactionType transactionType,
        string canonicalKey,
        CancellationToken ct = default);

    Task ResetAllAsync(CancellationToken ct = default);
}
