using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class CategoryPresentationServiceFacade(ScopedDataOperationRunner runner) : ICategoryPresentationService
{
    public Task<CategoryPresentationCatalogDto> GetCatalogAsync(TransactionType transactionType, string? searchText = null, bool includeHidden = false, string? preserveCanonicalKey = null, CancellationToken ct = default)
        => runner.RunAsync<ICategoryPresentationService, CategoryPresentationCatalogDto>(
            (service, operationCt) => service.GetCatalogAsync(transactionType, searchText, includeHidden, preserveCanonicalKey, operationCt), ct);

    public Task SaveAsync(CategoryPresentationUpdateDto update, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<ICategoryPresentationService>(
            (service, operationCt) => service.SaveAsync(update, operationCt), ct);

    public Task ResetAsync(TransactionType transactionType, string canonicalKey, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<ICategoryPresentationService>(
            (service, operationCt) => service.ResetAsync(transactionType, canonicalKey, operationCt), ct);

    public Task ResetAllAsync(CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<ICategoryPresentationService>(
            (service, operationCt) => service.ResetAllAsync(operationCt), ct);
}
