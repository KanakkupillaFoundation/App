using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.ValueObjects;

namespace Kanakkupilla.Domain.Tests.ValueObjects;

public class MoneyTests
{
    [Fact]
    public void Constructor_DefaultCurrency_IsInr()
    {
        var money = new Money(100m);
        Assert.Equal(Currency.INR, money.Currency);
        Assert.Equal(100m, money.Amount);
    }

    [Fact]
    public void Zero_IsInrWithZeroAmount()
    {
        Assert.Equal(0m, Money.Zero.Amount);
        Assert.Equal(Currency.INR, Money.Zero.Currency);
        Assert.True(Money.Zero.IsZero);
    }

    [Fact]
    public void Inr_CreatesInrMoney()
    {
        var money = Money.Inr(500m);
        Assert.Equal(500m, money.Amount);
        Assert.Equal(Currency.INR, money.Currency);
    }

    [Fact]
    public void Abs_ReturnsAbsoluteValue()
    {
        var negative = new Money(-250m);
        var result = negative.Abs();
        Assert.Equal(250m, result.Amount);
    }

    [Fact]
    public void Negate_ReturnsNegatedValue()
    {
        var positive = Money.Inr(100m);
        var result = positive.Negate();
        Assert.Equal(-100m, result.Amount);
    }

    [Theory]
    [InlineData(100, true, false, false)]
    [InlineData(-50, false, false, true)]
    [InlineData(0, false, true, false)]
    public void IsPositive_IsZero_IsNegative(decimal amount, bool isPositive, bool isZero, bool isNegative)
    {
        var money = new Money(amount);
        Assert.Equal(isPositive, money.IsPositive);
        Assert.Equal(isZero, money.IsZero);
        Assert.Equal(isNegative, money.IsNegative);
    }

    [Fact]
    public void Addition_SameCurrency_Works()
    {
        var a = Money.Inr(100m);
        var b = Money.Inr(200m);
        var result = a + b;
        Assert.Equal(300m, result.Amount);
    }

    [Fact]
    public void Subtraction_SameCurrency_Works()
    {
        var a = Money.Inr(500m);
        var b = Money.Inr(200m);
        var result = a - b;
        Assert.Equal(300m, result.Amount);
    }

    [Fact]
    public void Multiplication_ByFactor_Works()
    {
        var money = Money.Inr(100m);
        Assert.Equal(250m, (money * 2.5m).Amount);
        Assert.Equal(250m, (2.5m * money).Amount);
    }

    [Fact]
    public void ComparisonOperators_SameCurrency_Work()
    {
        var small = Money.Inr(100m);
        var large = Money.Inr(500m);

        Assert.True(large > small);
        Assert.True(small < large);
        Assert.True(large >= small);
        Assert.True(small <= large);
        Assert.True(small >= Money.Inr(100m));
        Assert.True(small <= Money.Inr(100m));
    }

    [Fact]
    public void CompareTo_SameCurrency_ReturnsCorrectOrder()
    {
        var a = Money.Inr(100m);
        var b = Money.Inr(200m);
        Assert.True(a.CompareTo(b) < 0);
        Assert.True(b.CompareTo(a) > 0);
        Assert.Equal(0, a.CompareTo(Money.Inr(100m)));
    }

    [Fact]
    public void DifferentCurrency_ThrowsOnArithmetic()
    {
        var inr = Money.Inr(100m);
        var usd = new Money(100m, Currency.USD);

        Assert.Throws<InvalidOperationException>(() => inr + usd);
        Assert.Throws<InvalidOperationException>(() => inr - usd);
        Assert.Throws<InvalidOperationException>(() => _ = inr > usd);
        Assert.Throws<InvalidOperationException>(() => inr.CompareTo(usd));
    }

    [Fact]
    public void Equality_RecordStruct_WorksByValue()
    {
        var a = Money.Inr(100m);
        var b = Money.Inr(100m);
        Assert.Equal(a, b);
        Assert.True(a == b);
    }

    [Fact]
    public void ToString_FormatsCorrectly()
    {
        var money = Money.Inr(1234.56m);
        Assert.Equal("1,234.56 INR", money.ToString());
    }
}

