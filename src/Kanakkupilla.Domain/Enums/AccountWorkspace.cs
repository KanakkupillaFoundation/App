namespace Kanakkupilla.Domain.Enums;

public enum AccountWorkspaceGroup
{
    Everyday = 0,
    Credit = 1,
    Deposits = 2,
}

public enum AccountReportRole
{
    LiquidAsset = 0,
    CreditLiability = 1,
    SavingsAsset = 2,
}

public enum AccountBalanceThresholdState
{
    Disabled = 0,
    WithinRange = 1,
    BelowMinimum = 2,
    AboveMaximum = 3,
}

public enum AccountTrendRange
{
    ThirtyDays = 0,
    NinetyDays = 1,
    TwelveMonths = 2,
    All = 3,
}
