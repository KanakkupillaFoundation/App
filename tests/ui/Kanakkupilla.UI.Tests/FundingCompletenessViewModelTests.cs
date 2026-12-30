using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class FundingCompletenessViewModelTests : IAsyncLifetime
{
    // Each existing fixture implements IAsyncLifetime and supplies this SAME receiver to its VMs.
    // New held-task cases release and join their original tasks in their own finally blocks.
    private readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime _work = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var failures = new List<Exception>();
        var drain = _work.CloseAdmission();
        try { await _work.RequestStop(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await drain; }
        catch (Exception failure) { failures.Add(failure); }
        try { _work.Dispose(); }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original fixture work retirement failed.", failures);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1250)]
    public async Task IncompleteFundingRow_SuppressesPartialAmountsAndFundingAdvice(int partialTopUp)
    {
        var funding = new AccountFundingRowDto(Guid.NewGuid(), "Mixed currency account",
            123456m, 98765m, 24691m, partialTopUp, false, [Currency.EUR]);
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) => method.Name switch
        {
            nameof(IPhaseOnePlanService.GetPlanSummaryAsync) => Task.FromResult(
                new PlanSummaryDto(0m, 0m, 0m, 0, 0, 0, [], IsCurrencyComplete: true)),
            nameof(IPhaseOnePlanService.GetAccountFundingAsync) =>
                Task.FromResult<IReadOnlyList<AccountFundingRowDto>>([funding]),
            _ => throw new NotSupportedException(method.Name),
        });
        var viewModel = new FinanceFeatureViewModel(FeatureIds.AccountFunding, null!, plan, null!, _work);

        await viewModel.OnNavigatedToAsync();

        var row = Assert.Single(viewModel.Rows);
        Assert.Equal("Unavailable", row.Amount);
        Assert.Equal("Manual rate needed: EUR to INR", row.Subtitle);
        Assert.True(viewModel.IsCurrencyWarningVisible);
        Assert.DoesNotContain("123", row.Subtitle);
        Assert.DoesNotContain("Planned inflow", row.Amount);
        Assert.DoesNotContain("Planned top-up", row.Amount);
    }
}
