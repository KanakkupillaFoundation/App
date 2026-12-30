using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class ExchangeRateEditorViewModelTests
{
    [Fact]
    public async Task SaveCommand_RequiresSourceProvenanceBeforeMutation()
    {
        var service = new RecordingWorkbookSetupService();
        var callbackCount = 0;
        var viewModel = new ExchangeRateEditorViewModel(service, () =>
        {
            callbackCount++;
            return Task.CompletedTask;
        })
        {
            RateToInrText = "83.25",
            ProvenanceNotes = " ",
        };

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(0, service.UpsertCalls);
        Assert.Equal(0, callbackCount);
        Assert.Contains("source", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SaveCommand_PersistsSelectedManualRateAndRefreshesSnapshot()
    {
        var service = new RecordingWorkbookSetupService();
        var callbackCount = 0;
        var viewModel = new ExchangeRateEditorViewModel(service, () =>
        {
            callbackCount++;
            return Task.CompletedTask;
        })
        {
            SelectedCurrency = null,
        };
        viewModel.SelectedCurrency = viewModel.CurrencyChoices.Single(choice => choice.Value == Currency.EUR);
        viewModel.RateToInrText = "90.75";
        viewModel.ProvenanceNotes = "ECB reference converted to INR";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(1, service.UpsertCalls);
        Assert.Equal(Currency.EUR, service.LastSaved!.Currency);
        Assert.Equal(90.75m, service.LastSaved.RateToInr);
        Assert.Equal("ECB reference converted to INR", service.LastSaved.Notes);
        Assert.Equal(1, callbackCount);
        Assert.Contains(viewModel.Rates, rate => rate.Currency == Currency.EUR);
        Assert.Equal("Rate saved locally.", viewModel.StatusText);
    }

    private sealed class RecordingWorkbookSetupService : IWorkbookSetupService
    {
        private readonly List<ExchangeRateDto> _rates = [];

        public int UpsertCalls { get; private set; }
        public ExchangeRateSetupDto? LastSaved { get; private set; }

        public Task<IReadOnlyList<HouseholdMemberDto>> GetMembersAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<HouseholdMemberDto>>([]);

        public Task AddMemberAsync(HouseholdMemberSetupDto member, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<ExchangeRateDto>> GetExchangeRatesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ExchangeRateDto>>(_rates.ToList());

        public Task UpsertExchangeRateAsync(ExchangeRateSetupDto rate, CancellationToken ct = default)
        {
            UpsertCalls++;
            LastSaved = rate;
            _rates.RemoveAll(existing => existing.Currency == rate.Currency);
            _rates.Add(new ExchangeRateDto(
                Guid.NewGuid(),
                rate.Currency,
                rate.RateToInr,
                rate.Notes,
                new DateTime(2026, 7, 19, 8, 30, 0, DateTimeKind.Utc)));
            return Task.CompletedTask;
        }
    }
}
