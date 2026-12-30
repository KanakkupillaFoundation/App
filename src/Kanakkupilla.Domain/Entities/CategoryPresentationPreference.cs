using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Profile-scoped display and search metadata over one immutable accounting category key.
/// </summary>
public sealed class CategoryPresentationPreference
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public TransactionType TransactionType { get; set; }
    public string CanonicalCategoryKey { get; set; } = string.Empty;
    public string? DisplayNameOverride { get; set; }
    public string GroupKey { get; set; } = string.Empty;
    public string IconKey { get; set; } = string.Empty;
    public string ColorHex { get; set; } = string.Empty;
    public bool IsVisible { get; set; } = true;
    public SpendingNature Nature { get; set; }
    public string SearchAliasesJson { get; set; } = "[]";
    public int SortOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public User User { get; set; } = null!;
}
