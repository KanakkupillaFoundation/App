using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class BalanceSheetPresentationOwnershipTests
{
    [Fact]
    public async Task ParentDeparture_InvalidatesPendingChildOwnersAndClearsPrivateDrafts()
    {
        var owners = Pending<IReadOnlyList<HouseholdMemberDto>>();
        CancellationToken readToken = default;
        var setup = RecordingServiceProxy.Create<IWorkbookSetupService>((method, args) =>
        {
            Assert.Equal(nameof(IWorkbookSetupService.GetMembersAsync), method.Name);
            readToken = (CancellationToken)args![0]!;
            return owners.Task;
        });
        var parent = new BalanceSheetViewModel(null!, setup, null!);
        parent.AssetEditor.BeginCreate();
        parent.AssetEditor.Name = "Private home";
        parent.AssetEditor.ValuationAmountText = "987654";
        parent.LiabilityEditor.Name = "Private loan";
        parent.LiabilityEditor.Notes = "Private debt note";
        parent.ExchangeRateEditor.ProvenanceNotes = "Private rate source";
        var read = parent.AssetEditor.LoadOwnerChoicesAsync();

        await parent.OnNavigatedFromAsync();
        owners.SetResult([new HouseholdMemberDto(Guid.NewGuid(), "Old owner", 0)]);
        await read.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(readToken.IsCancellationRequested);
        Assert.Empty(parent.AssetEditor.OwnerChoices);
        Assert.Empty(parent.AssetEditor.Ownerships);
        Assert.Empty(parent.AssetEditor.Valuations);
        Assert.Equal(string.Empty, parent.AssetEditor.Name);
        Assert.Equal(string.Empty, parent.AssetEditor.ValuationAmountText);
        Assert.Equal(string.Empty, parent.AssetEditor.DecisionWorksheet.AssetName);
        Assert.Equal(string.Empty, parent.LiabilityEditor.Name);
        Assert.Equal(string.Empty, parent.LiabilityEditor.Notes);
        Assert.Empty(parent.LiabilityEditor.LoanChoices);
        Assert.Equal(string.Empty, parent.ExchangeRateEditor.ProvenanceNotes);
        Assert.Empty(parent.ExchangeRateEditor.Rates);
    }

    [Fact]
    public async Task ReturningParent_QueuesFreshSnapshotAndRejectsPreviousVisitResult()
    {
        var old = Pending<BalanceSheetSnapshotDto>();
        var requests = new List<CancellationToken>();
        var currentAsset = Guid.NewGuid();
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) => method.Name switch
        {
            nameof(IBalanceSheetService.GetSnapshotAsync) => SnapshotRequest((CancellationToken)args![0]!),
            nameof(IBalanceSheetService.GetAssetAsync) => Task.FromResult<AssetDetailDto?>(Detail((Guid)args![0]!, "Current asset")),
            _ => throw new NotSupportedException(method.Name),
        });
        Task<BalanceSheetSnapshotDto> SnapshotRequest(CancellationToken token)
        {
            // The fake deliberately ignores cancellation to exercise publication ownership.
            requests.Add(token);
            return requests.Count == 1 ? old.Task : Task.FromResult(Snapshot(currentAsset, "Current asset"));
        }
        var parent = new BalanceSheetViewModel(service, EmptySetup(), EmptyPlan());
        var firstVisit = parent.OnNavigatedToAsync();
        Assert.True(parent.IsLoading);
        await parent.OnNavigatedFromAsync();
        var returningVisit = parent.OnNavigatedToAsync();
        old.SetResult(Snapshot(Guid.NewGuid(), "Old asset"));
        await Task.WhenAll(firstVisit, returningVisit).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(2, requests.Count);
        Assert.True(requests[0].IsCancellationRequested);
        Assert.False(requests[1].IsCancellationRequested);
        Assert.Equal("Current asset", Assert.Single(parent.Assets).Name);
        Assert.Equal("Current asset", parent.AssetEditor.Name);
        Assert.False(parent.IsLoading);
    }

    [Fact]
    public async Task RefreshPending_UserSelectsAnotherAsset_PreservesNewSelectionAndDraft()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var refresh = Pending<BalanceSheetSnapshotDto>();
        var snapshots = 0;
        var detailReads = 0;
        var snapshot = BalanceSheetSnapshotDto.Empty(Currency.INR) with
        {
            Assets = [Summary(a, "Asset A"), Summary(b, "Asset B")],
        };
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) => method.Name switch
        {
            nameof(IBalanceSheetService.GetSnapshotAsync) => ++snapshots == 1 ? Task.FromResult(snapshot) : refresh.Task,
            nameof(IBalanceSheetService.GetAssetAsync) => ReadDetail((Guid)args![0]!),
            _ => throw new NotSupportedException(method.Name),
        });
        Task<AssetDetailDto?> ReadDetail(Guid id)
        {
            detailReads++;
            return Task.FromResult<AssetDetailDto?>(Detail(id, id == a ? "Asset A" : "Asset B"));
        }
        var parent = new BalanceSheetViewModel(service, EmptySetup(), EmptyPlan());
        await parent.OnNavigatedToAsync();
        var pendingRefresh = parent.RefreshCommand.ExecuteAsync(null);
        parent.SelectedAsset = parent.Assets.Single(row => row.Id == b);
        parent.AssetEditor.Name = "B unsaved draft";
        refresh.SetResult(snapshot);
        await pendingRefresh.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(b, parent.SelectedAsset!.Id);
        Assert.Equal("B unsaved draft", parent.AssetEditor.Name);
        Assert.Equal(2, detailReads);
    }

    [Fact]
    public async Task RefreshPending_BeginCreate_PreservesNewAssetDraft()
    {
        var refresh = Pending<BalanceSheetSnapshotDto>();
        var snapshots = 0;
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, _) =>
            method.Name == nameof(IBalanceSheetService.GetSnapshotAsync)
                ? ++snapshots == 1 ? Task.FromResult(BalanceSheetSnapshotDto.Empty(Currency.INR)) : refresh.Task
                : throw new NotSupportedException(method.Name));
        var parent = new BalanceSheetViewModel(service, EmptySetup(), EmptyPlan());
        await parent.OnNavigatedToAsync();
        var read = parent.RefreshCommand.ExecuteAsync(null);
        parent.NewAssetCommand.Execute(null);
        parent.AssetEditor.Name = "New private draft";
        refresh.SetResult(Snapshot(Guid.NewGuid(), "Existing asset"));
        await read.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Null(parent.SelectedAsset);
        Assert.True(parent.AssetEditor.IsNew);
        Assert.Equal("New private draft", parent.AssetEditor.Name);
    }

    [Fact]
    public async Task RefreshPending_ChangedRateDraftIsNotReplacedByAutomaticMissingCurrencySelection()
    {
        var refresh = Pending<BalanceSheetSnapshotDto>();
        var snapshots = 0;
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, _) =>
            method.Name == nameof(IBalanceSheetService.GetSnapshotAsync)
                ? ++snapshots == 1 ? Task.FromResult(BalanceSheetSnapshotDto.Empty(Currency.INR)) : refresh.Task
                : throw new NotSupportedException(method.Name));
        var parent = new BalanceSheetViewModel(service, EmptySetup(), EmptyPlan());
        await parent.OnNavigatedToAsync();
        var read = parent.RefreshCommand.ExecuteAsync(null);
        parent.ExchangeRateEditor.SelectedCurrency = parent.ExchangeRateEditor.CurrencyChoices.Single(choice => choice.Value == Currency.EUR);
        parent.ExchangeRateEditor.RateToInrText = "99";
        parent.ExchangeRateEditor.ProvenanceNotes = "New source draft";
        refresh.SetResult(BalanceSheetSnapshotDto.Empty(Currency.INR) with { IsComplete = false, MissingExchangeRates = [Currency.USD] });
        await read.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(Currency.EUR, parent.ExchangeRateEditor.SelectedCurrency!.Value);
        Assert.Equal("99", parent.ExchangeRateEditor.RateToInrText);
        Assert.Equal("New source draft", parent.ExchangeRateEditor.ProvenanceNotes);
    }

    [Fact]
    public async Task AssetSaveSelectionChanged_CapturesOriginalInputAndCannotClearNewerBusyState()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var writes = new List<(Guid Id, UpdateAssetDto Input)>();
        var first = Pending<bool>();
        var second = Pending<bool>();
        var callbacks = new List<Guid?>();
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) => method.Name switch
        {
            nameof(IBalanceSheetService.GetAssetAsync) => Task.FromResult<AssetDetailDto?>(Detail((Guid)args![0]!, "Loaded asset")),
            nameof(IBalanceSheetService.UpdateAssetAsync) => Write((Guid)args![0]!, (UpdateAssetDto)args[1]!),
            _ => throw new NotSupportedException(method.Name),
        });
        Task Write(Guid id, UpdateAssetDto input)
        {
            writes.Add((id, input));
            return writes.Count == 1 ? first.Task : second.Task;
        }
        var editor = new AssetEditorViewModel(service, EmptySetup(), id =>
        {
            callbacks.Add(id);
            return Task.CompletedTask;
        });
        await editor.LoadOwnerChoicesAsync();
        await editor.LoadAsync(a);
        editor.Name = "Requested A";
        var oldSave = editor.SaveCommand.ExecuteAsync(null);
        await editor.LoadAsync(b);
        editor.Name = "Requested B";
        var currentSave = editor.SaveCommand.ExecuteAsync(null);
        first.SetResult(true);
        await oldSave.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(editor.IsSaving);
        Assert.Empty(callbacks);
        Assert.Equal(a, writes[0].Id);
        Assert.Equal("Requested A", writes[0].Input.Name);
        Assert.Equal(string.Empty, editor.StatusText);
        second.SetResult(true);
        await currentSave.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(b, Assert.Single(callbacks));
        Assert.Equal("Requested B", editor.Name);
        Assert.False(editor.IsSaving);
    }

    [Fact]
    public async Task AssetValuationDeparture_AllowsRecordedWriteButSuppressesCallbackAndPrivateState()
    {
        var pending = Pending<Guid>();
        var id = Guid.NewGuid();
        Guid? recordedId = null;
        AssetValuationInputDto? recordedInput = null;
        var callbacks = 0;
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) => method.Name switch
        {
            nameof(IBalanceSheetService.GetAssetAsync) => Task.FromResult<AssetDetailDto?>(Detail(id, "Private asset")),
            nameof(IBalanceSheetService.RecordValuationAsync) => Record(args!),
            _ => throw new NotSupportedException(method.Name),
        });
        Task<Guid> Record(object?[] args)
        {
            recordedId = (Guid)args[0]!;
            recordedInput = (AssetValuationInputDto)args[1]!;
            return pending.Task;
        }
        var editor = new AssetEditorViewModel(service, EmptySetup(), _ =>
        {
            callbacks++;
            return Task.CompletedTask;
        });
        await editor.LoadAsync(id);
        editor.ValuationAmountText = "1234";
        editor.ValuationNotes = "Submitted private valuation";
        var write = editor.RecordValuationCommand.ExecuteAsync(null);
        await editor.OnNavigatedFromAsync();
        pending.SetResult(Guid.NewGuid());
        await write.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(id, recordedId);
        Assert.Equal(1234m, recordedInput!.Amount);
        Assert.Equal("Submitted private valuation", recordedInput.Notes);
        Assert.Equal(0, callbacks);
        Assert.Equal(string.Empty, editor.ValuationNotes);
        Assert.Equal(string.Empty, editor.StatusText);
        Assert.False(editor.IsSaving);
    }

    [Fact]
    public async Task LiabilitySaveSelectionChanged_CapturesOriginalTargetAndPreservesNewDraft()
    {
        var pending = Pending<bool>();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        Guid? writtenId = null;
        SaveLiabilityDto? writtenInput = null;
        var callbacks = 0;
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) =>
        {
            Assert.Equal(nameof(IBalanceSheetService.UpdateLiabilityAsync), method.Name);
            writtenId = (Guid)args![0]!;
            writtenInput = (SaveLiabilityDto)args[1]!;
            return pending.Task;
        });
        var editor = new LiabilityEditorViewModel(service, EmptyPlan(), _ =>
        {
            callbacks++;
            return Task.CompletedTask;
        });
        editor.Load(Liability(a, "Old debt"));
        editor.OutstandingAmountText = "42";
        var save = editor.SaveCommand.ExecuteAsync(null);
        editor.Load(Liability(b, "Current debt"));
        editor.Notes = "Current private draft";
        pending.SetResult(true);
        await save.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(a, writtenId);
        Assert.Equal(42m, writtenInput!.OutstandingAmount);
        Assert.Equal(0, callbacks);
        Assert.Equal("Current debt", editor.Name);
        Assert.Equal("Current private draft", editor.Notes);
        Assert.Equal(string.Empty, editor.StatusText);
    }

    [Fact]
    public async Task RateSaveCurrencyChanged_CapturesOriginalInputAndSkipsStaleRefreshAndCallback()
    {
        var pending = Pending<bool>();
        ExchangeRateSetupDto? input = null;
        var callbacks = 0;
        var service = RecordingServiceProxy.Create<IWorkbookSetupService>((method, args) =>
        {
            Assert.Equal(nameof(IWorkbookSetupService.UpsertExchangeRateAsync), method.Name);
            input = (ExchangeRateSetupDto)args![0]!;
            return pending.Task;
        });
        var editor = new ExchangeRateEditorViewModel(service, () =>
        {
            callbacks++;
            return Task.CompletedTask;
        });
        editor.SelectedCurrency = editor.CurrencyChoices.Single(choice => choice.Value == Currency.USD);
        editor.RateToInrText = "83";
        editor.ProvenanceNotes = "Submitted source";
        var save = editor.SaveCommand.ExecuteAsync(null);
        editor.SelectedCurrency = editor.CurrencyChoices.Single(choice => choice.Value == Currency.EUR);
        editor.RateToInrText = "99";
        editor.ProvenanceNotes = "Current source draft";
        pending.SetResult(true);
        await save.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(Currency.USD, input!.Currency);
        Assert.Equal(83m, input.RateToInr);
        Assert.Equal("Submitted source", input.Notes);
        Assert.Equal(0, callbacks);
        Assert.Equal(Currency.EUR, editor.SelectedCurrency!.Value);
        Assert.Equal("99", editor.RateToInrText);
        Assert.Equal("Current source draft", editor.ProvenanceNotes);
        Assert.Equal(string.Empty, editor.StatusText);
        Assert.False(editor.IsSaving);
    }

    [Fact]
    public async Task PendingRateRead_ParentDepartureCannotRestoreOldRatesOrProvenance()
    {
        var pending = Pending<IReadOnlyList<ExchangeRateDto>>();
        var service = RecordingServiceProxy.Create<IWorkbookSetupService>((method, _) =>
            method.Name == nameof(IWorkbookSetupService.GetExchangeRatesAsync)
                ? pending.Task : throw new NotSupportedException(method.Name));
        var parent = new BalanceSheetViewModel(null!, service, null!);
        var read = parent.ExchangeRateEditor.LoadAsync();
        await parent.OnNavigatedFromAsync();
        pending.SetResult([new ExchangeRateDto(Guid.NewGuid(), Currency.USD, 83m, "Old private source", DateTime.UtcNow)]);
        await read.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Empty(parent.ExchangeRateEditor.Rates);
        Assert.Null(parent.ExchangeRateEditor.SelectedCurrency);
        Assert.Equal(string.Empty, parent.ExchangeRateEditor.ProvenanceNotes);
        Assert.Equal(string.Empty, parent.ExchangeRateEditor.StatusText);
    }

    [Fact]
    public async Task PendingLoanChoiceRead_ParentDepartureCannotRestoreLoanNames()
    {
        var pending = Pending<IReadOnlyList<LoanEmiDto>>();
        var service = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
            method.Name == nameof(IPhaseOnePlanService.GetLoanEmisAsync)
                ? pending.Task : throw new NotSupportedException(method.Name));
        var parent = new BalanceSheetViewModel(null!, null!, service);
        var read = parent.LiabilityEditor.LoadLoanChoicesAsync();
        await parent.OnNavigatedFromAsync();
        pending.SetResult([new LoanEmiDto(Guid.NewGuid(), "Old private EMI", 100m, 10m, 10, 1, Currency.INR, true)]);
        await read.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Empty(parent.LiabilityEditor.LoanChoices);
        Assert.Null(parent.LiabilityEditor.SelectedLoan);
        Assert.Equal(string.Empty, parent.LiabilityEditor.StatusText);
    }

    [Fact]
    public async Task ReturningAssetEditor_QueuesCurrentSelectionAndRejectsOldPrivateDetail()
    {
        var old = Pending<AssetDetailDto?>();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var requests = new List<Guid>();
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) =>
        {
            Assert.Equal(nameof(IBalanceSheetService.GetAssetAsync), method.Name);
            var id = (Guid)args![0]!;
            requests.Add(id);
            return id == a ? old.Task : Task.FromResult<AssetDetailDto?>(Detail(b, "Current detail"));
        });
        var editor = new AssetEditorViewModel(service, EmptySetup(), _ => Task.CompletedTask);
        var firstRead = editor.LoadAsync(a);
        await editor.OnNavigatedFromAsync();
        await editor.OnNavigatedToAsync();
        var returningRead = editor.LoadAsync(b);
        old.SetResult(Detail(a, "Old private detail"));
        await Task.WhenAll(firstRead, returningRead).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal([a, b], requests);
        Assert.Equal("Current detail", editor.Name);
        Assert.Equal("Current detail", editor.DecisionWorksheet.AssetName);
        Assert.False(editor.IsLoading);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RateWriteFailure_IsContainedAndOnlyCurrentDraftReceivesMessage(bool departed, bool lifecycleCancellation)
    {
        var pending = Pending<bool>();
        var callbacks = 0;
        var setup = RecordingServiceProxy.Create<IWorkbookSetupService>((method, _) =>
            method.Name == nameof(IWorkbookSetupService.UpsertExchangeRateAsync)
                ? pending.Task : throw new NotSupportedException(method.Name));
        var editor = new ExchangeRateEditorViewModel(setup, () =>
        {
            callbacks++;
            return Task.CompletedTask;
        });
        editor.SelectedCurrency = editor.CurrencyChoices.Single(choice => choice.Value == Currency.USD);
        editor.RateToInrText = "83";
        editor.ProvenanceNotes = "Unsaved manual source";
        var write = editor.SaveCommand.ExecuteAsync(null);
        Assert.True(editor.IsSaving);
        if (departed) await editor.OnNavigatedFromAsync();
        var message = lifecycleCancellation
            ? "The local data lifecycle changed before this operation began. Reopen the screen and try again."
            : "The local rate store is unavailable.";
        pending.SetException(lifecycleCancellation
            ? new OperationCanceledException(message)
            : new IOException(message));
        await write.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(0, callbacks);
        Assert.False(editor.IsSaving);
        Assert.Empty(editor.Rates);
        Assert.Equal(departed ? string.Empty : message, editor.StatusText);
        Assert.Equal(departed ? string.Empty : "83", editor.RateToInrText);
        Assert.Equal(departed ? string.Empty : "Unsaved manual source", editor.ProvenanceNotes);
        if (departed) Assert.Null(editor.SelectedCurrency);
        else Assert.Equal(Currency.USD, editor.SelectedCurrency!.Value);
    }

    [Theory]
    [InlineData("save", false)]
    [InlineData("save", true)]
    [InlineData("valuation", false)]
    [InlineData("valuation", true)]
    [InlineData("archive", false)]
    [InlineData("archive", true)]
    public async Task AssetStorageFailure_PreservesCurrentDraftAndCannotPublishAfterDeparture(string operation, bool departed)
    {
        var pending = Pending<Guid>();
        var id = Guid.NewGuid();
        var callbacks = 0;
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, _) => method.Name switch
        {
            nameof(IBalanceSheetService.GetAssetAsync) => Task.FromResult<AssetDetailDto?>(Detail(id, "Loaded asset")),
            nameof(IBalanceSheetService.UpdateAssetAsync) or nameof(IBalanceSheetService.RecordValuationAsync) or
                nameof(IBalanceSheetService.ArchiveAssetAsync) => pending.Task,
            _ => throw new NotSupportedException(method.Name),
        });
        var editor = new AssetEditorViewModel(service, EmptySetup(), _ =>
        {
            callbacks++;
            return Task.CompletedTask;
        });
        await editor.LoadOwnerChoicesAsync();
        await editor.LoadAsync(id);
        editor.Name = "Unsaved asset name";
        editor.Notes = "Unsaved asset note";
        editor.ValuationAmountText = "4242";
        editor.ValuationNotes = "Unsaved valuation note";
        var write = operation switch
        {
            "save" => editor.SaveCommand.ExecuteAsync(null),
            "valuation" => editor.RecordValuationCommand.ExecuteAsync(null),
            "archive" => editor.ArchiveCommand.ExecuteAsync(null),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        Assert.True(editor.IsSaving);
        if (departed) await editor.OnNavigatedFromAsync();
        const string message = "The local asset store is unavailable.";
        pending.SetException(new IOException(message));
        await write.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(0, callbacks);
        Assert.False(editor.IsSaving);
        Assert.Equal(departed ? string.Empty : message, editor.StatusText);
        Assert.Equal(departed ? string.Empty : "Unsaved asset name", editor.Name);
        Assert.Equal(departed ? string.Empty : "Unsaved asset note", editor.Notes);
        Assert.Equal(departed ? string.Empty : "4242", editor.ValuationAmountText);
        Assert.Equal(departed ? string.Empty : "Unsaved valuation note", editor.ValuationNotes);
        if (departed) Assert.Empty(editor.Ownerships);
        else Assert.Single(editor.Ownerships);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LiabilityStorageFailure_IsContainedWithoutRefreshOrStaleDraftPublication(bool departed, bool archive)
    {
        var pending = Pending<bool>();
        var callbacks = 0;
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, _) => method.Name switch
        {
            nameof(IBalanceSheetService.UpdateLiabilityAsync) or nameof(IBalanceSheetService.ArchiveLiabilityAsync) => pending.Task,
            _ => throw new NotSupportedException(method.Name),
        });
        var editor = new LiabilityEditorViewModel(service, EmptyPlan(), _ =>
        {
            callbacks++;
            return Task.CompletedTask;
        });
        editor.Load(Liability(Guid.NewGuid(), "Loaded debt"));
        editor.OutstandingAmountText = "42";
        editor.Notes = "Unsaved debt note";
        var write = archive ? editor.ArchiveCommand.ExecuteAsync(null) : editor.SaveCommand.ExecuteAsync(null);
        Assert.True(editor.IsSaving);
        if (departed) await editor.OnNavigatedFromAsync();
        const string message = "The local liability store is unavailable.";
        pending.SetException(new IOException(message));
        await write.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(0, callbacks);
        Assert.False(editor.IsSaving);
        Assert.Equal(departed ? string.Empty : message, editor.StatusText);
        Assert.Equal(departed ? string.Empty : "Loaded debt", editor.Name);
        Assert.Equal(departed ? string.Empty : "42", editor.OutstandingAmountText);
        Assert.Equal(departed ? string.Empty : "Unsaved debt note", editor.Notes);
    }

    [Theory]
    [InlineData("asset-owners", false)]
    [InlineData("asset-owners", true)]
    [InlineData("asset-detail", false)]
    [InlineData("asset-detail", true)]
    [InlineData("liability-loans", false)]
    [InlineData("liability-loans", true)]
    [InlineData("rates", false)]
    [InlineData("rates", true)]
    public async Task EditorReadStorageFailure_IsContainedAndCannotPublishAfterParentDeparture(string operation, bool departed)
    {
        var owners = Pending<IReadOnlyList<HouseholdMemberDto>>();
        var detail = Pending<AssetDetailDto?>();
        var loans = Pending<IReadOnlyList<LoanEmiDto>>();
        var rates = Pending<IReadOnlyList<ExchangeRateDto>>();
        var setup = RecordingServiceProxy.Create<IWorkbookSetupService>((method, _) => method.Name switch
        {
            nameof(IWorkbookSetupService.GetMembersAsync) => owners.Task,
            nameof(IWorkbookSetupService.GetExchangeRatesAsync) => rates.Task,
            _ => throw new NotSupportedException(method.Name),
        });
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, _) =>
            method.Name == nameof(IBalanceSheetService.GetAssetAsync)
                ? detail.Task : throw new NotSupportedException(method.Name));
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
            method.Name == nameof(IPhaseOnePlanService.GetLoanEmisAsync)
                ? loans.Task : throw new NotSupportedException(method.Name));
        var parent = new BalanceSheetViewModel(service, setup, plan);
        var read = operation switch
        {
            "asset-owners" => parent.AssetEditor.LoadOwnerChoicesAsync(),
            "asset-detail" => parent.AssetEditor.LoadAsync(Guid.NewGuid()),
            "liability-loans" => parent.LiabilityEditor.LoadLoanChoicesAsync(),
            "rates" => parent.ExchangeRateEditor.LoadAsync(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        if (departed) await parent.OnNavigatedFromAsync();
        const string message = "The local editor store is unavailable.";
        var error = new IOException(message);
        switch (operation)
        {
            case "asset-owners": owners.SetException(error); break;
            case "asset-detail": detail.SetException(error); break;
            case "liability-loans": loans.SetException(error); break;
            case "rates": rates.SetException(error); break;
        }
        await read.WaitAsync(TimeSpan.FromSeconds(2));

        var status = operation switch
        {
            "asset-owners" or "asset-detail" => parent.AssetEditor.StatusText,
            "liability-loans" => parent.LiabilityEditor.StatusText,
            _ => parent.ExchangeRateEditor.StatusText,
        };
        Assert.Equal(departed ? string.Empty : message, status);
        Assert.Empty(parent.AssetEditor.OwnerChoices);
        Assert.Empty(parent.AssetEditor.Valuations);
        Assert.Empty(parent.ExchangeRateEditor.Rates);
        Assert.False(parent.AssetEditor.IsLoading);
        if (departed) Assert.Empty(parent.LiabilityEditor.LoanChoices);
    }


    [Theory]
    [InlineData("create", "valid")]
    [InlineData("create", "throw")]
    [InlineData("create", "leave")]
    [InlineData("create", "draft")]
    [InlineData("create", "new-write")]
    [InlineData("update", "valid")]
    [InlineData("update", "throw")]
    [InlineData("update", "leave")]
    [InlineData("update", "draft")]
    [InlineData("update", "new-write")]
    [InlineData("valuation", "valid")]
    [InlineData("valuation", "throw")]
    [InlineData("valuation", "leave")]
    [InlineData("valuation", "draft")]
    [InlineData("valuation", "new-write")]
    [InlineData("archive", "valid")]
    [InlineData("archive", "throw")]
    [InlineData("archive", "leave")]
    [InlineData("archive", "draft")]
    [InlineData("archive", "new-write")]
    public async Task AssetBusyCallback_OriginalOwnerIsRequiredBeforeEveryServiceBranch(string operation, string callbackMode)
    {
        var target = Guid.NewGuid();
        var nextTarget = Guid.NewGuid();
        var returnedId = Guid.NewGuid();
        var guidChild = Pending<Guid>();
        var voidChild = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? enteredChild = null, command = null, newer = null, read = null, departure = null;
        var writes = new List<(string Method, object?[] Arguments)>();
        var callbacks = new List<Guid?>();
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) =>
        {
            if (method.Name == nameof(IBalanceSheetService.GetAssetAsync))
                return Task.FromResult<AssetDetailDto?>(Detail((Guid)args![0]!, "Loaded asset"));
            writes.Add((method.Name, args!.ToArray()));
            enteredChild = method.Name is nameof(IBalanceSheetService.CreateAssetAsync)
                or nameof(IBalanceSheetService.RecordValuationAsync) ? guidChild.Task : voidChild.Task;
            return enteredChild;
        });
        var editor = new AssetEditorViewModel(service, EmptySetup(), id =>
        { callbacks.Add(id); return Task.CompletedTask; });
        await editor.LoadOwnerChoicesAsync();
        if (operation == "create") editor.BeginCreate();
        else await editor.LoadAsync(target);
        editor.Name = "Submitted asset";
        editor.Notes = "Submitted asset note";
        editor.ValuationAmountText = "1234";
        editor.ValuationNotes = "Submitted valuation note";
        editor.ValuationDate = new DateTimeOffset(2026, 9, 30, 0, 0, 0, TimeSpan.Zero);
        Func<Task> execute = operation switch
        {
            "create" or "update" => () => editor.SaveCommand.ExecuteAsync(null),
            "valuation" => () => editor.RecordValuationCommand.ExecuteAsync(null),
            "archive" => () => editor.ArchiveCommand.ExecuteAsync(null),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        var callbackFailure = new IOException("Original asset busy callback failed.");
        var armed = true;
        Exception? observation = null;
        System.ComponentModel.PropertyChangedEventHandler busy = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(editor.IsSaving) || !editor.IsSaving) return;
            armed = false;
            switch (callbackMode)
            {
                case "throw": throw callbackFailure;
                case "leave": departure = editor.OnNavigatedFromAsync(); break;
                case "draft":
                    read = editor.LoadAsync(nextTarget);
                    editor.Name = "New asset draft";
                    editor.Notes = "New asset note";
                    break;
                case "new-write":
                    editor.IsSaving = false;
                    newer = execute();
                    break;
            }
        };
        editor.PropertyChanged += busy;
        try
        {
            command = execute();
            Assert.False(armed); // The actual generated true-busy notification entered the callback.
            var enters = callbackMode is "valid" or "new-write";
            if (!enters)
            {
                await command;
                Assert.Empty(writes);
                Assert.Empty(callbacks);
                Assert.False(editor.IsSaving);
                if (callbackMode == "throw") Assert.Equal(callbackFailure.Message, editor.StatusText);
                if (callbackMode == "leave") Assert.Equal(string.Empty, editor.Name);
                if (callbackMode == "draft")
                {
                    Assert.Equal("New asset draft", editor.Name);
                    Assert.Equal("New asset note", editor.Notes);
                }
            }
            else
            {
                if (callbackMode == "new-write")
                {
                    await command;
                    Assert.NotNull(newer);
                    Assert.False(newer.IsCompleted);
                }
                Assert.True(editor.IsSaving);
                var write = Assert.Single(writes);
                Assert.NotNull(enteredChild);
                Assert.False(enteredChild.IsCompleted);
                Assert.Empty(callbacks);
                Assert.False(((CancellationToken)write.Arguments[^1]!).CanBeCanceled);
                switch (operation)
                {
                    case "create":
                        Assert.Equal(nameof(IBalanceSheetService.CreateAssetAsync), write.Method);
                        var create = Assert.IsType<CreateAssetDto>(write.Arguments[0]);
                        Assert.Equal("Submitted asset", create.Name);
                        Assert.Equal("Submitted asset note", create.Notes);
                        Assert.Equal(100m, Assert.Single(create.Ownerships).SharePercentage);
                        Assert.Equal(1234m, create.InitialValuation!.Amount);
                        break;
                    case "update":
                        Assert.Equal(nameof(IBalanceSheetService.UpdateAssetAsync), write.Method);
                        Assert.Equal(target, Assert.IsType<Guid>(write.Arguments[0]));
                        Assert.Equal("Submitted asset", Assert.IsType<UpdateAssetDto>(write.Arguments[1]).Name);
                        break;
                    case "valuation":
                        Assert.Equal(nameof(IBalanceSheetService.RecordValuationAsync), write.Method);
                        Assert.Equal(target, Assert.IsType<Guid>(write.Arguments[0]));
                        var value = Assert.IsType<AssetValuationInputDto>(write.Arguments[1]);
                        Assert.Equal(1234m, value.Amount);
                        Assert.Equal(new DateOnly(2026, 9, 30), value.AsOfDate);
                        Assert.Equal("Submitted valuation note", value.Notes);
                        Assert.Null(write.Arguments[2]);
                        break;
                    case "archive":
                        Assert.Equal(nameof(IBalanceSheetService.ArchiveAssetAsync), write.Method);
                        Assert.Equal(target, Assert.IsType<Guid>(write.Arguments[0]));
                        break;
                }
                guidChild.TrySetResult(returnedId);
                voidChild.TrySetResult();
                await (newer ?? command);
                Assert.False(editor.IsSaving);
                Assert.Equal(operation == "archive" ? (Guid?)null : operation == "create" ? returnedId : target,
                    Assert.Single(callbacks));
                Assert.Single(writes); // The superseded outer invocation never enters a duplicate effect.
            }
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            editor.PropertyChanged -= busy;
            guidChild.TrySetResult(returnedId);
            voidChild.TrySetResult();
            await SettleEditorCallbackTasksAsync(observation, enteredChild, command, newer, read, departure);
        }
    }

    [Theory]
    [InlineData("create", "valid")]
    [InlineData("create", "throw")]
    [InlineData("create", "leave")]
    [InlineData("create", "draft")]
    [InlineData("create", "new-write")]
    [InlineData("update", "valid")]
    [InlineData("update", "throw")]
    [InlineData("update", "leave")]
    [InlineData("update", "draft")]
    [InlineData("update", "new-write")]
    [InlineData("archive", "valid")]
    [InlineData("archive", "throw")]
    [InlineData("archive", "leave")]
    [InlineData("archive", "draft")]
    [InlineData("archive", "new-write")]
    public async Task LiabilityBusyCallback_OriginalOwnerIsRequiredBeforeEveryServiceBranch(string operation, string callbackMode)
    {
        var target = Guid.NewGuid();
        var nextTarget = Guid.NewGuid();
        var returnedId = Guid.NewGuid();
        var guidChild = Pending<Guid>();
        var voidChild = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? enteredChild = null, command = null, newer = null, departure = null;
        var writes = new List<(string Method, object?[] Arguments)>();
        var callbacks = new List<Guid?>();
        var service = RecordingServiceProxy.Create<IBalanceSheetService>((method, args) =>
        {
            writes.Add((method.Name, args!.ToArray()));
            enteredChild = method.Name == nameof(IBalanceSheetService.CreateLiabilityAsync)
                ? guidChild.Task : voidChild.Task;
            return enteredChild;
        });
        var editor = new LiabilityEditorViewModel(service, EmptyPlan(), id =>
        { callbacks.Add(id); return Task.CompletedTask; });
        if (operation == "create") editor.BeginCreate();
        else editor.Load(Liability(target, "Submitted debt"));
        editor.Name = "Submitted debt";
        editor.OutstandingAmountText = "42";
        editor.Notes = "Submitted debt note";
        Func<Task> execute = operation switch
        {
            "create" or "update" => () => editor.SaveCommand.ExecuteAsync(null),
            "archive" => () => editor.ArchiveCommand.ExecuteAsync(null),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        var callbackFailure = new IOException("Original liability busy callback failed.");
        var armed = true;
        Exception? observation = null;
        System.ComponentModel.PropertyChangedEventHandler busy = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(editor.IsSaving) || !editor.IsSaving) return;
            armed = false;
            switch (callbackMode)
            {
                case "throw": throw callbackFailure;
                case "leave": departure = editor.OnNavigatedFromAsync(); break;
                case "draft":
                    editor.Load(Liability(nextTarget, "New debt draft"));
                    editor.OutstandingAmountText = "99";
                    editor.Notes = "New debt note";
                    break;
                case "new-write":
                    editor.IsSaving = false;
                    newer = execute();
                    break;
            }
        };
        editor.PropertyChanged += busy;
        try
        {
            command = execute();
            Assert.False(armed);
            var enters = callbackMode is "valid" or "new-write";
            if (!enters)
            {
                await command;
                Assert.Empty(writes);
                Assert.Empty(callbacks);
                Assert.False(editor.IsSaving);
                if (callbackMode == "throw") Assert.Equal(callbackFailure.Message, editor.StatusText);
                if (callbackMode == "leave") Assert.Equal(string.Empty, editor.Name);
                if (callbackMode == "draft")
                {
                    Assert.Equal("New debt draft", editor.Name);
                    Assert.Equal("99", editor.OutstandingAmountText);
                    Assert.Equal("New debt note", editor.Notes);
                }
            }
            else
            {
                if (callbackMode == "new-write")
                {
                    await command;
                    Assert.NotNull(newer);
                    Assert.False(newer.IsCompleted);
                }
                Assert.True(editor.IsSaving);
                var write = Assert.Single(writes);
                Assert.NotNull(enteredChild);
                Assert.False(enteredChild.IsCompleted);
                Assert.Empty(callbacks);
                Assert.False(((CancellationToken)write.Arguments[^1]!).CanBeCanceled);
                if (operation == "archive")
                {
                    Assert.Equal(nameof(IBalanceSheetService.ArchiveLiabilityAsync), write.Method);
                    Assert.Equal(target, Assert.IsType<Guid>(write.Arguments[0]));
                }
                else
                {
                    Assert.Equal(operation == "create" ? nameof(IBalanceSheetService.CreateLiabilityAsync)
                        : nameof(IBalanceSheetService.UpdateLiabilityAsync), write.Method);
                    if (operation == "update") Assert.Equal(target, Assert.IsType<Guid>(write.Arguments[0]));
                    var input = Assert.IsType<SaveLiabilityDto>(write.Arguments[operation == "create" ? 0 : 1]);
                    Assert.Equal("Submitted debt", input.Name);
                    Assert.Equal(42m, input.OutstandingAmount);
                    Assert.Equal("Submitted debt note", input.Notes);
                    Assert.Equal(Currency.INR, input.Currency);
                }
                guidChild.TrySetResult(returnedId);
                voidChild.TrySetResult();
                await (newer ?? command);
                Assert.False(editor.IsSaving);
                Assert.Equal(operation == "archive" ? (Guid?)null : operation == "create" ? returnedId : target,
                    Assert.Single(callbacks));
                Assert.Single(writes);
            }
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            editor.PropertyChanged -= busy;
            guidChild.TrySetResult(returnedId);
            voidChild.TrySetResult();
            await SettleEditorCallbackTasksAsync(observation, enteredChild, command, newer, null, departure);
        }
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("throw")]
    [InlineData("leave")]
    [InlineData("draft")]
    [InlineData("new-write")]
    public async Task ManualRateBusyCallback_OriginalOwnerIsRequiredBeforeUpsert(string callbackMode)
    {
        var child = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? enteredChild = null, command = null, newer = null, departure = null;
        var writes = new List<ExchangeRateSetupDto>();
        var callbacks = 0;
        var setup = RecordingServiceProxy.Create<IWorkbookSetupService>((method, args) =>
        {
            if (method.Name == nameof(IWorkbookSetupService.GetExchangeRatesAsync))
                return Task.FromResult<IReadOnlyList<ExchangeRateDto>>([]);
            Assert.Equal(nameof(IWorkbookSetupService.UpsertExchangeRateAsync), method.Name);
            writes.Add(Assert.IsType<ExchangeRateSetupDto>(args![0]));
            Assert.False(((CancellationToken)args[^1]!).CanBeCanceled);
            enteredChild = child.Task;
            return enteredChild;
        });
        var editor = new ExchangeRateEditorViewModel(setup, () =>
        { callbacks++; return Task.CompletedTask; });
        editor.SelectedCurrency = editor.CurrencyChoices.Single(choice => choice.Value == Currency.USD);
        editor.RateToInrText = "83";
        editor.ProvenanceNotes = "  Submitted source  ";
        var callbackFailure = new IOException("Original rate busy callback failed.");
        var armed = true;
        Exception? observation = null;
        System.ComponentModel.PropertyChangedEventHandler busy = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(editor.IsSaving) || !editor.IsSaving) return;
            armed = false;
            switch (callbackMode)
            {
                case "throw": throw callbackFailure;
                case "leave": departure = editor.OnNavigatedFromAsync(); break;
                case "draft":
                    editor.SelectedCurrency = editor.CurrencyChoices.Single(choice => choice.Value == Currency.EUR);
                    editor.RateToInrText = "99";
                    editor.ProvenanceNotes = "New source draft";
                    break;
                case "new-write":
                    editor.IsSaving = false;
                    newer = editor.SaveCommand.ExecuteAsync(null);
                    break;
            }
        };
        editor.PropertyChanged += busy;
        try
        {
            command = editor.SaveCommand.ExecuteAsync(null);
            Assert.False(armed);
            var enters = callbackMode is "valid" or "new-write";
            if (!enters)
            {
                await command;
                Assert.Empty(writes);
                Assert.Equal(0, callbacks);
                Assert.False(editor.IsSaving);
                if (callbackMode == "throw") Assert.Equal(callbackFailure.Message, editor.StatusText);
                if (callbackMode == "leave") Assert.Null(editor.SelectedCurrency);
                if (callbackMode == "draft")
                {
                    Assert.Equal(Currency.EUR, editor.SelectedCurrency!.Value);
                    Assert.Equal("99", editor.RateToInrText);
                    Assert.Equal("New source draft", editor.ProvenanceNotes);
                }
            }
            else
            {
                if (callbackMode == "new-write")
                {
                    await command;
                    Assert.NotNull(newer);
                    Assert.False(newer.IsCompleted);
                }
                Assert.True(editor.IsSaving);
                Assert.NotNull(enteredChild);
                Assert.False(enteredChild.IsCompleted);
                Assert.Equal(new ExchangeRateSetupDto(Currency.USD, 83m, "Submitted source"), Assert.Single(writes));
                Assert.Equal(0, callbacks);
                child.TrySetResult();
                await (newer ?? command);
                Assert.False(editor.IsSaving);
                Assert.Single(writes);
                Assert.Equal(1, callbacks);
            }
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            editor.PropertyChanged -= busy;
            child.TrySetResult();
            await SettleEditorCallbackTasksAsync(observation, enteredChild, command, newer, null, departure);
        }
    }

    private static async Task SettleEditorCallbackTasksAsync(
        Exception? observation, Task? child, Task? command, Task? newer, Task? read, Task? departure)
    {
        var failures = new List<Exception>();
        var settled = new List<Task>();
        foreach (var task in new[] { child, command, newer, read, departure })
        {
            if (task is null || settled.Any(original => ReferenceEquals(original, task))) continue;
            settled.Add(task);
            try { await task; }
            catch (Exception failure)
            {
                if (!ReferenceEquals(failure, observation) &&
                    !failures.Any(original => ReferenceEquals(original, failure))) failures.Add(failure);
            }
        }
        if (observation is not null) failures.Insert(0, observation);
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1)
            throw new AggregateException("Original editor observation followed by ordered entered-task settlement failures.", failures);
    }

    private static TaskCompletionSource<T> Pending<T>()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static IWorkbookSetupService EmptySetup()
        => RecordingServiceProxy.Create<IWorkbookSetupService>((method, _) => method.Name switch
        {
            nameof(IWorkbookSetupService.GetMembersAsync) => Task.FromResult<IReadOnlyList<HouseholdMemberDto>>([]),
            nameof(IWorkbookSetupService.GetExchangeRatesAsync) => Task.FromResult<IReadOnlyList<ExchangeRateDto>>([]),
            _ => throw new NotSupportedException(method.Name),
        });

    private static IPhaseOnePlanService EmptyPlan()
        => RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
            method.Name == nameof(IPhaseOnePlanService.GetLoanEmisAsync)
                ? Task.FromResult<IReadOnlyList<LoanEmiDto>>([]) : throw new NotSupportedException(method.Name));

    private static AssetDetailDto Detail(Guid id, string name)
        => new(id, name, AssetCategory.Other, null, false,
            [new AssetOwnershipDto(Guid.NewGuid(), null, "Primary profile", 100m)], []);

    private static AssetSummaryDto Summary(Guid id, string name)
        => new(id, name, AssetCategory.Other, 123m, Currency.INR, new DateOnly(2026, 9, 30), 1, false);

    private static BalanceSheetSnapshotDto Snapshot(Guid id, string name)
        => BalanceSheetSnapshotDto.Empty(Currency.INR) with { Assets = [Summary(id, name)] };

    private static LiabilitySummaryDto Liability(Guid id, string name)
        => new(id, name, LiabilityCategory.Other, 100m, Currency.INR, 0m, null, null, null, null, false);
}
