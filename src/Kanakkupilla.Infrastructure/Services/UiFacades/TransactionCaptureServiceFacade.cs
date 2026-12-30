using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class TransactionCaptureServiceFacade(ScopedDataOperationRunner runner) : ITransactionCaptureService
{
    public Task<TransactionCaptureStateDto> GetStateAsync(CancellationToken ct = default)
        => runner.RunAsync<ITransactionCaptureService, TransactionCaptureStateDto>(
            (service, operationCt) => service.GetStateAsync(operationCt), ct);

    public Task RememberDefaultAsync(TransactionType transactionType, Guid accountId, string category, Guid? transferToAccountId = null, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<ITransactionCaptureService>(
            (service, operationCt) => service.RememberDefaultAsync(transactionType, accountId, category, transferToAccountId, operationCt), ct);

    public Task<TransactionCaptureTemplateDto> SaveTemplateAsync(string name, decimal amount, TransactionType transactionType, Guid accountId, string category, Guid? transferToAccountId = null, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<ITransactionCaptureService, TransactionCaptureTemplateDto>(
            (service, operationCt) => service.SaveTemplateAsync(name, amount, transactionType, accountId, category, transferToAccountId, operationCt), ct);

    public Task DeleteTemplateAsync(Guid templateId, CancellationToken ct = default)
        => runner.RunAsync<ITransactionCaptureService>(
            (service, operationCt) => service.DeleteTemplateAsync(templateId, operationCt), ct);
}
