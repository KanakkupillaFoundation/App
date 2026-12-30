using Kanakkupilla.Domain.Entities;

namespace Kanakkupilla.Domain.Tests.Entities;

public class FinancialTipTests
{
    [Fact]
    public void NewTip_HasDefaultValues()
    {
        var tip = new FinancialTip();

        Assert.Equal(0, tip.Id);
        Assert.Equal(string.Empty, tip.Category);
        Assert.Equal(string.Empty, tip.Title);
        Assert.Equal(string.Empty, tip.Content);
        Assert.False(tip.IsShown);
        Assert.Null(tip.ShownDate);
    }

    [Fact]
    public void Tip_CanSetAllProperties()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var tip = new FinancialTip
        {
            Id = 42,
            Category = "Savings",
            Title = "Save 20% of income",
            Content = "A good rule of thumb is to save at least 20% of your monthly income.",
            IsShown = true,
            ShownDate = today
        };

        Assert.Equal(42, tip.Id);
        Assert.Equal("Savings", tip.Category);
        Assert.Equal("Save 20% of income", tip.Title);
        Assert.Equal("A good rule of thumb is to save at least 20% of your monthly income.", tip.Content);
        Assert.True(tip.IsShown);
        Assert.Equal(today, tip.ShownDate);
    }

    // Max length constraints are enforced via Fluent API (FinancialTipConfiguration)
    // and tested at the infrastructure layer (FinancialTipRepositoryTests).
}
