using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

public interface ITransactionCaptureService
{
    Task<TransactionCaptureStateDto> GetStateAsync(CancellationToken ct = default);

    Task RememberDefaultAsync(
        TransactionType transactionType,
        Guid accountId,
        string category,
        Guid? transferToAccountId = null,
        CancellationToken ct = default);

    Task<TransactionCaptureTemplateDto> SaveTemplateAsync(
        string name,
        decimal amount,
        TransactionType transactionType,
        Guid accountId,
        string category,
        Guid? transferToAccountId = null,
        CancellationToken ct = default);

    Task DeleteTemplateAsync(Guid templateId, CancellationToken ct = default);
}
