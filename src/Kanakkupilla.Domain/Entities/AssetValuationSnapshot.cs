using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// An immutable point-in-time asset valuation. Corrections append a new snapshot that
/// references the superseded record; historical records are never edited or deleted.
/// </summary>
public sealed class AssetValuationSnapshot
{
    private AssetValuationSnapshot() { }

    public Guid Id { get; private set; }
    public Guid AssetId { get; private set; }
    public decimal Amount { get; private set; }
    public Currency Currency { get; private set; }
    public DateOnly AsOfDate { get; private set; }
    public AssetValuationMethod Method { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public ValuationConfidence Confidence { get; private set; }
    public string? Notes { get; private set; }
    public Guid? SupersedesSnapshotId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public Asset Asset { get; private set; } = null!;
    public AssetValuationSnapshot? SupersedesSnapshot { get; private set; }

    public static AssetValuationSnapshot Create(
        Guid assetId,
        decimal amount,
        Currency currency,
        DateOnly asOfDate,
        AssetValuationMethod method,
        string source,
        ValuationConfidence confidence,
        string? notes,
        Guid? supersedesSnapshotId,
        DateTime createdAtUtc)
    {
        if (assetId == Guid.Empty) throw new ArgumentException("An asset is required.", nameof(assetId));
        if (amount < 0m) throw new ArgumentOutOfRangeException(nameof(amount), "A valuation cannot be negative.");
        if (!Enum.IsDefined(currency)) throw new ArgumentOutOfRangeException(nameof(currency));
        if (!Enum.IsDefined(method)) throw new ArgumentOutOfRangeException(nameof(method));
        if (!Enum.IsDefined(confidence)) throw new ArgumentOutOfRangeException(nameof(confidence));
        if (supersedesSnapshotId == Guid.Empty)
            throw new ArgumentException("A superseded snapshot identifier cannot be empty.", nameof(supersedesSnapshotId));

        return new AssetValuationSnapshot
        {
            Id = Guid.NewGuid(),
            AssetId = assetId,
            Amount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero),
            Currency = currency,
            AsOfDate = asOfDate,
            Method = method,
            Source = NormalizeRequired(source, 160, nameof(source)),
            Confidence = confidence,
            Notes = NormalizeOptional(notes, 500, nameof(notes)),
            SupersedesSnapshotId = supersedesSnapshotId,
            CreatedAtUtc = createdAtUtc.Kind == DateTimeKind.Utc ? createdAtUtc : createdAtUtc.ToUniversalTime(),
        };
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
}
