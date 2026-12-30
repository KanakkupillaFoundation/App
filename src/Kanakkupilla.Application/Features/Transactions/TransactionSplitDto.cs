namespace Kanakkupilla.Application.DTOs;

public sealed record TransactionSplitInput(string Category, decimal Amount);

public sealed record TransactionSplitDto(
    Guid Id,
    string Category,
    string CategoryDisplayName,
    decimal Amount,
    int SortOrder);
