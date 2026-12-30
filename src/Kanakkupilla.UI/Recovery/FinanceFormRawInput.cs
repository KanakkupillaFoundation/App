using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.Recovery;

/// <summary>Product raw editor copy only; no parsed request, live receiver or admission.</summary>
public sealed class FinanceFormRawInput
{
    public FinanceFormRawInput(FinanceMainRawInput main, IReadOnlyList<FinanceRowRawInput> rows)
    {
        ArgumentNullException.ThrowIfNull(main);
        ArgumentNullException.ThrowIfNull(rows);
        Main = main;
        var copy = new FinanceRowRawInput[rows.Count];
        for (var i = 0; i < copy.Length; i++)
            copy[i] = rows[i] ?? throw new ArgumentException("A raw row is missing.", nameof(rows));
        Rows = Array.AsReadOnly(copy);
    }
    public FinanceMainRawInput Main { get; }
    public IReadOnlyList<FinanceRowRawInput> Rows { get; }
    public override string ToString() => "FinanceFormRawInput (raw values withheld)";
}

public sealed record FinanceMainRawInput(
    string FeatureId,
    Guid? EditingItemId,
    Currency EditingCurrency,
    Frequency EditingIncomeFrequency,
    Guid? EditingOwnerId,
    Guid? EditingAccountId,
    Guid? EditingSourceAccountId,
    int? EditingExpectedDayOfMonth,
    DateOnly? EditingStartDate,
    DateOnly? EditingEndDate,
    int? ExistingLoanRemainingMonths,
    string NameText,
    string CategoryText,
    string AmountText,
    string GrossAmountText,
    string TaxWithheldAmountText,
    string EveryNMonthsText,
    string InstrumentNameText,
    string ExpectedReturnText,
    string DueDayText,
    string OutstandingAmountText,
    string RemainingMonthsText,
    string AnnualInterestRateText,
    string PriceChangeReasonText,
    Frequency? SelectedIncomeFrequency,
    Frequency? SelectedScheduleFrequency,
    Guid? SelectedAccountId,
    Currency? SelectedAccountCurrency,
    Guid? SelectedSourceAccountId,
    InvestmentInstrumentType? SelectedInvestmentInstrument,
    SavingInstrumentType? SelectedSavingInstrument,
    Guid? SelectedGoalId,
    Guid? SelectedAssetId,
    bool IsEditing,
    bool IsEssential,
    bool IsAutoRenewing,
    bool HasTrial,
    bool HasEndDate,
    DateTimeOffset StartDate,
    DateTimeOffset EndDate,
    DateTimeOffset NextBillingDate,
    DateTimeOffset TrialEndDate,
    DateTimeOffset PriceChangeEffectiveDate)
{
    public override string ToString() => "FinanceMainRawInput (raw values withheld)";
}

public sealed record FinanceRowRawInput(
    Guid? Id,
    bool IsActive,
    bool IsSubscriptionCanceled,
    DateOnly? ContributionOccurrenceDate,
    DateOnly? ScheduleOccurrenceDate,
    DateOnly? SubscriptionRenewalOccurrenceDate,
    DateOnly? SubscriptionCancellationDate,
    DateOnly? LoanPaymentOccurrenceDate,
    bool IsDeleteConfirmationVisible,
    bool IsSubscriptionCancellationConfirmationVisible,
    bool IsSubscriptionRenewalConfirmationVisible,
    bool IsLoanPaymentConfirmationVisible,
    bool IsLoanPrepaymentEditorVisible,
    bool IsLoanRateEditorVisible,
    bool IsLoanClosureConfirmationVisible,
    bool IsLoanReopenConfirmationVisible,
    string LoanPrepaymentAmountText,
    string LoanPrepaymentNoteText,
    string LoanNewAnnualRateText,
    string LoanRateReasonText,
    string LoanClosureReasonText,
    LoanPrepaymentStrategy? SelectedLoanPrepaymentStrategy,
    LoanRateChangeStrategy? SelectedLoanRateChangeStrategy,
    DateTimeOffset LoanActionDate)
{
    public override string ToString() => "FinanceRowRawInput (raw values withheld)";
}
