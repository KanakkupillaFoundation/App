namespace Kanakkupilla.Domain.Enums;

/// <summary>Destination instrument selected for a recurring saving plan.</summary>
public enum SavingInstrumentType
{
    SavingsAccount = 0,
    RecurringDeposit = 1,
    FixedDeposit = 2,
    CashReserve = 3,
    Other = 4,
}
