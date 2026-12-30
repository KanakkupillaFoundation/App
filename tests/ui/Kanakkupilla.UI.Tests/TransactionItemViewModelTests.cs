using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class TransactionItemViewModelTests
{
    [Theory]
    [InlineData(true, false, false, false, false)]
    [InlineData(false, true, false, false, false)]
    [InlineData(false, false, true, false, false)]
    [InlineData(false, false, false, true, false)]
    [InlineData(false, false, false, false, true)]
    public void CanModify_ReflectsImmutableLedgerEvidence(
        bool isOpeningBalance,
        bool isContribution,
        bool isSubscriptionRenewal,
        bool isLoanPayment,
        bool expectedCanModify)
    {
        var item = new TransactionItemViewModel
        {
            IsOpeningBalance = isOpeningBalance,
            IsContribution = isContribution,
            IsSubscriptionRenewal = isSubscriptionRenewal,
            IsLoanPayment = isLoanPayment,
        };

        Assert.Equal(expectedCanModify, item.CanModify);
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    public void CanModify_RejectsInactiveCorrectionEvidence(
        bool isReversal,
        bool isCorrected,
        bool isVoided,
        bool expectedCanModify)
    {
        var item = new TransactionItemViewModel
        {
            IsReversal = isReversal,
            IsCorrected = isCorrected,
            IsVoided = isVoided,
        };

        Assert.Equal(expectedCanModify, item.CanModify);
        Assert.True(item.HasCorrectionStatus);
    }
}
