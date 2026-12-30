using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Tests.DTOs;

public class DailyTipDtoTests
{
    [Fact]
    public void Record_CanBeCreated_WithAllProperties()
    {
        var dto = new DailyTipDto(
            Id: 1,
            Category: "saving",
            CategoryDisplayName: "Savings",
            Title: "Save More",
            Content: "Try to save 20% of income.",
            GradientStart: "#1B5E3B",
            GradientEnd: "#4CAF50",
            IconKey: "IconSaving");

        Assert.Equal(1, dto.Id);
        Assert.Equal("saving", dto.Category);
        Assert.Equal("Savings", dto.CategoryDisplayName);
        Assert.Equal("Save More", dto.Title);
        Assert.Equal("Try to save 20% of income.", dto.Content);
        Assert.Equal("#1B5E3B", dto.GradientStart);
        Assert.Equal("#4CAF50", dto.GradientEnd);
        Assert.Equal("IconSaving", dto.IconKey);
    }

    [Fact]
    public void Record_SupportsValueEquality()
    {
        var dto1 = new DailyTipDto(1, "a", "A", "T", "C", "#000", "#FFF", "Icon");
        var dto2 = new DailyTipDto(1, "a", "A", "T", "C", "#000", "#FFF", "Icon");

        Assert.Equal(dto1, dto2);
    }

    [Fact]
    public void Record_DifferentValues_AreNotEqual()
    {
        var dto1 = new DailyTipDto(1, "a", "A", "T", "C", "#000", "#FFF", "Icon");
        var dto2 = new DailyTipDto(2, "a", "A", "T", "C", "#000", "#FFF", "Icon");

        Assert.NotEqual(dto1, dto2);
    }
}

