using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public sealed record StatementImportRequest(
    Guid AccountId,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    decimal OpeningBalance,
    decimal ClosingBalance);

public enum StatementImportPreviewResolution
{
    ImportNew,
    MatchExisting,
    SkipDuplicate,
    Conflict,
}

public enum StatementImportSourceFormat
{
    KanakkupillaCsv,
    OfxSgml,
    OfxXml,
}

public sealed record StatementImportRowPreviewDto(
    int RowNumber,
    string SourceReference,
    DateOnly TransactionDate,
    TransactionType TransactionType,
    decimal Amount,
    Currency Currency,
    string Category,
    string? Note,
    IReadOnlyList<string> Tags,
    decimal? RunningBalance,
    StatementImportPreviewResolution Resolution,
    Guid? MatchedTransactionId,
    string ResolutionMessage);

public sealed record StatementImportPreviewDto(
    Guid PreviewId,
    string SourceFileName,
    string ContentSha256,
    string SchemaVersion,
    Guid AccountId,
    string AccountName,
    Currency Currency,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    decimal StatementOpeningBalance,
    decimal StatementClosingBalance,
    decimal StatementCredits,
    decimal StatementDebits,
    decimal LedgerOpeningBalance,
    decimal ProjectedLedgerClosingBalance,
    IReadOnlyList<StatementImportRowPreviewDto> Rows,
    IReadOnlyList<string> Errors,
    bool IsPreviouslyImported)
{
    public StatementImportSourceFormat SourceFormat { get; init; } = StatementImportSourceFormat.KanakkupillaCsv;
    public string? SourceAccountDisplay { get; init; }
    public bool UsesFallbackCategories { get; init; }

    public decimal OpeningDifference => LedgerOpeningBalance - StatementOpeningBalance;
    public decimal ClosingDifference => ProjectedLedgerClosingBalance - StatementClosingBalance;
    public int ImportCount => Rows.Count(row => row.Resolution == StatementImportPreviewResolution.ImportNew);
    public int MatchCount => Rows.Count(row => row.Resolution == StatementImportPreviewResolution.MatchExisting);
    public int DuplicateCount => Rows.Count(row => row.Resolution == StatementImportPreviewResolution.SkipDuplicate);
    public int ConflictCount => Rows.Count(row => row.Resolution == StatementImportPreviewResolution.Conflict);
    public bool CanCommit =>
        !IsPreviouslyImported &&
        Errors.Count == 0 &&
        Rows.Count > 0 &&
        ConflictCount == 0 &&
        OpeningDifference == 0m &&
        ClosingDifference == 0m;
}

public sealed record StatementImportResultDto(
    Guid StatementImportId,
    int ImportedCount,
    int MatchedCount,
    int DuplicateCount,
    decimal ClosingBalance,
    Currency Currency,
    DateTime ImportedAtUtc);
