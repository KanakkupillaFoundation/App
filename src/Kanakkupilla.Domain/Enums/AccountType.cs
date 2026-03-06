namespace Kanakkupilla.Domain.Enums;

/// <summary>
/// Types of financial accounts.
/// Covers common Indian banking products and informal savings.
/// </summary>
public enum AccountType
{
    /// <summary>Savings bank account (SB a/c — most common in India).</summary>
    Savings = 0,

    /// <summary>Current/checking account for business transactions.</summary>
    Current = 1,

    /// <summary>Physical cash on hand.</summary>
    Cash = 2,

    /// <summary>Credit card account (tracks outstanding balance).</summary>
    CreditCard = 3,

    /// <summary>UPI-linked wallet (Paytm, PhonePe, Google Pay, etc.).</summary>
    Wallet = 4,

    /// <summary>Fixed deposit (FD) — locked savings with guaranteed return.</summary>
    FixedDeposit = 5,

    /// <summary>Recurring deposit (RD) — monthly fixed savings.</summary>
    RecurringDeposit = 6,

    /// <summary>Post office savings / PPF / NSC.</summary>
    PostOffice = 7,

    /// <summary>Chit fund — traditional Indian rotating savings group.</summary>
    ChitFund = 8,
}

