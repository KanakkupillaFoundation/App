namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Pre-generated financial tip for daily display on the onboarding screen.
/// Uses int Id (sequential from seed data) and is not user-specific.
/// Max lengths enforced via Fluent API in FinancialTipConfiguration.
/// </summary>
public sealed class FinancialTip
{
    public int Id { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public bool IsShown { get; set; }
    public DateOnly? ShownDate { get; set; }
}
