namespace Kanakkupilla.Domain.Enums;

/// <summary>
/// Local alert categories generated without server or AI dependencies.
/// </summary>
public enum AlertType
{
    EmiDue = 0,
    SubscriptionDue = 1,
    LowBalance = 2,
    BudgetRisk = 3,
    GoalRisk = 4,
    SetupIncomplete = 5,
    HighBalance = 6,
}
