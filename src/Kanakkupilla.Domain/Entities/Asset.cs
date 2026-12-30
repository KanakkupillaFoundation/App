using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A non-cash household asset. Its value is derived from append-only valuation snapshots.
/// </summary>
public sealed class Asset
{
    private Asset() { }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public AssetCategory Category { get; private set; }
    public string? Notes { get; private set; }
    public bool IsArchived { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? LastModifiedAtUtc { get; private set; }

    public User User { get; private set; } = null!;
    public ICollection<AssetOwnership> Ownerships { get; private set; } = new List<AssetOwnership>();
    public ICollection<AssetValuationSnapshot> Valuations { get; private set; } = new List<AssetValuationSnapshot>();
    public ICollection<Liability> SecuredLiabilities { get; private set; } = new List<Liability>();

    public static Asset Create(
        Guid userId,
        string name,
        AssetCategory category,
        string? notes,
        DateTime createdAtUtc)
    {
        if (userId == Guid.Empty) throw new ArgumentException("A user is required.", nameof(userId));
        ValidateCategory(category);

        return new Asset
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = NormalizeRequired(name, 100, nameof(name)),
            Category = category,
            Notes = NormalizeOptional(notes, 500, nameof(notes)),
            CreatedAtUtc = EnsureUtc(createdAtUtc),
        };
    }

    public void UpdateDetails(
        string name,
        AssetCategory category,
        string? notes,
        DateTime modifiedAtUtc)
    {
        ValidateCategory(category);
        Name = NormalizeRequired(name, 100, nameof(name));
        Category = category;
        Notes = NormalizeOptional(notes, 500, nameof(notes));
        LastModifiedAtUtc = EnsureUtc(modifiedAtUtc);
    }

    public void Archive(DateTime modifiedAtUtc)
    {
        IsArchived = true;
        LastModifiedAtUtc = EnsureUtc(modifiedAtUtc);
    }

    private static void ValidateCategory(AssetCategory category)
    {
        if (!Enum.IsDefined(category))
            throw new ArgumentOutOfRangeException(nameof(category), category, "Unknown asset category.");
    }

    private static string NormalizeRequired(string value, int maximumLength, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
            throw new ArgumentException($"Value cannot exceed {maximumLength} characters.", parameterName);
        return normalized;
    }

    private static string? NormalizeOptional(string? value, int maximumLength, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
            throw new ArgumentException($"Value cannot exceed {maximumLength} characters.", parameterName);
        return normalized;
    }

    private static DateTime EnsureUtc(DateTime value)
        => value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
}
