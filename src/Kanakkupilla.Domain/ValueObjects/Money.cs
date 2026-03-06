using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.ValueObjects;

/// <summary>
/// Immutable value object representing a monetary amount with currency.
/// Uses <see cref="decimal"/> for exact arithmetic (no floating-point rounding errors).
/// Default currency is INR.
/// </summary>
public readonly record struct Money : IComparable<Money>
{
    /// <summary>The monetary amount. Positive = credit, negative = debit.</summary>
    public decimal Amount { get; }

    /// <summary>ISO 4217 currency. Defaults to <see cref="Currency.INR"/>.</summary>
    public Currency Currency { get; }

    public Money(decimal amount, Currency currency = Currency.INR)
    {
        Amount = amount;
        Currency = currency;
    }

    /// <summary>Zero INR — useful as a default/identity value.</summary>
    public static readonly Money Zero = new(0m, Currency.INR);

    /// <summary>Creates a Money value in INR.</summary>
    public static Money Inr(decimal amount) => new(amount, Currency.INR);

    /// <summary>Returns the absolute (non-negative) value.</summary>
    public Money Abs() => new(Math.Abs(Amount), Currency);

    /// <summary>Returns the negated value.</summary>
    public Money Negate() => new(-Amount, Currency);

    /// <summary>True if <see cref="Amount"/> is zero.</summary>
    public bool IsZero => Amount == 0m;

    /// <summary>True if <see cref="Amount"/> is greater than zero.</summary>
    public bool IsPositive => Amount > 0m;

    /// <summary>True if <see cref="Amount"/> is less than zero.</summary>
    public bool IsNegative => Amount < 0m;

    public static Money operator +(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount + right.Amount, left.Currency);
    }

    public static Money operator -(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount - right.Amount, left.Currency);
    }

    public static Money operator *(Money money, decimal factor)
        => new(money.Amount * factor, money.Currency);

    public static Money operator *(decimal factor, Money money)
        => money * factor;

    public static bool operator >(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return left.Amount > right.Amount;
    }

    public static bool operator <(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return left.Amount < right.Amount;
    }

    public static bool operator >=(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return left.Amount >= right.Amount;
    }

    public static bool operator <=(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return left.Amount <= right.Amount;
    }

    public int CompareTo(Money other)
    {
        EnsureSameCurrency(this, other);
        return Amount.CompareTo(other.Amount);
    }

    public override string ToString() => $"{Amount:N2} {Currency}";

    private static void EnsureSameCurrency(Money left, Money right)
    {
        if (left.Currency != right.Currency)
            throw new InvalidOperationException(
                $"Cannot operate on different currencies: {left.Currency} and {right.Currency}. Convert first.");
    }
}

