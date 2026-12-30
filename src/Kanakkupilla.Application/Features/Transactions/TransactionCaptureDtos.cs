using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public sealed record TransactionCaptureDefaultDto(
    TransactionType TransactionType,
    Guid AccountId,
    string Category,
    Guid? TransferToAccountId);

public sealed record TransactionCaptureTemplateDto(
    Guid Id,
    string Name,
    decimal Amount,
    TransactionType TransactionType,
    Guid AccountId,
    string AccountName,
    Currency Currency,
    string Category,
    string CategoryDisplayName,
    Guid? TransferToAccountId,
    string? TransferToAccountName,
    bool IsAvailable,
    string? UnavailableReason);

public sealed record TransactionCaptureStateDto(
    IReadOnlyList<TransactionCaptureDefaultDto> Defaults,
    IReadOnlyList<TransactionCaptureTemplateDto> Templates);
