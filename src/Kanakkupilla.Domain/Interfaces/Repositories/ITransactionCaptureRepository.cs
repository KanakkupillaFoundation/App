using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Interfaces.Repositories;

public interface ITransactionCaptureRepository
{
    Task<TransactionCaptureDefault?> GetDefaultAsync(
        Guid userId,
        TransactionType transactionType,
        CancellationToken ct = default);

    Task<IReadOnlyList<TransactionCaptureTemplate>> GetTemplatesAsync(
        Guid userId,
        CancellationToken ct = default);

    Task<bool> TemplateNameExistsAsync(
        Guid userId,
        string normalizedName,
        CancellationToken ct = default);

    Task UpsertDefaultAsync(TransactionCaptureDefault captureDefault, CancellationToken ct = default);
    Task AddTemplateAsync(TransactionCaptureTemplate template, CancellationToken ct = default);
    Task DeleteTemplateAsync(Guid userId, Guid templateId, CancellationToken ct = default);
    Task ClearAsync(Guid userId, CancellationToken ct = default);
}
