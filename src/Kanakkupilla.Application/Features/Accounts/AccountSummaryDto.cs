using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

/// <summary>
/// Lightweight account summary for dashboard and account lists.
/// </summary>
public record AccountSummaryDto(
    Guid Id,
    string Name,
    AccountType AccountType,
    Currency Currency,
    decimal CurrentBalance,
    string? IconKey,
    bool IsArchived,
    int SortOrder);

