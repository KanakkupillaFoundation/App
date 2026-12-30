namespace Kanakkupilla.Domain.Enums;

/// <summary>
/// Direction of a financial transaction.
/// </summary>
public enum TransactionType
{
    /// <summary>Money going out (expense).</summary>
    Expense = 0,

    /// <summary>Money coming in (income, refund, gift received).</summary>
    Income = 1,

    /// <summary>Money moved between own accounts (not income/expense).</summary>
    Transfer = 2,

    /// <summary>Money contributed to an investment instrument (not household spending).</summary>
    Investment = 3,
}
