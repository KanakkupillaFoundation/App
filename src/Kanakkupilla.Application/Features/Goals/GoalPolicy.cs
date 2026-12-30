using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services;

internal static class GoalPolicy
{
    private const decimal MaximumAmount = 999_999_999_999_999.99m;

    public static string NormalizeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var normalized = name.Trim();
        if (normalized.Length > 100)
            throw new ArgumentException("Goal name must be 100 characters or fewer.", nameof(name));
        return normalized;
    }

    public static string? NormalizeIconKey(string? iconKey)
    {
        if (string.IsNullOrWhiteSpace(iconKey))
            return null;

        var normalized = iconKey.Trim();
        if (normalized.Length > 50)
            throw new ArgumentException("Goal icon key must be 50 characters or fewer.", nameof(iconKey));
        return normalized;
    }

    public static void ValidateAmounts(decimal targetAmount, decimal manualSavedAmount)
    {
        ValidateMoney(targetAmount, nameof(targetAmount), requirePositive: true);
        ValidateMoney(manualSavedAmount, nameof(manualSavedAmount), requirePositive: false);
    }

    public static void ValidateDateRange(DateOnly startDate, DateOnly? targetDate)
    {
        if (targetDate.HasValue && targetDate.Value < startDate)
            throw new ArgumentException("Goal target date cannot precede its start date.", nameof(targetDate));
    }

    public static GoalRevision CreateRevision(
        Goal goal,
        int sequence,
        GoalRevisionKind kind,
        DateOnly effectiveDate,
        DateTime recordedAtUtc)
        => new()
        {
            Id = Guid.NewGuid(),
            GoalId = goal.Id,
            UserId = goal.UserId,
            Sequence = sequence,
            RevisionKind = kind,
            Name = goal.Name,
            TargetAmount = goal.TargetAmount,
            ManualSavedAmount = goal.ManualSavedAmount,
            Currency = goal.Currency,
            StartDate = goal.StartDate,
            TargetDate = goal.TargetDate,
            IconKey = goal.IconKey,
            IsArchived = goal.IsArchived,
            EffectiveFromDate = effectiveDate,
            RecordedAtUtc = recordedAtUtc,
        };

    private static void ValidateMoney(decimal amount, string parameterName, bool requirePositive)
    {
        if (requirePositive ? amount <= 0m : amount < 0m)
            throw new ArgumentOutOfRangeException(
                parameterName,
                requirePositive ? "Goal target must be positive." : "Manual goal progress cannot be negative.");
        if (amount > MaximumAmount)
            throw new ArgumentOutOfRangeException(parameterName, "Goal amount is too large.");
        if (decimal.Round(amount, 2, MidpointRounding.AwayFromZero) != amount)
            throw new ArgumentException("Goal amounts support at most two decimal places.", parameterName);
    }
}
