using System.Globalization;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class FinancialEditorDecimalRoundtripTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public async Task ThresholdSaveWithoutEditing_PreservesExactNativeValues(string cultureName)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            var accountId = Guid.NewGuid();
            const decimal minimum = -250.1234567890123456789012m;
            const decimal maximum = 2000.5678901234567890123456m;
            var account = new AccountWorkspaceAccountDto(
                accountId, "Current account", AccountType.Current, Currency.EUR,
                900m, 81000m, null, false, 0, AccountWorkspaceGroup.Everyday,
                AccountReportRole.LiquidAsset, minimum, maximum,
                AccountBalanceThresholdState.WithinRange);
            var detail = new AccountWorkspaceDetailDto(
                account, Currency.INR, AccountTrendRange.NinetyDays,
                new DateOnly(2026, 7, 1), new DateOnly(2026, 10, 1),
                1000m, 900m, -100m, 900m, 1000m, 0,
                [new AccountBalancePointDto(new DateOnly(2026, 10, 1), 900m)], []);
            var saves = new List<(Guid AccountId, decimal? Minimum, decimal? Maximum)>();
            var service = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, args) => method.Name switch
            {
                nameof(IAccountWorkspaceService.GetDetailAsync) => Task.FromResult<AccountWorkspaceDetailDto?>(detail),
                nameof(IAccountWorkspaceService.SaveThresholdsAsync) => RecordThresholds(args!),
                _ => throw new NotSupportedException(method.Name),
            });
            Task RecordThresholds(object?[] args)
            {
                saves.Add(((Guid)args[0]!, (decimal?)args[1], (decimal?)args[2]));
                return Task.CompletedTask;
            }
            var navigation = RecordingServiceProxy.Create<INavigationService>((method, _) =>
                throw new NotSupportedException(method.Name));
            var viewModel = new AccountWorkspaceDetailViewModel(service, navigation);
            await viewModel.ConfigureAndLoadAsync(accountId);

            await viewModel.SaveThresholdsCommand.ExecuteAsync(null);

            Assert.Equal((accountId, (decimal?)minimum, (decimal?)maximum), Assert.Single(saves));
            Assert.Equal(CurrencyFormatter.Format(900m, Currency.EUR), viewModel.CurrentBalanceText);
            Assert.Equal(900m, Assert.Single(viewModel.TrendBalances));
            Assert.Equal(minimum, detail.Account.MinimumBalanceThreshold);
            Assert.Equal(maximum, detail.Account.MaximumBalanceThreshold);
            Assert.Equal("Local balance thresholds saved.", viewModel.ThresholdStatusText);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public async Task AssetDetailsSaveWithoutEditing_PreservesCompleteFractionalOwnership(string cultureName)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            var assetId = Guid.NewGuid();
            var memberId = Guid.NewGuid();
            const decimal primaryShare = 33.33333333333333333333333333m;
            const decimal memberShare = 66.66666666666666666666666667m;
            var detail = new AssetDetailDto(assetId, "Family home", AssetCategory.RealEstate,
                "Shared title", false,
                [
                    new AssetOwnershipDto(Guid.NewGuid(), null, "Primary profile", primaryShare),
                    new AssetOwnershipDto(Guid.NewGuid(), memberId, "Co-owner", memberShare),
                ], []);
            var saves = new List<(Guid AssetId, UpdateAssetDto Input)>();
            var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) => method.Name switch
            {
                nameof(IBalanceSheetService.GetAssetAsync) => Task.FromResult<AssetDetailDto?>(detail),
                nameof(IBalanceSheetService.UpdateAssetAsync) => RecordDetails(args!),
                _ => throw new NotSupportedException(method.Name),
            });
            Task RecordDetails(object?[] args)
            {
                saves.Add(((Guid)args[0]!, (UpdateAssetDto)args[1]!));
                return Task.CompletedTask;
            }
            var changed = new List<Guid?>();
            var viewModel = new AssetEditorViewModel(service, SetupWithMember(memberId), id =>
            {
                changed.Add(id);
                return Task.CompletedTask;
            });
            await viewModel.LoadOwnerChoicesAsync();
            await viewModel.LoadAsync(assetId);

            await viewModel.SaveCommand.ExecuteAsync(null);

            var save = Assert.Single(saves);
            Assert.Equal(assetId, save.AssetId);
            Assert.Equal(detail.Name, save.Input.Name);
            Assert.Equal(detail.Category, save.Input.Category);
            Assert.Equal(detail.Notes, save.Input.Notes);
            Assert.Collection(save.Input.Ownerships,
                primary => Assert.Equal(new AssetOwnershipInputDto(null, primaryShare), primary),
                member => Assert.Equal(new AssetOwnershipInputDto(memberId, memberShare), member));
            Assert.Equal(100m, save.Input.Ownerships.Sum(owner => owner.SharePercentage));
            Assert.Equal(assetId, Assert.Single(changed));
            Assert.Equal(primaryShare, detail.Ownerships[0].SharePercentage);
            Assert.Equal(memberShare, detail.Ownerships[1].SharePercentage);
            Assert.Equal("Saved locally.", viewModel.StatusText);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData("en-US", "1234.5678901234567890123456")]
    [InlineData("de-DE", "1234.5678901234567890123456")]
    [InlineData("fr-FR", "1234.5678901234567890123456")]
    [InlineData("en-US", "0.000001")]
    [InlineData("de-DE", "0.000001")]
    [InlineData("fr-FR", "0.000001")]
    public async Task ValuationCorrectionWithoutEditing_AppendsExactOriginalEvidence(string cultureName, string amountText)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            var assetId = Guid.NewGuid();
            var amount = decimal.Parse(amountText, CultureInfo.InvariantCulture);
            var original = new AssetValuationDto(Guid.NewGuid(), amount, Currency.USD,
                new DateOnly(2026, 9, 30), AssetValuationMethod.ProfessionalAppraisal,
                "Local appraisal", ValuationConfidence.High, "Original evidence", null,
                new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc), false);
            var detail = new AssetDetailDto(assetId, "Equipment", AssetCategory.Other,
                null, false,
                [new AssetOwnershipDto(Guid.NewGuid(), null, "Primary profile", 100m)], [original]);
            var appends = new List<(Guid AssetId, AssetValuationInputDto Input, Guid? Supersedes)>();
            var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) => method.Name switch
            {
                nameof(IBalanceSheetService.GetAssetAsync) => Task.FromResult<AssetDetailDto?>(detail),
                nameof(IBalanceSheetService.RecordValuationAsync) => RecordValuation(args!),
                _ => throw new NotSupportedException(method.Name),
            });
            Task<Guid> RecordValuation(object?[] args)
            {
                appends.Add(((Guid)args[0]!, (AssetValuationInputDto)args[1]!, (Guid?)args[2]));
                return Task.FromResult(Guid.NewGuid());
            }
            var changed = new List<Guid?>();
            var viewModel = new AssetEditorViewModel(service, SetupWithMember(Guid.NewGuid()), id =>
            {
                changed.Add(id);
                return Task.CompletedTask;
            });
            await viewModel.LoadAsync(assetId);
            viewModel.SelectedValuation = Assert.Single(viewModel.Valuations);
            viewModel.BeginCorrectionCommand.Execute(null);

            await viewModel.RecordValuationCommand.ExecuteAsync(null);

            var append = Assert.Single(appends);
            Assert.Equal(assetId, append.AssetId);
            Assert.Equal(original.Id, append.Supersedes);
            Assert.Equal(new AssetValuationInputDto(amount, original.Currency, original.AsOfDate,
                original.Method, original.Source, original.Confidence, original.Notes), append.Input);
            Assert.Equal(assetId, Assert.Single(changed));
            Assert.Same(original, Assert.Single(detail.Valuations));
            Assert.False(original.IsSuperseded);
            Assert.Null(original.SupersedesSnapshotId);
            Assert.Equal(amount, Assert.Single(viewModel.Valuations).Amount);
            Assert.Equal("Valuation appended to local history.", viewModel.StatusText);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public async Task LiabilitySaveWithoutEditing_PreservesExactPrincipalRateAndLinks(string cultureName)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            var liabilityId = Guid.NewGuid();
            var assetId = Guid.NewGuid();
            var loanId = Guid.NewGuid();
            const decimal principal = 1234.5678901234567890123456m;
            const decimal annualRate = 12.34567890123456789m;
            var original = new LiabilitySummaryDto(liabilityId, "Mortgage", LiabilityCategory.Mortgage,
                principal, Currency.GBP, annualRate, assetId, "Home", loanId, "Local terms", false);
            var saves = new List<(Guid LiabilityId, SaveLiabilityDto Input)>();
            var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) =>
            {
                Assert.Equal(nameof(IBalanceSheetService.UpdateLiabilityAsync), method.Name);
                saves.Add(((Guid)args![0]!, (SaveLiabilityDto)args![1]!));
                return Task.CompletedTask;
            });
            var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
                throw new NotSupportedException(method.Name));
            var changed = new List<Guid?>();
            var viewModel = new LiabilityEditorViewModel(service, plan, id =>
            {
                changed.Add(id);
                return Task.CompletedTask;
            });
            viewModel.AssetChoices.Add(new AssetLinkChoice(assetId, "Home"));
            viewModel.LoanChoices.Add(new LoanLinkChoice(loanId, "Mortgage EMI"));
            viewModel.Load(original);

            await viewModel.SaveCommand.ExecuteAsync(null);

            var save = Assert.Single(saves);
            Assert.Equal(liabilityId, save.LiabilityId);
            Assert.Equal(new SaveLiabilityDto(original.Name, original.Category, principal,
                original.Currency, annualRate, assetId, loanId, original.Notes), save.Input);
            Assert.Equal(liabilityId, Assert.Single(changed));
            Assert.Equal(principal, original.OutstandingAmount);
            Assert.Equal(annualRate, original.AnnualInterestRate);
            Assert.Equal("Saved locally.", viewModel.StatusText);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData("en-US", "100.006", "80.009", "1200.0049", "5.255", "3.125")]
    [InlineData("de-DE", "100,006", "80,009", "1200,0049", "5,255", "3,125")]
    [InlineData("fr-FR", "100,006", "80,009", "1200,0049", "5,255", "3,125")]
    public void Worksheet_UsesRecordedPrecisionAndNativeDecimalAssumptions(
        string cultureName, string debt, string repair, string afterRepair, string carrying, string afterRepairCarrying)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
        try
        {
            var viewModel = new AssetDecisionViewModel();
            viewModel.Load("Equipment", AssetCategory.Other, 1000.004m, Currency.INR);
            viewModel.DebtPayoffText = debt;
            viewModel.SellingCostsText = "10";
            viewModel.RepairCostText = repair;
            viewModel.ValueAfterRepairText = afterRepair;
            viewModel.MonthlyCarryingCostText = carrying;
            viewModel.MonthlyCarryingCostAfterRepairText = afterRepairCarrying;
            viewModel.HoldMonthsText = "2";

            viewModel.AnalyzeCommand.Execute(null);

            Assert.True(viewModel.HasResults);
            Assert.Collection(viewModel.Results,
                sell => Assert.Equal("₹890.00", sell.Value),
                hold => Assert.Equal("₹889.49", hold.Value),
                repairSell => Assert.Equal("₹1,009.99", repairSell.Value),
                repairHold => Assert.Equal("₹1,013.74", repairHold.Value),
                valueChange => Assert.Equal("₹119.99", valueChange.Value),
                monthlyChange => Assert.Equal("₹2.13", monthlyChange.Value));
            Assert.Contains("No option is ranked or recommended", viewModel.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData("-0,01", "5", "non-negative outstanding amount")]
    [InlineData("100,50", "-0,01", "annual interest rate from 0 to 100")]
    [InlineData("100,50", "100,0001", "annual interest rate from 0 to 100")]
    public async Task LiabilityNativeDecimalInput_StillEnforcesFinancialBounds(
        string principalText, string rateText, string expectedError)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var writes = 0;
            var service = RecordingServiceProxy.Create<IBalanceSheetService>((_, _) =>
            {
                writes++;
                return Task.FromResult(Guid.NewGuid());
            });
            var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
                throw new NotSupportedException(method.Name));
            var viewModel = new LiabilityEditorViewModel(service, plan, _ => Task.CompletedTask);
            viewModel.BeginCreate();
            viewModel.OutstandingAmountText = principalText;
            viewModel.AnnualInterestRateText = rateText;

            await viewModel.SaveCommand.ExecuteAsync(null);

            Assert.Equal(0, writes);
            Assert.Contains(expectedError, viewModel.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    private static IWorkbookSetupService SetupWithMember(Guid memberId)
        => RecordingServiceProxy.Create<IWorkbookSetupService>((method, _) => method.Name switch
        {
            nameof(IWorkbookSetupService.GetMembersAsync) => Task.FromResult<IReadOnlyList<HouseholdMemberDto>>(
                [new HouseholdMemberDto(memberId, "Co-owner", 0)]),
            _ => throw new NotSupportedException(method.Name),
        });
}
