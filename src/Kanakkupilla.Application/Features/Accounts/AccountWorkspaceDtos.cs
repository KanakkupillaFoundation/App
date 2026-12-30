using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public sealed record AccountWorkspaceDto(
    Currency PreferredCurrency,
    decimal? ActiveTotalInPreferredCurrency,
    IReadOnlyList<Currency> MissingExchangeRates,
    int ActiveAccountCount,
    int ArchivedAccountCount,
    IReadOnlyList<AccountWorkspaceGroupDto> Groups,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null)
{
    public bool IsActiveTotalComplete => ActiveTotalInPreferredCurrency.HasValue;
}

public sealed record AccountWorkspaceGroupDto(
    AccountWorkspaceGroup Group,
    string DisplayName,
    decimal? ActiveTotalInPreferredCurrency,
    IReadOnlyList<Currency> MissingExchangeRates,
    IReadOnlyList<AccountWorkspaceAccountDto> Accounts)
{
    public bool IsActiveTotalComplete => ActiveTotalInPreferredCurrency.HasValue;
}

public sealed record AccountWorkspaceAccountDto(
    Guid Id,
    string Name,
    AccountType AccountType,
    Currency Currency,
    decimal CurrentBalance,
    decimal? PreferredCurrencyBalance,
    string? IconKey,
    bool IsArchived,
    int SortOrder,
    AccountWorkspaceGroup Group,
    AccountReportRole ReportRole,
    decimal? MinimumBalanceThreshold,
    decimal? MaximumBalanceThreshold,
    AccountBalanceThresholdState ThresholdState,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null)
{
    public bool HasPreferredCurrencyBalance => PreferredCurrencyBalance.HasValue;
}

public sealed record AccountWorkspaceDetailDto(
    AccountWorkspaceAccountDto Account,
    Currency PreferredCurrency,
    AccountTrendRange Range,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal OpeningBalance,
    decimal ClosingBalance,
    decimal NetChange,
    decimal LowestBalance,
    decimal HighestBalance,
    int FutureDatedEntryCount,
    IReadOnlyList<AccountBalancePointDto> TrendPoints,
    IReadOnlyList<AccountActivityDto> RecentActivity,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record AccountBalancePointDto(
    DateOnly Date,
    decimal Balance);

public sealed record AccountActivityDto(
    Guid TransactionId,
    DateOnly TransactionDate,
    TransactionType TransactionType,
    string Category,
    string CategoryDisplayName,
    string? Note,
    decimal SignedMovement,
    Currency Currency,
    bool IsOpeningBalance,
    bool IsReversal,
    bool IsReplacement,
    bool IsCorrected,
    bool IsVoided,
    string? CorrectionReason,
    string? TransferAccountName,
    bool IsStatementImported,
    string? StatementReference);
