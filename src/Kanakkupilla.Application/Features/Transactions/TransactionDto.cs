using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

/// <summary>
/// Full transaction detail for transaction lists and edit screens.
/// </summary>
public record TransactionDto(
    Guid Id,
    Guid AccountId,
    string AccountName,
    decimal Amount,
    Currency Currency,
    TransactionType TransactionType,
    string Category,
    string CategoryDisplayName,
    string? Note,
    DateOnly TransactionDate,
    IReadOnlyList<string> Tags,
    bool IsRecurring,
    Guid? TransferToAccountId = null,
    string? TransferToAccountName = null,
    bool IsOpeningBalance = false,
    bool IsContribution = false,
    bool IsSubscriptionRenewal = false,
    bool IsLoanPayment = false,
    bool IsReversal = false,
    bool IsReplacement = false,
    bool IsCorrected = false,
    bool IsVoided = false,
    string? CorrectionReason = null,
    DateTime? CorrectionRecordedAtUtc = null,
    IReadOnlyList<TransactionSplitDto>? SplitAllocations = null,
    bool IsStatementImported = false,
    string? StatementReference = null)
{
    public bool IsActiveRecord => !IsReversal && !IsCorrected && !IsVoided;

    public decimal SignedAmount => IsReversal ? -Amount : Amount;

    public IReadOnlyList<TransactionSplitDto> Splits => SplitAllocations ?? [];

    public bool IsSplit => Splits.Count > 0;
}
