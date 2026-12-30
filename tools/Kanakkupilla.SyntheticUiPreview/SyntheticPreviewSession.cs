using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.SyntheticUiPreview;

/// <summary>A fresh session always starts from seed; no normal App container is constructed.</summary>
public sealed class SyntheticPreviewSession
{
    private readonly AppWorkLifetime _work = new();
    private readonly AppShutdownCoordinator _shutdown;
    public SyntheticFinanceAdapter Finance { get; }
    public SyntheticPreviewNavigation Navigation { get; }
    public TransactionListViewModel Transactions { get; }
    public AddEditTransactionViewModel Expense { get; }
    public bool IsQuiescent => _shutdown.IsQuiescent;
    public Task? ActualRetirementTask => _shutdown.ActualRetirementTask;

    public SyntheticPreviewSession(ILocalizationService localization, TimeProvider? clock = null,
        Action? retirePresentation = null, ITransactionService? transactions = null)
    {
        try
        {
            clock ??= TimeProvider.System;
            Finance = new(clock);
            var transactionService = transactions ?? Finance;
            Navigation = new(_work);
            Transactions = new(Navigation, transactionService, localization, clock);
            Expense = new(Navigation, transactionService, Finance, Finance, clock, _work);
            Navigation.SetScreens(Transactions, Expense);
            _shutdown = new(_work, retirePresentation is null ? [] : [retirePresentation], Navigation.RetireAsync,
                () => { _work.Dispose(); return Task.CompletedTask; });
        }
        catch (Exception first)
        {
            // No navigation starts in construction; the original empty lifetime can retire here.
            try { _work.Dispose(); }
            catch (Exception cleanup) { throw new AggregateException(first, cleanup); }
            throw;
        }
    }

    public void Start() => Navigation.NavigateTo(Transactions);
    // SAME cached original coordinator task; never included in the lifetime it drains.
    public Task CloseAsync() => _shutdown.CloseAsync();
}
