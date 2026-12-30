using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Recovery;
using Innvt.Framework.Abstractions.Persistence;
using Innvt.Framework.Abstractions.Recovery;

namespace Kanakkupilla.UI.Tests;

public sealed class FastCaptureViewModelTests : IAsyncLifetime
{
    [Theory]
    [InlineData(false, "normal")]
    [InlineData(true, "normal")]
    [InlineData(false, "sync")]
    [InlineData(true, "sync")]
    [InlineData(false, "fault")]
    [InlineData(true, "fault")]
    public async Task TransactionOwned37_NonfinancialTemplateInvocationIsNeverANoDomainDecision(bool deletion, string outcome)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR); var template = CreateRecoveryTemplate(account, "Existing template");
            var returned = template with { Name = "Replacement", Amount = 120m };
            var save = new TaskCompletionSource<TransactionCaptureTemplateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var remove = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var failure = new ApplicationException("actual nonfinancial template invocation failure");
            void Begin() { entered.TrySetResult(); if (outcome == "sync") throw failure; }
            var capture = new RecordingCaptureService(new([], [template]))
            { TemplateCompletion = save, DeleteCompletion = remove, OnTemplateStart = Begin, OnDeleteStart = Begin };
            var transactions = new RecordingTransactionService(); var stores = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores); var capturedWork = new NextThreeWorkCapture(_work);
            var view = CreateOwnedRecoveryView(transactions, capture, stores, scope, capturedWork, [account]);
            var reader = new object(); AddEditTransactionViewModel.OriginalTransactionRead? read = null;
            FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
            var retained = new List<Task?>(); Task? command = null; Exception? first = null; var returnAttempted = false;
            try
            {
                var initial = view.OnNavigatedToAsync(); retained.Add(initial); await initial; view.AmountText = "120"; view.TemplateName = "Replacement";
                command = deletion ? Assert.Single(view.Templates).DeleteCommand.ExecuteAsync(null) : view.SaveTemplateCommand.ExecuteAsync(null);
                retained.Add(command); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                if (outcome == "sync") Assert.Null(custody.ActionDomainTask);
                else
                {
                    Assert.Same(deletion ? remove.Task : (Task)save.Task, custody.ActionDomainTask);
                    if (outcome == "fault") { if (deletion) remove.TrySetException(failure); else save.TrySetException(failure); }
                    else { remove.TrySetResult(); save.TrySetResult(returned); }
                }
                var commandFailure = await Record.ExceptionAsync(() => command);
                if (commandFailure is not null) NextThreeOriginalTasks.AssertRawLeaves(commandFailure, failure);
                var ui = Assert.IsAssignableFrom<Task<OriginalUiActionDecision>>(custody.ActionBodyTask); retained.Add(ui); var decision = await ui;
                Assert.Same(decision, custody.ActionUiReturnedValue);
                Assert.Equal(outcome == "normal" ? OriginalUiActionDecisionKind.DomainReturned : OriginalUiActionDecisionKind.HeldOrUnresolved, decision.Kind);
                Assert.Equal(deletion ? 0 : 1, capture.SavedTemplateCalls); Assert.Equal(deletion ? 1 : 0, capture.DeletedTemplateIds.Count);
                Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls); Assert.False(view.IsRecordSaved); Assert.Null(capture.RememberedDefault);
                if (outcome == "normal")
                {
                    Assert.True(custody.ActionFrame!.OriginalReturnObserved);
                    if (deletion) Assert.Null(custody.ActionDomainReturnedValue); else Assert.Same(returned, custody.ActionDomainReturnedValue);
                }
                else { Assert.Same(failure, custody.ActionFrame!.FirstFailure); Assert.Null(custody.ActionRetirementReceipt); }
                retained.AddRange(NextThreeOriginalTasks.Handles(custody));
                await NextThreeOriginalTasks.JoinAsync(null, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned), failure);
                returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read!, reader));
                if (outcome == "normal") { Assert.NotNull(custody.ActionRetirementReceipt); Assert.Equal(0, scope.ChargedCustodyFrames); }
                else { Assert.Null(custody.ActionRetirementReceipt); Assert.Equal(1, scope.ChargedCustodyFrames); Assert.Equal(0, scope.AcknowledgedHistoryCount); }
                Assert.False(view.IsRecordSaved); // A nonfinancial return never sets the financial outcome.
            }
            catch (Exception error) { first = error; }
            finally
            {
                save.TrySetResult(returned); remove.TrySetResult(); retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.AddRange([command, save.Task, remove.Task]);
                try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned), failure); }
                catch (Exception error) { first = error; }
                if (read is not null && !returnAttempted)
                    try { returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransactionOwned37_KeepEditingReturnsFiveActualLocalDecisionsWithoutFinancialOutcome(bool editing)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR); var id = Guid.NewGuid();
            var transactions = new RecordingTransactionService
            {
                EditedTransaction = new TransactionDto(id, account.Id, account.Name, 100m, Currency.INR,
                    TransactionType.Expense, "food", "Food", "original note", new DateOnly(2026, 8, 2), [], false),
            };
            var capture = new RecordingCaptureService(); var stores = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, stores);
            var capturedWork = new NextThreeWorkCapture(_work);
            var view = CreateOwnedRecoveryView(transactions, capture, stores, scope, capturedWork, [account]);
            if (editing) view.EditingId = id;
            await view.OnNavigatedToAsync();
            for (var cycle = 0; cycle < 5; cycle++)
            {
                view.AmountText = "100"; view.Note = "original note"; view.CorrectionReason = "original correction";
                await view.SaveCommand.ExecuteAsync(null); Assert.True(view.IsConfirming);
                var reader = new object(); AddEditTransactionViewModel.OriginalTransactionRead? read = null;
                FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
                var retained = new List<Task?>(); Task? command = null; Exception? first = null;
                var fired = false; var returnAttempted = false;
                System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
                {
                    if (fired || e.PropertyName != nameof(view.IsSaving) || view.IsSaving) return;
                    fired = true; Assert.True(view.TryBorrowLastOriginalAction(reader, out read)); custody = read!.Custody;
                    retained.AddRange(NextThreeOriginalTasks.Handles(custody)); view.KeepEditingCommand.Execute(null);
                };
                view.PropertyChanging += changing;
                try
                {
                    command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command); await command;
                    Assert.True(fired); Assert.NotNull(custody);
                    var ui = Assert.IsAssignableFrom<Task<OriginalUiActionDecision>>(custody!.ActionBodyTask); retained.Add(ui);
                    var decision = await ui; Assert.Equal(OriginalUiActionDecisionKind.NormalBeforeDomain, decision.Kind);
                    Assert.Same(decision, custody.ActionUiReturnedValue); Assert.True(custody.ActionPostludeReturnsJoined);
                    Assert.True(custody.OriginalAndObserverReturnsJoined); Assert.Null(custody.ActionDomainTask);
                    Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls); Assert.Null(capture.RememberedDefault);
                    Assert.False(view.IsRecordSaved); Assert.False(view.IsSaving); Assert.False(view.IsConfirming); Assert.True(view.CanSaveRecord);
                    Assert.Equal("100", view.AmountText); Assert.Equal("original note", view.Note);
                    Assert.Null(custody.ActionRetirementReceipt); Assert.Equal(1, scope.ChargedCustodyFrames);
                    returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read!, reader));
                    Assert.NotNull(custody.ActionRetirementReceipt); Assert.Equal(0, scope.ChargedCustodyFrames);
                    Assert.Equal(1, scope.AcknowledgedHistoryCount); Assert.False(view.IsRecordSaved); Assert.True(view.CanSaveRecord);
                }
                catch (Exception error) { first = error; }
                finally
                {
                    view.PropertyChanging -= changing; retained.AddRange(NextThreeOriginalTasks.Handles(custody)); retained.Add(command);
                    try { await NextThreeOriginalTasks.JoinAsync(first, retained.Concat(capturedWork.Bodies).Concat(capturedWork.Returned)); }
                    catch (Exception error) { first = error; }
                    if (read is not null && !returnAttempted)
                        try { returnAttempted = true; Assert.True(view.ReturnOriginalActionRead(read, reader)); }
                        catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                    await OriginalUiTaskSettlement.JoinAsync(first, []);
                }
            }
        });
    }

    [Fact]
    public async Task Busy50_PreservesOriginalEmitterDependentChangingAndChangedOrder()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(() =>
        {
            var view = CreateViewModel(new(), new(), new(), []);
            var events = new List<string>();
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            { if (e.PropertyName is "IsSaving" or "CanSaveRecord") events.Add($"changing:{e.PropertyName}:{view.IsSaving}:{view.CanSaveRecord}"); };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            { if (e.PropertyName is "IsSaving" or "CanSaveRecord") events.Add($"changed:{e.PropertyName}:{view.IsSaving}:{view.CanSaveRecord}"); };
            view.PropertyChanging += changing; view.PropertyChanged += changed;
            try
            {
                view.IsSaving = true;
                Assert.Equal(new[] { "changing:IsSaving:False:True", "changing:CanSaveRecord:False:True",
                    "changed:IsSaving:True:False", "changed:CanSaveRecord:True:False" }, events);
            }
            finally { view.PropertyChanging -= changing; view.PropertyChanged -= changed; view.IsSaving = false; }
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("amount-cache")]
    [InlineData("date-cache")]
    [InlineData("raw-note")]
    [InlineData("split-cache")]
    [InlineData("copy-earlier")]
    public async Task Review50_SameVisitListenerDriftPreservesListenerDataAndAbortsConfirmation(string drift)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR); var transactions = new RecordingTransactionService();
            var capture = new RecordingCaptureService(); var view = CreateViewModel(transactions, capture, new(), [account]);
            await view.OnNavigatedToAsync(); view.AmountText = "100"; view.Amount = 1m; view.Note = "original note";
            view.TransactionDate = new DateOnly(2026, 7, 1); view.TransactionDateText = "2026-08-02";
            if (drift == "split-cache")
            {
                view.IsSplit = true;
                Assert.Equal(2, view.SplitAllocations.Count);
                view.SplitAllocations[0].SelectedCategory = view.CategoryChoices[0]; view.SplitAllocations[0].AmountText = "60";
                view.SplitAllocations[1].SelectedCategory = view.CategoryChoices[1]; view.SplitAllocations[1].AmountText = "40";
            }
            var fired = false; Task? command = null; Exception? first = null;
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            {
                var target = drift == "copy-earlier" ? nameof(view.ConfirmationDateText)
                    : drift == "date-cache" ? nameof(view.TransactionDate) : nameof(view.Amount);
                if (fired || e.PropertyName != target) return;
                fired = true;
                switch (drift)
                {
                    case "amount-cache": view.Amount = 999m; break;
                    case "date-cache": view.TransactionDate = new DateOnly(2030, 2, 3); view.TransactionDateText = "2026-08-02"; break;
                    case "raw-note": view.Note = "listener private note"; break;
                    case "split-cache": view.SplitAllocations[0].ParsedAmount = 777m; break;
                    case "copy-earlier": view.ConfirmationAmountText = "999"; break;
                }
            };
            view.PropertyChanging += changing;
            try
            {
                command = view.SaveCommand.ExecuteAsync(null); await command;
                Assert.True(fired); Assert.False(view.IsConfirming); Assert.False(view.IsRecordSaved);
                if (drift == "amount-cache") { Assert.Equal(999m, view.Amount); Assert.Equal("100", view.AmountText); }
                if (drift == "date-cache") { Assert.Equal(new DateOnly(2030, 2, 3), view.TransactionDate); Assert.Equal("2026-08-02", view.TransactionDateText); }
                if (drift == "raw-note") Assert.Equal("listener private note", view.Note);
                if (drift == "split-cache") Assert.Equal(777m, view.SplitAllocations[0].ParsedAmount);
                if (drift == "copy-earlier") { Assert.Equal("999", view.ConfirmationAmountText); Assert.Equal("100", view.AmountText); }
                Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls + capture.SavedTemplateCalls);
                Assert.Empty(capture.DeletedTemplateIds); Assert.Null(capture.RememberedDefault);
            }
            catch (Exception error) { first = error; }
            finally { view.PropertyChanging -= changing; await OriginalUiTaskSettlement.JoinAsync(first, [command]); }
        });
    }

    [Theory]
    [InlineData("ConfirmationAmountText", false)]
    [InlineData("ConfirmationAmountText", true)]
    [InlineData("ConfirmationSummary", false)]
    [InlineData("ConfirmationSummary", true)]
    [InlineData("ConfirmationDisclosure", false)]
    [InlineData("ConfirmationDisclosure", true)]
    [InlineData("ConfirmationTypeText", false)]
    [InlineData("ConfirmationTypeText", true)]
    [InlineData("ConfirmationAccountText", false)]
    [InlineData("ConfirmationAccountText", true)]
    [InlineData("ConfirmationCategoryText", false)]
    [InlineData("ConfirmationCategoryText", true)]
    [InlineData("ConfirmationDateText", false)]
    [InlineData("ConfirmationDateText", true)]
    public async Task Review50_ActivationChecksAllSevenListenerCopies(string property, bool owned)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Publication50WorkCapture(_work);
            var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
            var view = CreatePublication50View(transactions, capture, work, owned);
            await view.OnNavigatedToAsync(); view.AmountText = "100"; view.Note = "original note";
            var fired = false; var retained = new List<Task?>(); Exception? first = null;
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            {
                if (fired || e.PropertyName != nameof(view.IsConfirming)) return;
                fired = true; SetConfirmation50Copy(view, property, "listener exact copy");
            };
            view.PropertyChanging += changing;
            try
            {
                var review = view.SaveCommand.ExecuteAsync(null); retained.Add(review); await review;
                Assert.True(fired); Assert.False(view.IsConfirming);
                Assert.Equal("listener exact copy", GetConfirmation50Copy(view, property));
                var confirm = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(confirm); await confirm;
                Assert.Equal("100", view.AmountText); Assert.Equal("original note", view.Note);
                Assert.Equal("listener exact copy", GetConfirmation50Copy(view, property));
                Assert.False(view.IsRecordSaved); Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls);
                Assert.Empty(work.Returned); Assert.Null(capture.RememberedDefault);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanging -= changing;
                await OriginalUiTaskSettlement.JoinAsync(first, retained.Concat(work.Bodies).Concat(work.Returned));
            }
        });
    }

    [Theory]
    [InlineData("copy-changing", false)]
    [InlineData("copy-changing", true)]
    [InlineData("confirm-changing", false)]
    [InlineData("confirm-changing", true)]
    [InlineData("capture-changed", false)]
    [InlineData("capture-changed", true)]
    [InlineData("confirm-changed", false)]
    [InlineData("confirm-changed", true)]
    public async Task Review50_ActualKeepEditingCancelsActivationAtEachPublication(string boundary, bool owned)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new Publication50WorkCapture(_work);
            var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
            var view = CreatePublication50View(transactions, capture, work, owned);
            await view.OnNavigatedToAsync(); view.AmountText = "100"; view.Note = "original note";
            var fired = false; var retained = new List<Task?>(); Exception? first = null;
            void KeepEditing()
            {
                if (fired) return;
                fired = true; view.KeepEditingCommand.Execute(null);
            }
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            {
                if ((boundary == "copy-changing" && e.PropertyName == nameof(view.ConfirmationSummary)) ||
                    (boundary == "confirm-changing" && e.PropertyName == nameof(view.IsConfirming))) KeepEditing();
            };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (!view.IsConfirming) return;
                if ((boundary == "capture-changed" && e.PropertyName == nameof(view.IsCaptureVisible)) ||
                    (boundary == "confirm-changed" && e.PropertyName == nameof(view.IsConfirming))) KeepEditing();
            };
            view.PropertyChanging += changing; view.PropertyChanged += changed;
            try
            {
                var review = view.SaveCommand.ExecuteAsync(null); retained.Add(review); await review;
                Assert.True(fired); Assert.False(view.IsConfirming); Assert.True(view.IsCaptureVisible);
                var confirm = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(confirm); await confirm;
                Assert.False(view.IsConfirming); Assert.False(view.IsSaving); Assert.False(view.IsRecordSaved);
                Assert.Equal("100", view.AmountText); Assert.Equal("original note", view.Note);
                Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls);
                Assert.Empty(work.Returned); Assert.Null(capture.RememberedDefault);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanging -= changing; view.PropertyChanged -= changed;
                await OriginalUiTaskSettlement.JoinAsync(first, retained.Concat(work.Bodies).Concat(work.Returned));
            }
        });
    }

    [Theory]
    [InlineData("IsConfirming", false, false)]
    [InlineData("IsConfirming", false, true)]
    [InlineData("IsConfirming", true, false)]
    [InlineData("IsConfirming", true, true)]
    [InlineData("IsCaptureVisible", false, false)]
    [InlineData("IsCaptureVisible", false, true)]
    [InlineData("IsCaptureVisible", true, false)]
    [InlineData("IsCaptureVisible", true, true)]
    public async Task Review50_PostCommitNestedConfirmRequiresMatchingCopies(string property, bool drift, bool owned)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var child = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var work = new Publication50WorkCapture(_work);
            var transactions = new RecordingTransactionService { AddCompletion = child, OnAddStart = () => entered.TrySetResult() };
            var capture = new RecordingCaptureService(); var view = CreatePublication50View(transactions, capture, work, owned);
            await view.OnNavigatedToAsync(); view.AmountText = "100";
            var fired = false; Task? nested = null; var retained = new List<Task?>(); Exception? first = null;
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (fired || !view.IsConfirming || e.PropertyName != property) return;
                fired = true;
                if (drift) view.ConfirmationAmountText = "listener mismatching copy";
                nested = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(nested);
            };
            view.PropertyChanged += changed;
            try
            {
                var review = view.SaveCommand.ExecuteAsync(null); retained.Add(review); await review;
                Assert.True(fired); Assert.NotNull(nested);
                if (drift)
                {
                    await nested!;
                    // The true commit preceded this callback; no rollback is promised.
                    Assert.Equal("listener mismatching copy", view.ConfirmationAmountText);
                    Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls);
                    Assert.Empty(work.Returned); Assert.False(view.IsRecordSaved); Assert.Null(capture.RememberedDefault);
                }
                else
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.Equal(1, transactions.AddCalls); Assert.False(child.Task.IsCompleted);
                    Assert.False(nested!.IsCompleted); Assert.Equal(100m, transactions.ReceivedAmount);
                    child.TrySetResult(Guid.NewGuid()); await nested;
                    Assert.True(view.IsRecordSaved); Assert.Equal(0, transactions.CorrectCalls);
                    Assert.NotEmpty(work.Returned);
                }
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanged -= changed; child.TrySetResult(Guid.NewGuid()); retained.Add(child.Task); retained.Add(nested);
                await OriginalUiTaskSettlement.JoinAsync(first, retained.Concat(work.Bodies).Concat(work.Returned));
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Review50_NewerIdenticalReviewFromLateCopySurvivesOriginalReturn(bool owned)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var child = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var work = new Publication50WorkCapture(_work);
            var transactions = new RecordingTransactionService { AddCompletion = child, OnAddStart = () => entered.TrySetResult() };
            var capture = new RecordingCaptureService(); var view = CreatePublication50View(transactions, capture, work, owned);
            await view.OnNavigatedToAsync(); view.AmountText = "100";
            var fired = false; Task? newer = null; string[]? newerCopy = null;
            var retained = new List<Task?>(); Exception? first = null;
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            {
                if (fired || e.PropertyName != nameof(view.ConfirmationDateText)) return;
                fired = true; newer = view.SaveCommand.ExecuteAsync(null); retained.Add(newer);
                Assert.True(newer.IsCompletedSuccessfully); Assert.True(view.IsConfirming);
                newerCopy = CaptureConfirmation50Copies(view);
            };
            view.PropertyChanging += changing;
            try
            {
                var older = view.SaveCommand.ExecuteAsync(null); retained.Add(older); await older;
                Assert.True(fired); Assert.True(view.IsConfirming); Assert.NotNull(newerCopy);
                Assert.Equal(newerCopy!, CaptureConfirmation50Copies(view)); Assert.Equal("100", view.AmountText);
                Assert.Equal(0, transactions.AddCalls); Assert.Empty(work.Returned);
                var confirm = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(confirm);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.False(confirm.IsCompleted);
                child.TrySetResult(Guid.NewGuid()); await confirm;
                Assert.Equal(1, transactions.AddCalls); Assert.Equal(100m, transactions.ReceivedAmount); Assert.True(view.IsRecordSaved);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanging -= changing; child.TrySetResult(Guid.NewGuid()); retained.Add(child.Task); retained.Add(newer);
                await OriginalUiTaskSettlement.JoinAsync(first, retained.Concat(work.Bodies).Concat(work.Returned));
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Confirm50_AdmissionCannotAdoptCallbackCreatedIdenticalReview(bool owned)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var child = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var work = new Publication50WorkCapture(_work); var factory = new RawSessionFreshStoreFactory();
            var transactions = new RecordingTransactionService { AddCompletion = child, OnAddStart = () => entered.TrySetResult() };
            var capture = new RecordingCaptureService(); var account = CreateAccount("Daily", Currency.INR);
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var view = owned ? CreateOwnedRecoveryView(transactions, capture, factory, scope, work, [account])
                : new AddEditTransactionViewModel(new RecordingNavigationService(), transactions, capture,
                    new StubAccountService([account]), new FixedTimeProvider(), work);
            await view.OnNavigatedToAsync(); view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
            var fired = false; Task? newer = null; string[]? newerCopy = null;
            var retained = new List<Task?>(); Exception? first = null;
            void NewReview()
            {
                if (fired) return;
                fired = true; newer = view.SaveCommand.ExecuteAsync(null); retained.Add(newer);
                Assert.True(newer.IsCompletedSuccessfully); Assert.True(view.IsConfirming);
                newerCopy = CaptureConfirmation50Copies(view);
            }
            if (owned) factory.OnCreate = NewReview;
            else work.AfterReturn = (_, _) => NewReview(); // First actual returned envelope is the admission observer.
            try
            {
                var older = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(older);
                await older.WaitAsync(TimeSpan.FromSeconds(5)); // Progress check; all actual tasks join in finally.
                Assert.True(fired); Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls);
                Assert.True(view.IsConfirming); Assert.False(view.IsRecordSaved);
                Assert.NotNull(newerCopy); Assert.Equal(newerCopy!, CaptureConfirmation50Copies(view));
                Assert.Equal("100", view.AmountText); Assert.Null(capture.RememberedDefault);
                factory.OnCreate = null; work.AfterReturn = null;
                var fresh = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(fresh);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.False(fresh.IsCompleted);
                child.TrySetResult(Guid.NewGuid()); await fresh;
                Assert.Equal(1, transactions.AddCalls); Assert.Equal(100m, transactions.ReceivedAmount); Assert.True(view.IsRecordSaved);
            }
            catch (Exception error) { first = error; }
            finally
            {
                factory.OnCreate = null; work.AfterReturn = null; child.TrySetResult(Guid.NewGuid()); retained.Add(child.Task); retained.Add(newer);
                await OriginalUiTaskSettlement.JoinAsync(first, retained.Concat(work.Bodies).Concat(work.Returned));
            }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Confirm50_ActualKeepEditingBeforeBusyCommitPreventsFinancialEntry(bool owned, bool editing)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR); var id = Guid.NewGuid();
            var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var correct = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var transactions = new RecordingTransactionService
            {
                AddCompletion = add,
                CorrectCompletion = correct,
                EditedTransaction = new TransactionDto(id, account.Id, account.Name, 100m, Currency.INR,
                    TransactionType.Expense, "food", "Food", "original note", new DateOnly(2026, 8, 2), [], false),
            };
            var work = new Publication50WorkCapture(_work); var capture = new RecordingCaptureService();
            var view = CreatePublication50View(transactions, capture, work, owned, account);
            if (editing) view.EditingId = id;
            await view.OnNavigatedToAsync(); view.AmountText = "100"; view.Note = "original note"; view.CorrectionReason = "original correction";
            await view.SaveCommand.ExecuteAsync(null); Assert.True(view.IsConfirming);
            var fired = false; var retained = new List<Task?>(); Exception? first = null;
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            {
                if (fired || e.PropertyName != nameof(view.IsSaving) || view.IsSaving) return;
                fired = true; view.KeepEditingCommand.Execute(null);
            };
            view.PropertyChanging += changing;
            try
            {
                var command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
                await command.WaitAsync(TimeSpan.FromSeconds(5)); // Never substitutes for actual body/envelope settlement.
                Assert.True(fired); Assert.False(view.IsConfirming); Assert.True(view.IsCaptureVisible);
                Assert.False(view.IsSaving); Assert.False(view.IsRecordSaved);
                Assert.Equal("100", view.AmountText); Assert.Equal("original note", view.Note);
                Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls); Assert.Null(capture.RememberedDefault);
                Assert.NotEmpty(work.Returned); // This admission reached real work before the callback cancelled the preview.
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanging -= changing; add.TrySetResult(id); correct.TrySetResult(); retained.AddRange([add.Task, correct.Task]);
                await OriginalUiTaskSettlement.JoinAsync(first, retained.Concat(work.Bodies).Concat(work.Returned));
            }
        });
    }

    private AddEditTransactionViewModel CreatePublication50View(RecordingTransactionService transactions,
        RecordingCaptureService capture, IAppWorkLifetime work, bool owned, AccountSummaryDto? account = null)
    {
        account ??= CreateAccount("Daily", Currency.INR);
        if (!owned) return new(new RecordingNavigationService(), transactions, capture,
            new StubAccountService([account]), new FixedTimeProvider(), work);
        var factory = new RawSessionFreshStoreFactory();
        var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
        return CreateOwnedRecoveryView(transactions, capture, factory, scope, work, [account]);
    }

    private static string[] CaptureConfirmation50Copies(AddEditTransactionViewModel view)
        => [view.ConfirmationAmountText, view.ConfirmationSummary, view.ConfirmationDisclosure, view.ConfirmationTypeText,
            view.ConfirmationAccountText, view.ConfirmationCategoryText, view.ConfirmationDateText];

    private static string GetConfirmation50Copy(AddEditTransactionViewModel view, string property) => property switch
    {
        "ConfirmationAmountText" => view.ConfirmationAmountText,
        "ConfirmationSummary" => view.ConfirmationSummary,
        "ConfirmationDisclosure" => view.ConfirmationDisclosure,
        "ConfirmationTypeText" => view.ConfirmationTypeText,
        "ConfirmationAccountText" => view.ConfirmationAccountText,
        "ConfirmationCategoryText" => view.ConfirmationCategoryText,
        "ConfirmationDateText" => view.ConfirmationDateText,
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };

    private static void SetConfirmation50Copy(AddEditTransactionViewModel view, string property, string value)
    {
        switch (property)
        {
            case "ConfirmationAmountText": view.ConfirmationAmountText = value; break;
            case "ConfirmationSummary": view.ConfirmationSummary = value; break;
            case "ConfirmationDisclosure": view.ConfirmationDisclosure = value; break;
            case "ConfirmationTypeText": view.ConfirmationTypeText = value; break;
            case "ConfirmationAccountText": view.ConfirmationAccountText = value; break;
            case "ConfirmationCategoryText": view.ConfirmationCategoryText = value; break;
            case "ConfirmationDateText": view.ConfirmationDateText = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(property));
        }
    }

    private sealed class Publication50WorkCapture(IAppWorkLifetime original) : IAppWorkLifetime
    {
        internal List<Task> Returned { get; } = [];
        internal List<Task> Bodies { get; } = [];
        internal Action<int, Task>? AfterReturn;
        public bool IsClosing => original.IsClosing;
        public CancellationToken Stopping => original.Stopping;
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            var actual = original.RunAsync(token => { var body = operation(token); Bodies.Add(body); return body; }, ct);
            Returned.Add(actual); AfterReturn?.Invoke(Returned.Count, actual); return actual;
        }
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
        {
            var actual = original.RunAsync(token => { var body = operation(token); Bodies.Add(body); return body; }, ct);
            Returned.Add(actual); AfterReturn?.Invoke(Returned.Count, actual); return actual;
        }
        public Task CloseAdmission() => original.CloseAdmission();
        public Task RequestStop() => original.RequestStop();
        public Task CloseAsync() => original.CloseAsync();
    }

    // Source50 publication regressions; actual callbacks/tasks only, UNCOMPILED_UNRUN.
    [Theory]
    [InlineData("Amount", false)]
    [InlineData("Amount", true)]
    [InlineData("TransactionDate", false)]
    [InlineData("TransactionDateText", false)]
    [InlineData("Category", false)]
    [InlineData("dependent-category", false)]
    [InlineData("dependent-split", false)]
    [InlineData("dependent-date", false)]
    [InlineData("dependent-confirm", false)]
    [InlineData("ConfirmationAmountText", false)]
    [InlineData("ConfirmationSummary", false)]
    [InlineData("ConfirmationDisclosure", false)]
    [InlineData("ConfirmationTypeText", false)]
    [InlineData("ConfirmationAccountText", false)]
    [InlineData("ConfirmationCategoryText", false)]
    [InlineData("ConfirmationDateText", false)]
    [InlineData("IsConfirming", false)]
    [InlineData("IsConfirming", true)]
    public async Task Review50_ChangingStopsOriginalValidationAndConfirmationBeforeSuccessorCommit(string property, bool heldSuccessor)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Original account", Currency.INR); var calls = 0;
            var nextAccounts = new TaskCompletionSource<IReadOnlyList<AccountSummaryDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var retained = new List<Task?>(); Exception? first = null;
            var accounts = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountService.GetAllAsync), method.Name); calls++;
                var actual = calls == 2 && heldSuccessor ? nextAccounts.Task : Task.FromResult<IReadOnlyList<AccountSummaryDto>>([account]);
                retained.Add(actual); return actual;
            });
            var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
            var view = new AddEditTransactionViewModel(new RecordingNavigationService(), transactions, capture, accounts, new FixedTimeProvider(), _work);
            await view.OnNavigatedToAsync(); view.AmountText = "100"; view.Amount = 1m;
            view.TransactionDate = new DateOnly(2026, 7, 1); view.TransactionDateText = "2026-08-02";
            if (property is "Category" or "dependent-category")
            {
                view.IsSplit = true;
                Assert.Equal(2, view.SplitAllocations.Count);
                view.SplitAllocations[0].SelectedCategory = view.CategoryChoices[0]; view.SplitAllocations[0].AmountText = "60";
                view.SplitAllocations[1].SelectedCategory = view.CategoryChoices[1]; view.SplitAllocations[1].AmountText = "40";
            }
            var fired = false; var published = false; Task? nextEntry = null; var laterOriginalNotices = new List<string>();
            void EnterSuccessor()
            {
                if (fired) return; fired = true;
                retained.Add(view.OnNavigatedFromAsync()); nextEntry = view.OnNavigatedToAsync(); retained.Add(nextEntry);
                SetPublication50Successor(view, confirming: false);
                if (property is "Category" or "dependent-category") { view.Category = "successor raw category"; view.SelectedCategory = null; }
                published = true;
            }
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            { if (!fired && e.PropertyName == property) EnterSuccessor(); };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            {
                if (published && ((property == "dependent-split" && e.PropertyName == nameof(view.Amount)) ||
                    (property == "dependent-confirm" && e.PropertyName == nameof(view.IsConfirming)))) laterOriginalNotices.Add(e.PropertyName!);
                if (fired) return;
                var hit = property switch
                {
                    "dependent-category" => e.PropertyName == nameof(view.Category),
                    "dependent-split" => e.PropertyName == nameof(view.SplitSummary),
                    "dependent-date" => e.PropertyName == nameof(view.TransactionDate),
                    "dependent-confirm" => e.PropertyName == nameof(view.IsCaptureVisible),
                    _ => false,
                };
                if (hit) EnterSuccessor();
            };
            view.PropertyChanging += changing; view.PropertyChanged += changed;
            try
            {
                if (property == "TransactionDateText") view.TransactionDate = new DateOnly(2029, 1, 2); // Real Date→text hook before assignment.
                else { var review = view.SaveCommand.ExecuteAsync(null); retained.Add(review); await review; }
                Assert.True(fired); AssertPublication50Successor(view, confirming: false); Assert.Empty(laterOriginalNotices);
                if (property is "Category" or "dependent-category") { Assert.Equal("successor raw category", view.Category); Assert.Null(view.SelectedCategory); }
                if (heldSuccessor) { Assert.NotNull(nextEntry); Assert.False(nextEntry!.IsCompleted); }
                nextAccounts.TrySetResult([account]); await nextEntry!;
                AssertPublication50Successor(view, confirming: false, expectedStatus: heldSuccessor ? string.Empty : "successor status");
                Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls + capture.SavedTemplateCalls);
                Assert.Empty(capture.DeletedTemplateIds); Assert.Null(capture.RememberedDefault);
                var raw = view.CaptureRawRecoverySnapshot().ImmutablePayload.ImmutableRawInput;
                Assert.Equal("successor exact amount", raw.AmountText); Assert.Equal(73.25m, raw.CachedAmount);
                Assert.Equal("successor exact date", raw.TransactionDateText); Assert.Equal(new DateOnly(2030, 2, 3), raw.CachedTransactionDate);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanging -= changing; view.PropertyChanged -= changed; nextAccounts.TrySetResult([account]); retained.Add(nextEntry);
                await OriginalUiTaskSettlement.JoinAsync(first, retained);
            }
        });
    }

    [Theory]
    [InlineData("saving", false)]
    [InlineData("saving", true)]
    [InlineData("saving-dependent", false)]
    [InlineData("saving-dependent", true)]
    [InlineData("amount", false)]
    [InlineData("amount", true)]
    [InlineData("date", false)]
    [InlineData("date", true)]
    [InlineData("confirm-return", false)]
    [InlineData("confirm-return", true)]
    public async Task Confirm50_OriginalPublicationPreservesSuccessorAndActualReturn(string boundary, bool owned)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR);
            var child = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var transactions = new RecordingTransactionService { AddCompletion = child, OnAddStart = () => entered.TrySetResult() };
            var capture = new RecordingCaptureService(); var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var view = owned ? CreateOwnedRecoveryView(transactions, capture, factory, scope, _work, [account])
                : CreateViewModel(transactions, capture, new RecordingNavigationService(), [account]);
            await view.OnNavigatedToAsync(); view.AmountText = "100";
            if (boundary is "amount" or "date")
            {
                // Initial-null/manual-confirm compatibility permits validation cache publication.
                // A real prepared review must instead reject subsequent cache/raw drift at admission.
                view.IsConfirming = true;
                if (boundary == "amount") view.Amount = 1m;
                else { view.TransactionDate = new DateOnly(2026, 7, 1); view.TransactionDateText = "2026-08-02"; }
            }
            else await view.SaveCommand.ExecuteAsync(null);
            var retained = new List<Task?>(); var verified = new HashSet<Task>(); Exception? first = null;
            var reader = new object(); AddEditTransactionViewModel.OriginalTransactionRead? issued = null;
            FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
            var fired = false; Task? command = null;
            void EnterSuccessor()
            {
                if (fired) return; fired = true;
                if (owned)
                { Assert.True(view.TryBorrowLastOriginalAction(reader, out issued)); custody = issued!.Custody; }
                else custody = view.LastOriginalActionCustody;
                Assert.NotNull(custody);
                retained.Add(view.OnNavigatedFromAsync()); retained.Add(view.OnNavigatedToAsync());
                SetPublication50Successor(view, confirming: boundary == "confirm-return");
            }
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            {
                if (fired) return;
                var hit = boundary switch
                {
                    "saving" => e.PropertyName == nameof(view.IsSaving) && !view.IsSaving,
                    "saving-dependent" => e.PropertyName == nameof(view.CanSaveRecord) && !view.IsSaving,
                    "amount" => e.PropertyName == nameof(view.Amount),
                    "date" => e.PropertyName == nameof(view.TransactionDate),
                    "confirm-return" => e.PropertyName == nameof(view.IsConfirming) && view.IsConfirming,
                    _ => false,
                };
                if (hit) EnterSuccessor();
            };
            view.PropertyChanging += changing;
            try
            {
                command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
                if (boundary == "confirm-return")
                {
                    // Genuine domain entry precedes the actual return that publishes false confirmation.
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    if (owned)
                    {
                        var entryReader = new object(); Assert.True(view.TryBorrowLastOriginalAction(entryReader, out var entryRead));
                        Assert.Same(child.Task, entryRead!.Custody.ActionDomainTask);
                        Assert.True(view.ReturnOriginalActionRead(entryRead, entryReader));
                    }
                    else Assert.Same(child.Task, view.LastOriginalDomainTask);
                    child.TrySetResult(Guid.NewGuid());
                }
                var failure = await Record.ExceptionAsync(() => command);
                Assert.True(fired); Assert.NotNull(custody);
                if (failure is not null)
                {
                    var originalFailure = custody!.ActionFrame!.FirstFailure;
                    Assert.NotNull(originalFailure); AssertOriginal50FailureGraph(failure, originalFailure!); verified.Add(command);
                }
                AssertPublication50Successor(view, confirming: boundary == "confirm-return");
                Assert.Equal(boundary == "confirm-return" ? 1 : 0, transactions.AddCalls);
                Assert.Equal(0, transactions.CorrectCalls + capture.SavedTemplateCalls); Assert.Null(capture.RememberedDefault);
                Assert.Equal(boundary == "confirm-return", custody!.ActionFrame!.OriginalReturnObserved);
                retained.AddRange([custody.ActionFullTask, custody.ActionBodyTask, custody.ActionDomainTask,
                    custody.ActionPostludeTask, custody.ActionPostludeBodyTask, custody.ActionCallerTask,
                    custody.ActionObserver?.ActualObserverTask, custody.ActionObserver?.ActualObserverBodyTask]);
                await VerifyOriginal50KnownFaultsAsync(retained, custody.ActionFrame.FirstFailure, verified);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanging -= changing; child.TrySetResult(Guid.NewGuid());
                retained.AddRange([command, child.Task, custody?.ActionFullTask, custody?.ActionBodyTask, custody?.ActionDomainTask,
                    custody?.ActionPostludeTask, custody?.ActionPostludeBodyTask, custody?.ActionCallerTask,
                    custody?.ActionObserver?.ActualObserverTask, custody?.ActionObserver?.ActualObserverBodyTask]);
                try { await OriginalUiTaskSettlement.JoinAsync(first, retained, verified); }
                catch (Exception error) { first = error; }
                if (issued is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(issued, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
        });
    }

    [Theory]
    [InlineData("name", false)]
    [InlineData("name", true)]
    [InlineData("remove", false)]
    [InlineData("remove", true)]
    [InlineData("insert", false)]
    [InlineData("insert", true)]
    [InlineData("delete", false)]
    [InlineData("delete", true)]
    public async Task Template50_ReturnedOriginalCannotRepublishIntoSuccessorRoot(string boundary, bool owned)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR); var old = CreateRecoveryTemplate(account, "Original template");
            var returned = old with { Name = "Old producer replacement", Amount = 120m };
            var template = new TaskCompletionSource<TransactionCaptureTemplateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var deletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var capture = new RecordingCaptureService(new([], [old]))
            { TemplateCompletion = template, DeleteCompletion = deletion, OnTemplateStart = () => entered.TrySetResult(), OnDeleteStart = () => entered.TrySetResult() };
            var transactions = new RecordingTransactionService(); var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var view = owned ? CreateOwnedRecoveryView(transactions, capture, factory, scope, _work, [account])
                : CreateViewModel(transactions, capture, new RecordingNavigationService(), [account]);
            await view.OnNavigatedToAsync(); view.AmountText = "120"; view.TemplateName = "Old producer replacement";
            var oldRoot = view.Templates; var retained = new List<Task?>(); Exception? first = null;
            var reader = new object(); AddEditTransactionViewModel.OriginalTransactionRead? issued = null;
            FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
            var fired = false; var newRootHasTemplates = 0; var successorEstablished = false; Task? command = null;
            void EnterSuccessor()
            {
                if (fired) return; fired = true;
                retained.Add(view.OnNavigatedFromAsync()); retained.Add(view.OnNavigatedToAsync());
                SetPublication50Successor(view, confirming: false); successorEstablished = true;
            }
            System.ComponentModel.PropertyChangingEventHandler changing = (_, e) =>
            { if (boundary == "name" && e.PropertyName == nameof(view.TemplateName)) EnterSuccessor(); };
            System.Collections.Specialized.NotifyCollectionChangedEventHandler collection = (_, e) =>
            {
                if ((boundary is "remove" or "delete") && e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove) EnterSuccessor();
                else if (boundary == "insert" && e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add) EnterSuccessor();
            };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, e) =>
            { if (successorEstablished && e.PropertyName == nameof(view.HasTemplates)) newRootHasTemplates++; };
            view.PropertyChanging += changing; oldRoot.CollectionChanged += collection; view.PropertyChanged += changed;
            try
            {
                command = boundary == "delete" ? Assert.Single(oldRoot).DeleteCommand.ExecuteAsync(null)
                    : view.SaveTemplateCommand.ExecuteAsync(null); retained.Add(command);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (owned) { Assert.True(view.TryBorrowLastOriginalAction(reader, out issued)); custody = issued!.Custody; }
                else custody = view.LastOriginalActionCustody;
                Assert.NotNull(custody);
                var actualDomain = owned ? custody!.ActionDomainTask : view.LastOriginalDomainTask;
                retained.Add(actualDomain); Assert.Same(boundary == "delete" ? deletion.Task : template.Task, actualDomain);
                template.TrySetResult(returned); deletion.TrySetResult(); await command;
                Assert.True(fired); AssertPublication50Successor(view, confirming: false); Assert.NotSame(oldRoot, view.Templates);
                Assert.Equal(old.Name, Assert.Single(view.Templates).Name); Assert.Equal(0, newRootHasTemplates);
                Assert.True(custody.ActionFrame!.OriginalReturnObserved);
                Assert.Equal(boundary == "delete" ? 0 : 1, capture.SavedTemplateCalls);
                Assert.Equal(boundary == "delete" ? 1 : 0, capture.DeletedTemplateIds.Count);
                Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls); Assert.Null(capture.RememberedDefault);
            }
            catch (Exception error) { first = error; }
            finally
            {
                view.PropertyChanging -= changing; oldRoot.CollectionChanged -= collection; view.PropertyChanged -= changed;
                template.TrySetResult(returned); deletion.TrySetResult();
                retained.AddRange([command, template.Task, deletion.Task, custody?.ActionFullTask, custody?.ActionBodyTask,
                    custody?.ActionPostludeTask, custody?.ActionPostludeBodyTask, custody?.ActionCallerTask,
                    custody?.ActionObserver?.ActualObserverTask, custody?.ActionObserver?.ActualObserverBodyTask]);
                try { await OriginalUiTaskSettlement.JoinAsync(first, retained); }
                catch (Exception error) { first = error; }
                if (issued is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(issued, reader)); }
                    catch (Exception error) { first = first is null ? error : new AggregateException(first, error); }
                await OriginalUiTaskSettlement.JoinAsync(first, []);
            }
        });
    }

    private static void SetPublication50Successor(AddEditTransactionViewModel view, bool confirming)
    {
        view.Amount = 73.25m; view.AmountText = "successor exact amount";
        view.TransactionDate = new DateOnly(2030, 2, 3); view.TransactionDateText = "successor exact date";
        view.Note = "successor note"; view.TemplateName = "successor template";
        view.ConfirmationAmountText = "successor amount copy"; view.ConfirmationSummary = "successor summary";
        view.ConfirmationDisclosure = "successor disclosure"; view.ConfirmationTypeText = "successor type";
        view.ConfirmationAccountText = "successor account"; view.ConfirmationCategoryText = "successor category";
        view.ConfirmationDateText = "successor date copy"; view.IsConfirming = confirming; view.StatusText = "successor status";
    }

    private static void AssertPublication50Successor(AddEditTransactionViewModel view, bool confirming, string expectedStatus = "successor status")
    {
        Assert.Equal(73.25m, view.Amount); Assert.Equal("successor exact amount", view.AmountText);
        Assert.Equal(new DateOnly(2030, 2, 3), view.TransactionDate); Assert.Equal("successor exact date", view.TransactionDateText);
        Assert.Equal("successor note", view.Note); Assert.Equal("successor template", view.TemplateName);
        Assert.Equal("successor amount copy", view.ConfirmationAmountText); Assert.Equal("successor summary", view.ConfirmationSummary);
        Assert.Equal("successor disclosure", view.ConfirmationDisclosure); Assert.Equal("successor type", view.ConfirmationTypeText);
        Assert.Equal("successor account", view.ConfirmationAccountText); Assert.Equal("successor category", view.ConfirmationCategoryText);
        Assert.Equal("successor date copy", view.ConfirmationDateText); Assert.Equal(confirming, view.IsConfirming);
        Assert.False(view.IsSaving); Assert.False(view.IsRecordSaved); Assert.Equal(expectedStatus, view.StatusText);
    }

    private static void AssertOriginal50FailureGraph(Exception observed, Exception expected)
    {
        if (observed is AggregateException aggregate)
        {
            Assert.NotEmpty(aggregate.InnerExceptions);
            foreach (var inner in aggregate.InnerExceptions) AssertOriginal50FailureGraph(inner, expected);
        }
        else Assert.Same(expected, observed);
    }

    private static async Task VerifyOriginal50KnownFaultsAsync(IEnumerable<Task?> tasks, Exception? expected, ISet<Task> verified)
    {
        foreach (var actual in tasks.Where(value => value is not null).Cast<Task>().Distinct())
        {
            var error = await Record.ExceptionAsync(() => actual);
            if (error is null) continue;
            Assert.NotNull(expected); AssertOriginal50FailureGraph(error, expected!); verified.Add(actual);
        }
    }

    // Each existing fixture implements IAsyncLifetime and supplies this SAME receiver to its VMs.
    // New held-task cases release and join their original tasks in their own finally blocks.
    private readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime _work = new();

    // Source47: five definitions/nineteen real load/notification cases; UNCOMPILED_UNRUN.
    [Theory]
    [InlineData("account-reset", false)]
    [InlineData("account-reset", true)]
    [InlineData("account-changing", false)]
    [InlineData("selection-changing", false)]
    [InlineData("selection-changing", true)]
    [InlineData("account-changed", false)]
    [InlineData("templates-changing", false)]
    [InlineData("category-changing", false)]
    [InlineData("defaults-changing", false)]
    public async Task Load47_CallbackNavigationCannotPublishOrReadUnderSuccessor(string boundary, bool holdSuccessor)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var oldAccount = CreateAccount("Old load", Currency.INR);
            var newAccount = CreateAccount("Successor", Currency.INR);
            var release = new TaskCompletionSource<IReadOnlyList<AccountSummaryDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
            var accountCalls = 0; var captureCalls = 0; var categoryCalls = 0; var writes = 0;
            var accounts = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountService.GetAllAsync), method.Name);
                var call = ++accountCalls;
                var task = call == 2 && holdSuccessor ? release.Task : Task.FromResult<IReadOnlyList<AccountSummaryDto>>(
                    call == 1 ? [oldAccount] : [newAccount]);
                retained.Add(task); return task;
            });
            var capture = RecordingServiceProxy.Create<ITransactionCaptureService>((method, _) =>
            {
                if (method.Name != nameof(ITransactionCaptureService.GetStateAsync)) { writes++; throw new InvalidOperationException(method.Name); }
                captureCalls++;
                var task = Task.FromResult(new TransactionCaptureStateDto([], [])); retained.Add(task); return task;
            });
            var categories = RecordingServiceProxy.Create<ICategoryPresentationService>((method, args) =>
            {
                Assert.Equal(nameof(ICategoryPresentationService.GetCatalogAsync), method.Name); categoryCalls++;
                var task = Task.FromResult(new CategoryPresentationCatalogDto((TransactionType)args![0]!, 0, 0, []));
                retained.Add(task); return task;
            });
            var transactions = new RecordingTransactionService();
            var view = new AddEditTransactionViewModel(new RecordingNavigationService(), transactions, capture,
                accounts, new FixedTimeProvider(), _work, categories);
            var oldPublishedAccounts = view.Accounts;
            var oldAddNotifications = 0; var started = false;
            Task? oldEntry = null, newEntry = null; PresentationVisitSnapshot newVisit = default;
            void EnterSuccessor()
            {
                if (started) return; started = true;
                var departure = view.OnNavigatedFromAsync(); retained.Add(departure);
                newEntry = view.OnNavigatedToAsync(); retained.Add(newEntry);
                Assert.True(view.TryCapturePresentationVisit(out newVisit));
                view.Note = "successor note"; view.AmountText = "73.5"; view.StatusText = "successor status";
            }
            System.Collections.Specialized.NotifyCollectionChangedEventHandler collection = (_, args) =>
            {
                if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add) oldAddNotifications++;
                if (boundary == "account-reset" && args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) EnterSuccessor();
            };
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            {
                var hit = boundary switch
                {
                    "account-changing" => args.PropertyName == nameof(AddEditTransactionViewModel.Accounts),
                    "selection-changing" => args.PropertyName == nameof(AddEditTransactionViewModel.SelectedAccount),
                    "templates-changing" => args.PropertyName == nameof(AddEditTransactionViewModel.Templates),
                    "category-changing" => args.PropertyName == nameof(AddEditTransactionViewModel.CategoryChoices),
                    "defaults-changing" => args.PropertyName == nameof(AddEditTransactionViewModel.SelectedAccount) && categoryCalls == 1,
                    _ => false,
                };
                if (hit) EnterSuccessor();
            };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
            { if (boundary == "account-changed" && args.PropertyName == nameof(AddEditTransactionViewModel.SelectedAccount)) EnterSuccessor(); };
            oldPublishedAccounts.CollectionChanged += collection; view.PropertyChanging += changing; view.PropertyChanged += changed;
            try
            {
                oldEntry = view.OnNavigatedToAsync(); retained.Add(oldEntry); await oldEntry;
                Assert.True(started); Assert.NotNull(newEntry); Assert.Equal(2, accountCalls);
                Assert.Equal(0, oldAddNotifications); // Population is private; published old roots never receive obsolete Add.
                Assert.True(view.IsCurrentPresentationVisit(newVisit)); Assert.Equal("successor note", view.Note);
                if (holdSuccessor) { Assert.False(newEntry!.IsCompleted); Assert.Equal("successor status", view.StatusText); }
                release.TrySetResult([newAccount]); await newEntry!;
                Assert.True(view.IsCurrentPresentationVisit(newVisit));
                Assert.Equal(newAccount.Id, Assert.Single(view.Accounts).Id);
                Assert.Equal(newAccount.Id, Assert.Single(view.AccountChoices).Id);
                Assert.Equal(newAccount.Id, view.SelectedAccountId); Assert.Equal(newAccount.Id, view.SelectedAccount?.Id);
                Assert.Equal("successor note", view.Note); Assert.Equal("73.5", view.AmountText);
                Assert.Equal(holdSuccessor ? string.Empty : "successor status", view.StatusText);
                Assert.Equal(boundary is "templates-changing" or "category-changing" or "defaults-changing" ? 2 : 1, captureCalls);
                Assert.Equal(boundary is "category-changing" or "defaults-changing" ? 2 : 1, categoryCalls);
                Assert.Equal(0, writes); Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls);
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                oldPublishedAccounts.CollectionChanged -= collection; view.PropertyChanging -= changing; view.PropertyChanged -= changed;
                release.TrySetResult([newAccount]); retained.AddRange([release.Task, oldEntry, newEntry]);
                await JoinRecoveryTasksAsync(retained, assertion, null, cleanup);
                if (view.TryCapturePresentationVisit(out _))
                    try { var departure = view.OnNavigatedFromAsync(); retained.Add(departure); await departure; }
                    catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    [Theory]
    [InlineData(false, "none")]
    [InlineData(true, "none")]
    [InlineData(true, "self")]
    [InlineData(true, "foreign")]
    [InlineData(true, "missing")]
    public async Task Load47_HeldOldAccountOrEditReturnCannotPublishAfterSuccessor(bool holdEdit, string target)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var oldAccount = CreateAccount("Old", Currency.INR); var newAccount = CreateAccount("New", Currency.INR);
            var foreign = CreateAccount("Foreign", Currency.USD); var compatible = CreateAccount("Compatible", Currency.INR);
            var oldId = Guid.NewGuid(); var newId = Guid.NewGuid();
            TransactionDto Transaction(Guid id, AccountSummaryDto account, string note, decimal amount)
                => new(id, account.Id, account.Name, amount, account.Currency, TransactionType.Expense,
                    "food", "Food", note, new DateOnly(2026, 7, 19), ["kept tag"], false,
                    TransferToAccountId: target switch
                    {
                        "self" => newAccount.Id,
                        "foreign" => foreign.Id,
                        "missing" => Guid.Empty,
                        _ => null
                    });
            var oldAccounts = new TaskCompletionSource<IReadOnlyList<AccountSummaryDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var oldEdit = new TaskCompletionSource<TransactionDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
            var accountCalls = 0; var editCalls = 0; var categoryCalls = 0; var captureCalls = 0; var writes = 0;
            var accounts = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountService.GetAllAsync), method.Name);
                var call = ++accountCalls;
                var task = call == 1 && !holdEdit ? oldAccounts.Task : Task.FromResult<IReadOnlyList<AccountSummaryDto>>(
                    call == 1 ? [oldAccount] : [newAccount, foreign, compatible]);
                retained.Add(task); return task;
            });
            var transactions = RecordingServiceProxy.Create<ITransactionService>((method, args) =>
            {
                if (method.Name != nameof(ITransactionService.GetByIdAsync)) { writes++; throw new InvalidOperationException(method.Name); }
                editCalls++;
                var task = (Guid)args![0]! == oldId ? oldEdit.Task
                    : Task.FromResult<TransactionDto?>(Transaction(newId, newAccount, "new edit", 42m));
                retained.Add(task); return task;
            });
            var capture = RecordingServiceProxy.Create<ITransactionCaptureService>((method, _) =>
            {
                if (method.Name != nameof(ITransactionCaptureService.GetStateAsync)) { writes++; throw new InvalidOperationException(method.Name); }
                captureCalls++; var task = Task.FromResult(new TransactionCaptureStateDto([], [])); retained.Add(task); return task;
            });
            var categories = RecordingServiceProxy.Create<ICategoryPresentationService>((method, args) =>
            {
                Assert.Equal(nameof(ICategoryPresentationService.GetCatalogAsync), method.Name); categoryCalls++;
                var task = Task.FromResult(new CategoryPresentationCatalogDto((TransactionType)args![0]!, 0, 0, []));
                retained.Add(task); return task;
            });
            var view = new AddEditTransactionViewModel(new RecordingNavigationService(), transactions, capture,
                accounts, new FixedTimeProvider(), _work, categories);
            if (holdEdit) view.EditingId = oldId;
            Task? original = null, successor = null;
            try
            {
                original = view.OnNavigatedToAsync(); retained.Add(original); Assert.False(original.IsCompleted);
                Assert.Equal(holdEdit ? 1 : 0, editCalls); Assert.Equal(0, categoryCalls);
                var leave = view.OnNavigatedFromAsync(); retained.Add(leave); await leave;
                view.EditingId = holdEdit ? newId : null;
                successor = view.OnNavigatedToAsync(); retained.Add(successor); await successor;
                Assert.True(view.TryCapturePresentationVisit(out var newVisit));
                var currentAccounts = view.Accounts; var currentChoices = view.AccountChoices;
                var currentCategories = view.CategoryChoices;
                if (!holdEdit) { view.Note = "new manual note"; view.AmountText = "invalid new input"; }
                oldAccounts.TrySetResult([oldAccount]); oldEdit.TrySetResult(Transaction(oldId, oldAccount, "old edit", 99m));
                await original;
                Assert.True(view.IsCurrentPresentationVisit(newVisit));
                Assert.Same(currentAccounts, view.Accounts); Assert.Same(currentChoices, view.AccountChoices);
                Assert.Same(currentCategories, view.CategoryChoices); Assert.Equal(newAccount.Id, view.SelectedAccountId);
                Assert.Equal(compatible.Id, view.SelectedTransferAccount?.Id); Assert.Equal(Currency.INR, view.SelectedTransferAccount?.Currency);
                Assert.Equal(2, accountCalls); Assert.Equal(holdEdit ? 2 : 0, editCalls); Assert.Equal(1, categoryCalls);
                Assert.Equal(holdEdit ? 0 : 1, captureCalls); Assert.Equal(0, writes);
                Assert.Equal(holdEdit ? "new edit" : "new manual note", view.Note);
                Assert.Equal(holdEdit ? "42" : "invalid new input", view.AmountText);
                if (holdEdit)
                {
                    Assert.Equal(newId, view.EditingId); Assert.Equal(new DateOnly(2026, 7, 19), view.TransactionDate);
                    Assert.Equal("2026-07-19", view.TransactionDateText); Assert.Equal(["kept tag"], view.SelectedTags);
                    Assert.True(view.IsAdvancedExpanded); Assert.Contains("exact reversal", view.StatusText, StringComparison.Ordinal);
                }
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                oldAccounts.TrySetResult([oldAccount]); oldEdit.TrySetResult(Transaction(oldId, oldAccount, "old edit", 99m));
                retained.AddRange([oldAccounts.Task, oldEdit.Task, original, successor]);
                await JoinRecoveryTasksAsync(retained, assertion, null, cleanup);
                if (view.TryCapturePresentationVisit(out _))
                    try { var departure = view.OnNavigatedFromAsync(); retained.Add(departure); await departure; }
                    catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Load47_OrdinaryRequestedAccountPreservesCurrencyDateAndRawSplitInput(bool foreignDefault)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var defaultAccount = CreateAccount("Default account", foreignDefault ? Currency.EUR : Currency.INR);
            var requested = CreateAccount("Requested rupees", Currency.INR);
            var other = CreateAccount("Transfer rupees", Currency.INR);
            var archived = CreateAccount("Archived", Currency.INR) with { IsArchived = true };
            var defaults = new TransactionCaptureStateDto([new(TransactionType.Expense, defaultAccount.Id, "food", null)], []);
            var capture = new RecordingCaptureService(defaults); var transactions = new RecordingTransactionService();
            var view = CreateViewModel(transactions, capture, new(), [defaultAccount, other, requested, archived]);
            view.SelectedAccountId = requested.Id; view.Note = "unchanged raw note"; view.AmountText = "invalid raw amount";
            view.TransactionDateText = "invalid raw date"; var cachedDate = view.TransactionDate;
            view.IsSplit = true; var split = Assert.Single(view.SplitAllocations.Take(1)); split.AmountText = "invalid split";
            var rawSplit = split.AmountText; var cachedSplit = split.ParsedAmount;
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
            try
            {
                var entry = view.OnNavigatedToAsync(); retained.Add(entry); await entry;
                Assert.Equal([defaultAccount.Id, other.Id, requested.Id], view.Accounts.Select(account => account.Id));
                Assert.Equal(requested.Id, view.SelectedAccountId); Assert.Equal(requested.Id, view.SelectedAccount?.Id);
                Assert.Equal(other.Id, view.SelectedTransferAccount?.Id); Assert.Equal(Currency.INR, view.SelectedTransferAccount?.Currency);
                Assert.Equal("unchanged raw note", view.Note); Assert.Equal("invalid raw amount", view.AmountText);
                Assert.Equal("invalid raw date", view.TransactionDateText); Assert.Equal(cachedDate, view.TransactionDate);
                var currentSplit = view.SplitAllocations[0]; Assert.NotSame(split, currentSplit);
                Assert.Equal(rawSplit, currentSplit.AmountText); Assert.Equal(cachedSplit, currentSplit.ParsedAmount);
                Assert.Same(view.CategoryChoices, currentSplit.CategoryChoices);
                var currentCount = view.SplitAllocations.Count; var currentStatus = view.StatusText;
                split.RemoveCommand.Execute(null); // An old row alias is not a current removal intent.
                Assert.Equal(currentCount, view.SplitAllocations.Count); Assert.Equal(currentStatus, view.StatusText);
                Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls); Assert.Null(capture.RememberedDefault);
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                await JoinRecoveryTasksAsync(retained, assertion, null, cleanup);
                if (view.TryCapturePresentationVisit(out _))
                    try { var departure = view.OnNavigatedFromAsync(); retained.Add(departure); await departure; }
                    catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    [Theory]
    [InlineData("enumeration")]
    [InlineData("count")]
    public async Task Load47_BorrowedEditEnumerationAndCountStayBeforePublication(string boundary)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR); var id = Guid.NewGuid();
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
            var categoryCalls = 0; var editCalls = 0; var started = false; var changingObserved = false;
            var lateCountReads = 0; Task? successor = null;
            AddEditTransactionViewModel? view = null;
            TransactionSplitDto[] originalRows = [new(Guid.NewGuid(), "food", "Food", 99m, 0)];
            void EnterSuccessor()
            {
                if (started) return;
                started = true;
                var leave = view!.OnNavigatedFromAsync(); retained.Add(leave);
                view.EditingId = null; successor = view.OnNavigatedToAsync(); retained.Add(successor);
                view.Note = "successor after original enumeration";
            }
            var rows = RecordingServiceProxy.Create<IReadOnlyList<TransactionSplitDto>>((method, args) =>
            {
                if (method.Name == "get_Count")
                {
                    if (changingObserved) { lateCountReads++; EnterSuccessor(); }
                    return originalRows.Length;
                }
                Assert.True(method.Name is "GetEnumerator" or "get_Item");
                if (boundary == "enumeration") EnterSuccessor();
                if (method.Name == "get_Item") return originalRows[(int)args![0]!];
                return ((IEnumerable<TransactionSplitDto>)originalRows).GetEnumerator();
            });
            var dto = new TransactionDto(id, account.Id, account.Name, 99m, Currency.INR, TransactionType.Expense,
                "food", "Food", "old edit", new DateOnly(2026, 7, 19), [], false, SplitAllocations: rows);
            var transactions = RecordingServiceProxy.Create<ITransactionService>((method, _) =>
            {
                Assert.Equal(nameof(ITransactionService.GetByIdAsync), method.Name); editCalls++;
                var task = Task.FromResult<TransactionDto?>(dto); retained.Add(task); return task;
            });
            var categories = RecordingServiceProxy.Create<ICategoryPresentationService>((method, args) =>
            {
                Assert.Equal(nameof(ICategoryPresentationService.GetCatalogAsync), method.Name); categoryCalls++;
                var task = Task.FromResult(new CategoryPresentationCatalogDto((TransactionType)args![0]!, 0, 0, []));
                retained.Add(task); return task;
            });
            var capture = new RecordingCaptureService();
            view = new(new RecordingNavigationService(), transactions, capture, new StubAccountService([account]),
                new FixedTimeProvider(), _work, categories)
            { EditingId = id };
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            { if (args.PropertyName == nameof(AddEditTransactionViewModel.Note)) changingObserved = true; };
            view.PropertyChanging += changing;
            try
            {
                var original = view.OnNavigatedToAsync(); retained.Add(original); await original;
                Assert.Equal(1, editCalls); Assert.Equal(1, categoryCalls); // One eligible catalog; no read from a superseded continuation.
                Assert.Equal(0, lateCountReads); // The handover uses the staged concrete rows, never the supplier Count getter.
                if (boundary == "enumeration")
                {
                    Assert.True(started); Assert.NotNull(successor); await successor!;
                    Assert.Null(view.EditingId); Assert.Equal("successor after original enumeration", view.Note);
                }
                else
                {
                    Assert.True(changingObserved); Assert.False(started); Assert.Null(successor);
                    Assert.Equal(id, view.EditingId); Assert.Equal("old edit", view.Note);
                    Assert.True(view.IsSplit); Assert.Equal("99", Assert.Single(view.SplitAllocations).AmountText);
                }
                Assert.Equal(account.Id, view.SelectedAccountId); Assert.Null(capture.RememberedDefault);
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                view.PropertyChanging -= changing;
                retained.Add(successor); await JoinRecoveryTasksAsync(retained, assertion, null, cleanup);
                if (view.TryCapturePresentationVisit(out _))
                    try { var leave = view.OnNavigatedFromAsync(); retained.Add(leave); await leave; }
                    catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    [Fact]
    public async Task Load47_NotificationAndRetiredResetFailuresKeepOriginalOrder()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR);
            var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
            var view = CreateViewModel(transactions, capture, new(), [account]);
            var oldAccounts = view.Accounts;
            var first = new IOException("Original loaded Accounts notification");
            var later = new InvalidOperationException("Original retired Accounts reset");
            System.ComponentModel.PropertyChangedEventHandler notification = (_, args) =>
            { if (args.PropertyName == nameof(AddEditTransactionViewModel.Accounts)) throw first; };
            System.Collections.Specialized.NotifyCollectionChangedEventHandler reset = (_, args) =>
            { if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) throw later; };
            view.PropertyChanged += notification; oldAccounts.CollectionChanged += reset;
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null, observed = null;
            try
            {
                var original = view.OnNavigatedToAsync(); retained.Add(original);
                observed = await Record.ExceptionAsync(() => original);
                var ordered = Assert.IsType<AggregateException>(observed);
                Assert.Collection(ordered.InnerExceptions, error => Assert.Same(first, error), error => Assert.Same(later, error));
                Assert.NotSame(oldAccounts, view.Accounts); Assert.Equal(account.Id, Assert.Single(view.Accounts).Id);
                Assert.Equal(account.Id, view.SelectedAccountId); Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls);
                Assert.Null(capture.RememberedDefault);
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                view.PropertyChanged -= notification; oldAccounts.CollectionChanged -= reset;
                await JoinRecoveryTasksAsync(retained, assertion, observed, cleanup);
                if (view.TryCapturePresentationVisit(out _))
                    try { var leave = view.OnNavigatedFromAsync(); retained.Add(leave); await leave; }
                    catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    // Source46: two definitions/seven invocations, sharing the same real visit and Task owners. UNCOMPILED_UNRUN.
    [Theory]
    [InlineData("token-complete")]
    [InlineData("token-held")]
    [InlineData("draft-notice")]
    [InlineData("collection-reset")]
    [InlineData("property-notice")]
    [InlineData("throwing-token")]
    public async Task Departure46_OldTailCannotOverwriteCallbackCreatedSuccessor(string scenario)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR);
            IReadOnlyList<AccountSummaryDto> accounts = [account];
            var nextAccounts = new TaskCompletionSource<IReadOnlyList<AccountSummaryDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var accountTasks = new List<Task<IReadOnlyList<AccountSummaryDto>>>();
            var accountCalls = 0;
            var accountService = RecordingServiceProxy.Create<IAccountService>((method, _) =>
            {
                Assert.Equal(nameof(IAccountService.GetAllAsync), method.Name);
                var actual = ++accountCalls == 2 && scenario == "token-held" ? nextAccounts.Task : Task.FromResult(accounts);
                accountTasks.Add(actual); return actual;
            });
            var transactions = new RecordingTransactionService();
            var capture = new RecordingCaptureService(new([], [CreateRecoveryTemplate(account, "Persisted template")]));
            var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var unlocked = new AppLockState(TimeProvider.System); unlocked.Configure(false);
            var view = new AddEditTransactionViewModel(new RecordingNavigationService(), transactions, capture,
                accountService, new FixedTimeProvider(), _work, formRecoveryStores: factory,
                recoveryLockState: unlocked, recoveryRetentionScope: scope);
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
            Task? successorEntry = null, departure = null;
            CancellationTokenRegistration primary = default, secondary = default;
            System.ComponentModel.PropertyChangedEventHandler? propertyHandler = null;
            System.Collections.Specialized.NotifyCollectionChangedEventHandler? collectionHandler = null;
            System.Collections.ObjectModel.ObservableCollection<string>? oldTags = null;
            var started = false; PresentationVisitSnapshot successor = default;
            var firstCallback = new IOException("First original cancellation callback");
            var laterCallback = new InvalidOperationException("Later original cancellation callback");
            var callbackOrder = new List<Exception>();
            try
            {
                var entry = view.OnNavigatedToAsync(); retained.Add(entry); await entry;
                SeedDeparture46PrivateInput(view);
                var reader = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var oldSession, out var oldBorrow));
                Assert.NotNull(oldSession); Assert.NotNull(oldBorrow);
                Assert.Equal("private old note", oldBorrow.Snapshot.ImmutablePayload.ImmutableRawInput.Note);
                Assert.True(oldSession.TryReturnSnapshotBorrow(oldBorrow, view, reader));
                var oldDraft = view.DraftRecovery; // Exercise actual detachment publication, never a fake callback hook.
                Assert.True(view.TryCapturePresentationVisit(out var oldVisit));
                oldTags = view.SelectedTags;
                void EnterSuccessor()
                {
                    if (started) return;
                    started = true;
                    AssertDeparture46PrivacyCleared(view); // New navigation does not itself reset these old raw fields.
                    successorEntry = view.OnNavigatedToAsync(); retained.Add(successorEntry);
                    Assert.True(view.TryCapturePresentationVisit(out successor));
                    view.Note = "successor note"; view.AmountText = "62.5"; view.Amount = 62.5m;
                    view.CorrectionReason = "successor reason"; view.TemplateName = "successor template";
                    view.TagInput = "successor tag"; view.CalculatorContext = "successor calculator";
                    view.SelectedTags.Add("successor selected tag"); view.StatusText = "successor status";
                }
                if (scenario is "token-complete" or "token-held") primary = oldVisit.Token.Register(EnterSuccessor);
                else if (scenario == "throwing-token")
                {
                    secondary = oldVisit.Token.Register(() => { callbackOrder.Add(laterCallback); throw laterCallback; });
                    primary = oldVisit.Token.Register(() => { EnterSuccessor(); callbackOrder.Add(firstCallback); throw firstCallback; });
                }
                else if (scenario == "collection-reset")
                {
                    collectionHandler = (_, args) => { if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) EnterSuccessor(); };
                    oldTags.CollectionChanged += collectionHandler;
                }
                else
                {
                    propertyHandler = (_, args) =>
                    {
                        if (scenario == "draft-notice" ? args.PropertyName == nameof(AddEditTransactionViewModel.DraftRecovery)
                            : args.PropertyName is nameof(AddEditTransactionViewModel.Note) or "" or null) EnterSuccessor();
                    };
                    view.PropertyChanged += propertyHandler;
                }
                var originalFailure = Record.Exception(() => { departure = view.OnNavigatedFromAsync(); });
                if (departure is not null) retained.Add(departure);
                if (scenario == "throwing-token")
                {
                    Assert.Null(departure); // Preserve the real original synchronous no-Task throw.
                    var cancellation = Assert.IsType<AggregateException>(originalFailure);
                    Assert.Collection(callbackOrder, error => Assert.Same(firstCallback, error), error => Assert.Same(laterCallback, error));
                    Assert.Collection(cancellation.InnerExceptions, error => Assert.Same(firstCallback, error), error => Assert.Same(laterCallback, error));
                }
                else { Assert.Null(originalFailure); Assert.NotNull(departure); await departure; }
                Assert.True(started); Assert.NotNull(successorEntry);
                Assert.True(oldVisit.Token.IsCancellationRequested); Assert.False(view.IsCurrentPresentationVisit(oldVisit));
                Assert.True(view.IsCurrentPresentationVisit(successor)); Assert.Equal(2, accountCalls);
                if (scenario == "token-held")
                {
                    Assert.Same(nextAccounts.Task, accountTasks[1]); Assert.False(successorEntry!.IsCompleted);
                    Assert.Equal("successor note", view.Note); Assert.Equal("successor status", view.StatusText);
                }
                nextAccounts.TrySetResult(accounts); await successorEntry!;
                Assert.True(view.IsCurrentPresentationVisit(successor));
                Assert.Equal("successor note", view.Note); Assert.Equal("62.5", view.AmountText); Assert.Equal(62.5m, view.Amount);
                Assert.Equal("successor reason", view.CorrectionReason); Assert.Equal("successor template", view.TemplateName);
                Assert.Equal("successor tag", view.TagInput); Assert.Equal("successor calculator", view.CalculatorContext);
                Assert.Equal(["successor selected tag"], view.SelectedTags);
                Assert.Equal(scenario == "token-held" ? string.Empty : "successor status", view.StatusText); // The current held load legitimately publishes its own final status.
                Assert.NotSame(oldDraft, view.DraftRecovery);
                Assert.False(view.IsSaving); Assert.False(view.IsRecordSaved); Assert.False(view.IsConfirming);
                Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls); Assert.Null(capture.RememberedDefault);
                Assert.Equal(0, capture.SavedTemplateCalls); Assert.Empty(capture.DeletedTemplateIds);
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                if (propertyHandler is not null) view.PropertyChanged -= propertyHandler;
                if (collectionHandler is not null && oldTags is not null) oldTags.CollectionChanged -= collectionHandler;
                try { primary.Dispose(); } catch (Exception error) { cleanup.Add(error); }
                try { secondary.Dispose(); } catch (Exception error) { cleanup.Add(error); }
                nextAccounts.TrySetResult(accounts);
                retained.AddRange(accountTasks); retained.AddRange([successorEntry, departure]);
                await JoinRecoveryTasksAsync(retained, assertion, null, cleanup);
                if (view.TryCapturePresentationVisit(out _))
                {
                    try { var finalDeparture = view.OnNavigatedFromAsync(); retained.Add(finalDeparture); await finalDeparture; }
                    catch (Exception error) { cleanup.Add(error); }
                }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    [Fact]
    public async Task Departure46_OrdinaryLeaveClearsOldRawWithoutChangingDateOrEditPolicy()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
            var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var view = CreateOwnedRecoveryView(transactions, capture, factory, scope, _work, [CreateAccount("Daily", Currency.INR)]);
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
            try
            {
                var entry = view.OnNavigatedToAsync(); retained.Add(entry); await entry;
                SeedDeparture46PrivateInput(view);
                var dateText = view.TransactionDateText; var date = view.TransactionDate; var editing = view.EditingId;
                Assert.True(view.TryCapturePresentationVisit(out var owner));
                var reader = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrow));
                Assert.NotNull(session); Assert.NotNull(borrow);
                Assert.Equal("private old note", borrow.Snapshot.ImmutablePayload.ImmutableRawInput.Note);
                Assert.True(session.TryReturnSnapshotBorrow(borrow, view, reader));
                var departure = view.OnNavigatedFromAsync(); retained.Add(departure); await departure;
                AssertDeparture46PrivacyCleared(view); Assert.False(view.TryCapturePresentationVisit(out _));
                Assert.True(owner.Token.IsCancellationRequested); Assert.False(view.IsCurrentPresentationVisit(owner));
                Assert.Equal(dateText, view.TransactionDateText); Assert.Equal(date, view.TransactionDate); Assert.Equal(editing, view.EditingId);
                Assert.Equal(0, scope.ChargedCustodyFrames); Assert.NotNull(view.LastClosedRecoveryInputReceipt);
                Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls); Assert.Null(capture.RememberedDefault);
            }
            catch (Exception error) { assertion = error; }
            finally { await JoinRecoveryTasksAsync(retained, assertion, null, cleanup); }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    private static void SeedDeparture46PrivateInput(AddEditTransactionViewModel view)
    {
        view.CalculatorInputCommand.Execute("C"); view.CalculatorInputCommand.Execute("7"); view.CalculatorInputCommand.Execute("+");
        view.AmountText = "91.25"; view.Amount = 91.25m; view.Note = "private old note";
        view.CorrectionReason = "private old reason"; view.TemplateName = "private old template";
        view.SelectedTags.Add("private old tag"); view.TagInput = "private old pending tag";
        view.IsSplit = true; Assert.NotEmpty(view.SplitAllocations);
        view.SplitAllocations[0].AmountText = "private old split";
        view.IsConfirming = true; view.IsSaving = true; view.IsRecordSaved = true;
        view.StatusText = "private old status"; view.ConfirmationSummary = "private old confirmation";
    }

    private static void AssertDeparture46PrivacyCleared(AddEditTransactionViewModel view)
    {
        var raw = view.CaptureRawRecoveryInput();
        Assert.Null(raw.Note); Assert.Equal("0", raw.AmountText); Assert.Equal(0m, raw.CachedAmount);
        Assert.Equal(string.Empty, raw.CorrectionReason); Assert.Equal(string.Empty, raw.TemplateName); Assert.Equal(string.Empty, raw.TagInput);
        Assert.Empty(raw.SelectedTags); Assert.Empty(raw.SplitAllocations); Assert.False(raw.IsSplit);
        Assert.Equal(string.Empty, raw.CalculatorContext); Assert.Null(raw.CalculatorAccumulator); Assert.Null(raw.CalculatorOperator);
        Assert.False(raw.CalculatorStartsNewEntry); Assert.False(raw.IsSaving); Assert.False(raw.IsRecordSaved); Assert.False(raw.IsConfirming);
        Assert.Null(view.SelectedAccount); Assert.Null(view.SelectedAccountId); Assert.Null(view.SelectedTransferAccount);
        Assert.Null(view.SelectedCategory); Assert.Equal(string.Empty, view.Category);
        Assert.Empty(view.Accounts); Assert.Empty(view.AccountChoices); Assert.Empty(view.CategoryChoices); Assert.Empty(view.Templates);
        Assert.Equal(string.Empty, view.ConfirmationSummary); Assert.Equal(string.Empty, view.StatusText);
    }

    // SAME .37 opt-in source cases only; old legacy fixtures remain literal. UNCOMPILED_UNRUN.
    [Theory]
    [InlineData("saved")]
    [InlineData("corrected")]
    [InlineData("defaults-failed")]
    public async Task OwnedRecoveryFinancialOutcome_UsesActualPostludeAndNeverReplays(string outcome)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR); var id = Guid.NewGuid();
            var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var correct = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var failure = new IOException("Original unresolved preference failure");
            var transactions = new RecordingTransactionService
            {
                AddCompletion = add,
                CorrectCompletion = correct,
                EditedTransaction = new TransactionDto(id, account.Id, account.Name, 100m, Currency.INR,
                    TransactionType.Expense, "food", "Food", "Original", new DateOnly(2026, 8, 2), [], false),
            };
            var capture = new RecordingCaptureService { RememberFailure = outcome == "defaults-failed" ? failure : null };
            var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var view = CreateOwnedRecoveryView(transactions, capture, factory, scope, _work, [account]);
            if (outcome == "corrected") view.EditingId = id;
            await view.OnNavigatedToAsync(); view.AmountText = "100"; view.CorrectionReason = "Original correction";
            await view.SaveCommand.ExecuteAsync(null);
            var reader = new object();
            AddEditTransactionViewModel.OriginalTransactionRead? read = null;
            FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
            OriginalActionFullTaskObserver? observer = null;
            Task? command = null, full = null, body = null, postlude = null, postludeBody = null;
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
            try
            {
                command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
                Assert.True(view.UsesOwnedRecovery); Assert.Same(scope, view.OriginalRecoveryRetentionScope);
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read));
                var issued = Assert.IsType<AddEditTransactionViewModel.OriginalTransactionRead>(read);
                custody = issued.Custody; observer = custody.ActionObserver;
                full = custody.ActionFullTask; body = custody.ActionBodyTask;
                postlude = custody.ActionPostludeTask; postludeBody = custody.ActionPostludeBodyTask;
                retained.AddRange([full, body, postlude, postludeBody, custody.ActionCallerTask,
                    observer?.ActualObserverTask, observer?.ActualObserverBodyTask]);
                Assert.NotNull(full); Assert.NotNull(body); Assert.NotNull(postlude); Assert.NotNull(postludeBody); Assert.NotNull(observer);
                Assert.NotSame(full, postlude); Assert.NotSame(observer!.ActualObserverTask, postlude);
                Assert.Same(full, observer.ActualOriginalTask); Assert.Same(full, custody.ActionFrame!.ActualFullTask);
                await AwaitOwnedFinancialEntryAsync(view, outcome == "corrected" ? correct.Task : add.Task);
                Assert.False(full!.IsCompleted); Assert.False(postlude!.IsCompleted);
                Assert.Equal(1, scope.ChargedCustodyFrames); // Captured child borrow adds no second charge.
                add.TrySetResult(id); correct.TrySetResult();
                await command; await full; await observer.ActualObserverTask!; await postlude;
                Assert.True(body!.IsCompleted); Assert.True(postludeBody!.IsCompleted);
                Assert.True(custody.OriginalAndObserverReturnsJoined);
                Assert.Null(view.LastResolvedRecoveryReceipt); // The issued reader still owns final use.
                Assert.Equal(1, scope.ChargedCustodyFrames);
                if (outcome == "defaults-failed")
                {
                    Assert.True(observer.OriginalAwaitSucceeded); Assert.Null(observer.OriginalFailure);
                    Assert.Contains("defaults could not be updated", view.StatusText, StringComparison.Ordinal);
                }
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                add.TrySetResult(id); correct.TrySetResult();
                retained.AddRange([add.Task, correct.Task, command, full, body, postlude, postludeBody,
                    observer?.ActualObserverTask, observer?.ActualObserverBodyTask]);
                await JoinRecoveryTasksAsync(retained, assertion, outcome == "defaults-failed" ? failure : null, cleanup);
                // No later observer/frame/Task use is derived from this read after final return.
                if (read is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(read, reader)); } catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
            var rootless = Assert.IsType<FormRecoveryActions<TransactionFormRawInput>.OriginalWork>(custody);
            if (outcome == "defaults-failed")
            {
                // Fault alone does not resolve the preference effect; no synthetic test ACK.
                Assert.Null(view.LastResolvedRecoveryReceipt); Assert.Null(rootless.ActionRetirementReceipt);
                Assert.Equal(1, scope.ChargedCustodyFrames); Assert.True(rootless.HasOriginalCustody);
                Assert.Equal(0, scope.AcknowledgedHistoryCount);
            }
            else
            {
                Assert.NotNull(view.LastResolvedRecoveryReceipt); Assert.NotNull(rootless.ActionRetirementReceipt);
                Assert.Equal(0, scope.ChargedCustodyFrames); Assert.Equal(1, scope.AcknowledgedHistoryCount);
                Assert.False(rootless.HasOriginalCustody); // Late reader return also releases the terminal postlude root.
            }
            Assert.True(view.IsRecordSaved); Assert.False(view.CanSaveRecord);
            view.StatusText = string.Empty; view.KeepEditingCommand.Execute(null); view.CalculatorInputCommand.Execute("C");
            Assert.Contains(outcome == "corrected" ? "Correction saved" : "Transaction saved", view.StatusText, StringComparison.Ordinal);
            await view.SaveCommand.ExecuteAsync(null); await view.ConfirmSaveCommand.ExecuteAsync(null);
            Assert.Equal(outcome == "corrected" ? 0 : 1, transactions.AddCalls);
            Assert.Equal(outcome == "corrected" ? 1 : 0, transactions.CorrectCalls);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnedRecoveryHeldDomainOrDefault_KeepsOriginalObserverPostludeAndDrain(bool holdDefault)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR); var id = Guid.NewGuid();
            var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var defaults = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var defaultEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var transactions = new RecordingTransactionService { AddCompletion = add };
            var capture = new RecordingCaptureService { RememberCompletion = defaults, OnRemember = _ => defaultEntered.TrySetResult() };
            var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var view = CreateOwnedRecoveryView(transactions, capture, factory, scope, _work, [account]);
            await view.OnNavigatedToAsync(); view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
            var reader = new object(); AddEditTransactionViewModel.OriginalTransactionRead? read = null;
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
            Task? command = null, full = null, postlude = null, drain = null; OriginalActionFullTaskObserver? observer = null;
            try
            {
                command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read));
                var custody = Assert.IsType<AddEditTransactionViewModel.OriginalTransactionRead>(read).Custody;
                full = Assert.IsAssignableFrom<Task>(custody.ActionFullTask);
                postlude = Assert.IsAssignableFrom<Task>(custody.ActionPostludeTask); observer = custody.ActionObserver;
                retained.AddRange([full, postlude, custody.ActionBodyTask, custody.ActionPostludeBodyTask,
                    custody.ActionCallerTask, observer?.ActualObserverTask, observer?.ActualObserverBodyTask]);
                await AwaitOwnedFinancialEntryAsync(view, add.Task);
                if (holdDefault)
                {
                    add.TrySetResult(id); await defaultEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.Same(defaults.Task, custody.ActionDefaultTask); Assert.True(view.IsRecordSaved);
                }
                else Assert.Same(add.Task, custody.ActionDomainTask);
                Assert.False(full.IsCompleted); Assert.False(postlude.IsCompleted);
                Assert.False(observer!.ActualObserverTask!.IsCompleted);
                Assert.Null(view.LastResolvedRecoveryReceipt); Assert.Equal(1, scope.ChargedCustodyFrames);
                drain = _work.CloseAdmission(); retained.Add(drain); Assert.False(drain.IsCompleted);
                add.TrySetResult(id); defaults.TrySetResult();
                await command; await full; await observer.ActualObserverTask; await postlude; await drain;
                Assert.Equal(1, transactions.AddCalls); Assert.False(view.CanSaveRecord);
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                add.TrySetResult(id); defaults.TrySetResult();
                retained.AddRange([add.Task, defaults.Task, command, full, postlude, drain,
                    observer?.ActualObserverTask, observer?.ActualObserverBodyTask]);
                await JoinRecoveryTasksAsync(retained, assertion, null, cleanup);
                if (read is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(read, reader)); } catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task OwnedRecoveryActualWorkAdmissionRefusal_NeverEntersFinancialProducer(int capacity)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            using var work = new Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime(capacity: capacity);
            var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
            var view = CreateOwnedRecoveryView(transactions, capture, factory, scope, work, [CreateAccount("Daily", Currency.INR)]);
            await view.OnNavigatedToAsync(); view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
            var reader = new object(); AddEditTransactionViewModel.OriginalTransactionRead? read = null;
            Task? command = null, drain = null; Exception? observed = null, assertion = null;
            var retained = new List<Task?>(); var cleanup = new List<Exception>();
            try
            {
                command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
                var custody = Assert.IsType<FormRecoveryActions<TransactionFormRawInput>.OriginalWork>(view.LastOriginalActionCustody);
                if (capacity == 2) Assert.True(view.TryBorrowLastOriginalAction(reader, out read));
                var observation = Assert.IsType<OriginalActionFullTaskObserver>(custody.ActionObserver);
                retained.AddRange([observation.ActualOriginalTask, observation.ActualObserverTask,
                    observation.ActualObserverBodyTask, custody.ActionPostludeTask,
                    custody.ActionPostludeBodyTask, custody.ActionCallerTask]);
                observed = await Record.ExceptionAsync(() => command);
                Assert.IsType<InvalidOperationException>(observed);
                Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls);
                Assert.Null(capture.RememberedDefault); Assert.Equal(0, capture.SavedTemplateCalls);
                Assert.Null(custody.ActionBodyTask); Assert.Null(observation.BeforeOriginalTaskFailure);
                if (capacity == 1)
                {
                    // The prefunded postlude entered; the next observer admission refused before any context.
                    Assert.False(observation.HasObserverAdmission); Assert.False(observation.OriginalAwaitCompleted);
                    Assert.Null(observation.ActualOriginalTask); Assert.Same(observed, observation.ObserverAdmissionFailure);
                    Assert.True(custody.UnusedAdmissionAwaitingSettlement); Assert.Null(custody.UnusedAdmissionReleased);
                    Assert.Null(custody.ActionFrame); Assert.Equal(1, scope.ChargedCustodyFrames);
                    Assert.True(custody.HasOriginalCustody); // The observed admission error still owns its charged raw prefix.
                }
                else
                {
                    // Postlude and observer entered; the THIRD original admission returned its real refusal Task.
                    var original = Assert.IsAssignableFrom<Task>(observation.ActualOriginalTask);
                    Assert.True(observation.HasObserverAdmission); Assert.True(observation.OriginalAwaitCompleted);
                    Assert.True(original.IsFaulted); Assert.Same(original, custody.ActionFullTask);
                    Assert.Same(observed, observation.OriginalFailure); Assert.Null(custody.UnusedAdmissionReleased);
                    Assert.NotNull(custody.ActionFrame); Assert.Equal(1, scope.ChargedCustodyFrames);
                    Assert.True(custody.HasOriginalCustody); Assert.Null(view.LastResolvedRecoveryReceipt);
                }
                drain = work.CloseAdmission(); retained.Add(drain); await drain;
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                drain ??= work.CloseAdmission(); retained.Add(drain);
                await JoinRecoveryTasksAsync(retained, assertion, observed, cleanup);
                try { await work.RequestStop(); } catch (Exception error) { cleanup.Add(error); }
                if (read is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(read, reader)); } catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    [Fact]
    public async Task OwnedRecoverySameFamilyOldVisitsAndNewOwners_RefuseFourthUnresolvedAction()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var account = CreateAccount("Daily", Currency.INR);
            var releases = Enumerable.Range(0, 3).Select(_ => new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
            var reads = new List<(AddEditTransactionViewModel View, object Reader, AddEditTransactionViewModel.OriginalTransactionRead Read)>();
            var views = new List<AddEditTransactionViewModel>(); var services = new List<RecordingTransactionService>();
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null, refusedOutcome = null;
            try
            {
                for (var i = 0; i < 3; i++)
                {
                    var service = new RecordingTransactionService { AddCompletion = releases[i] }; services.Add(service);
                    var view = CreateOwnedRecoveryView(service, new(), factory, scope, _work, [account]); views.Add(view);
                    await view.OnNavigatedToAsync(); view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
                    var command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
                    var reader = new object(); Assert.True(view.TryBorrowLastOriginalAction(reader, out var read));
                    var issued = Assert.IsType<AddEditTransactionViewModel.OriginalTransactionRead>(read);
                    reads.Add((view, reader, issued)); var custody = issued.Custody;
                    retained.AddRange([custody.ActionFullTask, custody.ActionBodyTask, custody.ActionPostludeTask,
                        custody.ActionPostludeBodyTask, custody.ActionCallerTask, custody.ActionObserver?.ActualObserverTask,
                        custody.ActionObserver?.ActualObserverBodyTask]);
                    await AwaitOwnedFinancialEntryAsync(view, releases[i].Task);
                    Assert.Equal(1, service.AddCalls); Assert.False(command.IsCompleted);
                    var leave = view.OnNavigatedFromAsync(); retained.Add(leave); await leave;
                    Assert.Equal(i + 1, scope.ChargedCustodyFrames); // Departure does not refund old work.
                }
                var refusedService = new RecordingTransactionService();
                var refused = CreateOwnedRecoveryView(refusedService, new(), factory, scope, _work, [account]);
                await refused.OnNavigatedToAsync(); refused.AmountText = "100"; await refused.SaveCommand.ExecuteAsync(null);
                var attempt = refused.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(attempt);
                refusedOutcome = await Record.ExceptionAsync(() => attempt);
                if (refusedOutcome is not null) Assert.IsType<InvalidOperationException>(refusedOutcome); // Preserve the actual refused outcome.
                Assert.Equal(0, refusedService.AddCalls + refusedService.CorrectCalls);
                Assert.Equal(3, scope.ChargedCustodyFrames); Assert.Null(refused.LastOriginalActionCustody);
                var observation = refused.LastOriginalFullTaskObservation;
                retained.AddRange([observation?.ActualOriginalTask, observation?.ActualObserverTask,
                    observation?.ActualObserverBodyTask, refused.LastOriginalActionCustody?.ActionPostludeTask,
                    refused.LastOriginalActionCustody?.ActionPostludeBodyTask]);
                Assert.All(factory.Receivers, receiver => Assert.Equal(0, receiver.ReadStarts + receiver.ChangeReserves));
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                foreach (var release in releases) release.TrySetResult(Guid.NewGuid());
                retained.AddRange(releases.Select(x => x.Task));
                await JoinRecoveryTasksAsync(retained, assertion, refusedOutcome, cleanup);
                foreach (var item in reads)
                    try { Assert.True(item.View.ReturnOriginalActionRead(item.Read, item.Reader)); } catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OwnedRecoveryCleanTemplateRetirement_ReplacesHistoryWithoutErasingFinancialOutcome(
        bool defaultsFail, bool deleteTemplate)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var account = CreateAccount("Daily", Currency.INR); var id = Guid.NewGuid();
            var template = CreateRecoveryTemplate(account, "Original template");
            var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            var savedTemplate = new TaskCompletionSource<TransactionCaptureTemplateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var deletedTemplate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var templateEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var failure = new IOException("Unresolved original preference effect");
            var transactions = new RecordingTransactionService { AddCompletion = add };
            var capture = new RecordingCaptureService(new([], [template]))
            {
                RememberFailure = defaultsFail ? failure : null,
                TemplateCompletion = savedTemplate,
                DeleteCompletion = deletedTemplate,
                OnTemplateStart = () => templateEntered.TrySetResult(),
                OnDeleteStart = () => templateEntered.TrySetResult(),
            };
            var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var view = CreateOwnedRecoveryView(transactions, capture, factory, scope, _work, [account]);
            await view.OnNavigatedToAsync(); view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
            var financialReader = new object(); var templateReader = new object();
            AddEditTransactionViewModel.OriginalTransactionRead? financialRead = null, templateRead = null;
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
            try
            {
                var save = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(save);
                Assert.True(view.TryBorrowLastOriginalAction(financialReader, out financialRead));
                var financial = Assert.IsType<AddEditTransactionViewModel.OriginalTransactionRead>(financialRead).Custody;
                var financialFull = Assert.IsAssignableFrom<Task>(financial.ActionFullTask);
                var financialPostlude = Assert.IsAssignableFrom<Task>(financial.ActionPostludeTask);
                var financialObserver = Assert.IsType<OriginalActionFullTaskObserver>(financial.ActionObserver);
                retained.AddRange([financialFull, financial.ActionBodyTask, financialPostlude, financial.ActionPostludeBodyTask,
                    financial.ActionCallerTask, financialObserver.ActualObserverTask, financialObserver.ActualObserverBodyTask]);
                await AwaitOwnedFinancialEntryAsync(view, add.Task);
                Assert.Same(add.Task, financial.ActionDomainTask); Assert.False(financialFull.IsCompleted);
                add.TrySetResult(id); await save; await financialFull; await financialPostlude;
                await JoinRecoveryTasksAsync(retained, null, defaultsFail ? failure : null, cleanup); retained.Clear();
                Assert.True(view.ReturnOriginalActionRead(financialRead!, financialReader)); financialRead = null;
                Assert.Equal(defaultsFail ? 1 : 0, scope.ChargedCustodyFrames);
                Assert.Equal(defaultsFail ? 0 : 1, scope.AcknowledgedHistoryCount);
                Assert.Equal(defaultsFail, financial.HasOriginalCustody);
                var previousReceipt = view.LastResolvedRecoveryReceipt;
                Assert.True(view.IsRecordSaved); Assert.False(view.CanSaveRecord);

                // A later template action uses the same C/H family but never replaces the financial guard.
                view.TemplateName = "New template";
                var change = deleteTemplate ? Assert.Single(view.Templates).DeleteCommand.ExecuteAsync(null)
                    : view.SaveTemplateCommand.ExecuteAsync(null);
                retained.Add(change);
                Assert.True(view.TryBorrowLastOriginalAction(templateReader, out templateRead));
                var current = Assert.IsType<AddEditTransactionViewModel.OriginalTransactionRead>(templateRead).Custody;
                var full = Assert.IsAssignableFrom<Task>(current.ActionFullTask);
                var postlude = Assert.IsAssignableFrom<Task>(current.ActionPostludeTask);
                var observer = Assert.IsType<OriginalActionFullTaskObserver>(current.ActionObserver);
                retained.AddRange([full, current.ActionBodyTask, postlude, current.ActionPostludeBodyTask,
                    current.ActionCallerTask, observer.ActualObserverTask, observer.ActualObserverBodyTask]);
                await templateEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)); // Real entry progress, not Task settlement.
                var child = deleteTemplate ? (Task)deletedTemplate.Task : savedTemplate.Task;
                Assert.Same(child, current.ActionDomainTask); Assert.False(full.IsCompleted); Assert.False(postlude.IsCompleted);
                Assert.Equal(defaultsFail ? 2 : 1, scope.ChargedCustodyFrames);
                Assert.Same(full, observer.ActualOriginalTask);
                savedTemplate.TrySetResult(template); deletedTemplate.TrySetResult();
                await change; await full; await observer.ActualObserverTask!; await postlude;
                await JoinRecoveryTasksAsync(retained, null, null, cleanup); retained.Clear();
                Assert.True(view.ReturnOriginalActionRead(templateRead!, templateReader)); templateRead = null;
                Assert.NotNull(view.LastResolvedRecoveryReceipt);
                Assert.NotSame(previousReceipt, view.LastResolvedRecoveryReceipt);
                Assert.NotNull(current.ActionRetirementReceipt); Assert.False(current.HasOriginalCustody);
                Assert.Equal(defaultsFail ? 1 : 0, scope.ChargedCustodyFrames);
                Assert.Equal(1, scope.AcknowledgedHistoryCount); // Latest acknowledged description only, not the old graph.
                Assert.Equal(defaultsFail, financial.HasOriginalCustody);
                if (defaultsFail) Assert.Null(financial.ActionRetirementReceipt);
                var reader = new object();
                Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrow));
                Exception? readerFailure = null;
                try
                {
                    var latest = Assert.Single(borrow!.Snapshot.ImmutablePayload.Submissions);
                    Assert.Equal(FormSubmissionDescription.Returned, latest.Description);
                    Assert.Equal("New template", latest.ImmutableInput.TemplateName);
                }
                catch (Exception error) { readerFailure = error; }
                finally
                {
                    try { Assert.True(session!.TryReturnSnapshotBorrow(borrow!, view, reader)); }
                    catch (Exception error) { cleanup.Add(error); }
                }
                if (readerFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(readerFailure).Throw();
                Assert.Equal(defaultsFail ? 1 : 0, scope.ChargedCustodyFrames);
                Assert.True(view.IsRecordSaved); Assert.False(view.CanSaveRecord);
                view.StatusText = string.Empty; view.KeepEditingCommand.Execute(null);
                var review = view.SaveCommand.ExecuteAsync(null); retained.Add(review); await review;
                var retry = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(retry); await retry;
                Assert.Contains("Transaction saved", view.StatusText, StringComparison.Ordinal);
                Assert.Equal(1, transactions.AddCalls); Assert.Equal(0, transactions.CorrectCalls);
                Assert.Equal(deleteTemplate ? 0 : 1, capture.SavedTemplateCalls);
                Assert.Equal(deleteTemplate ? new[] { template.Id } : Array.Empty<Guid>(), capture.DeletedTemplateIds);
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                add.TrySetResult(id); savedTemplate.TrySetResult(template); deletedTemplate.TrySetResult();
                retained.AddRange([add.Task, savedTemplate.Task, deletedTemplate.Task]);
                await JoinRecoveryTasksAsync(retained, assertion, defaultsFail ? failure : null, cleanup);
                if (templateRead is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(templateRead, templateReader)); } catch (Exception error) { cleanup.Add(error); }
                if (financialRead is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(financialRead, financialReader)); } catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    [Fact]
    public async Task OwnedRecoveryUnknownSynchronousFinancialThrow_StaysChargedAndCannotRepeat()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var failure = new IOException("Original unknown financial invocation outcome");
            var transactions = new RecordingTransactionService { AddInvocationFailure = failure };
            var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var view = CreateOwnedRecoveryView(transactions, new(), factory, scope, _work, [CreateAccount("Daily", Currency.INR)]);
            await view.OnNavigatedToAsync(); view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
            var reader = new object(); AddEditTransactionViewModel.OriginalTransactionRead? read = null;
            var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
            try
            {
                var command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command); await command;
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read));
                var custody = Assert.IsType<AddEditTransactionViewModel.OriginalTransactionRead>(read).Custody;
                retained.AddRange([custody.ActionFullTask, custody.ActionBodyTask, custody.ActionPostludeTask,
                    custody.ActionPostludeBodyTask, custody.ActionCallerTask, custody.ActionObserver?.ActualObserverTask,
                    custody.ActionObserver?.ActualObserverBodyTask]);
                await custody.ActionPostludeTask!;
                Assert.Same(failure, custody.ActionFrame!.FirstFailure);
                Assert.False(custody.ActionFrame.OriginalReturnObserved);
                Assert.Null(custody.ActionDomainTask); Assert.Null(view.LastResolvedRecoveryReceipt);
                Assert.Equal(1, scope.ChargedCustodyFrames); Assert.True(custody.HasOriginalCustody);
                Assert.False(view.IsRecordSaved); Assert.False(view.CanSaveRecord);
                Assert.Contains("not confirmed", view.StatusText, StringComparison.Ordinal);
                var retry = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(retry); await retry;
                Assert.Equal(1, transactions.AddCalls);
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                await JoinRecoveryTasksAsync(retained, assertion, failure, cleanup);
                if (read is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(read, reader)); } catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(assertion, cleanup);
        });
    }

    [Fact]
    public async Task OwnedRecoveryIssuedCurrentReaders_ChargeSameFamilyAndReturnOnlyTheirOwnUse()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var account = CreateAccount("Daily", Currency.INR);
            var borrowed = new List<(AddEditTransactionViewModel View, object Reader,
                Innvt.Framework.Core.Recovery.FormRecoverySession<TransactionFormRawInput> Session,
                Innvt.Framework.Core.Recovery.FormRecoverySession<TransactionFormRawInput>.SnapshotBorrow Borrow)>();
            Exception? assertion = null; var cleanup = new List<Exception>(); var retained = new List<Task?>();
            try
            {
                for (var i = 0; i < 3; i++)
                {
                    var view = CreateOwnedRecoveryView(new(), new(), factory, scope, _work, [account]);
                    await view.OnNavigatedToAsync(); view.AmountText = "raw " + i;
                    var reader = new object(); Assert.True(view.TryCaptureRawRecoveryBorrow(reader, out var session, out var borrow));
                    Assert.NotNull(session); Assert.NotNull(borrow);
                    borrowed.Add((view, reader, session, borrow));
                    Assert.Equal("raw " + i, borrow.Snapshot.ImmutablePayload.ImmutableRawInput.AmountText);
                    Assert.Equal(i + 1, scope.ChargedCustodyFrames);
                    var leave = view.OnNavigatedFromAsync(); retained.Add(leave); await leave;
                    Assert.Equal(i + 1, scope.ChargedCustodyFrames);
                }
                var fourth = CreateOwnedRecoveryView(new(), new(), factory, scope, _work, [account]);
                await fourth.OnNavigatedToAsync();
                Assert.False(fourth.TryCaptureRawRecoveryBorrow(new object(), out _, out _));
                var first = borrowed[0];
                Assert.False(first.Session.TryReturnSnapshotBorrow(first.Borrow, first.View, new object()));
                Assert.Equal(3, scope.ChargedCustodyFrames);
                Assert.True(first.Session.TryReturnSnapshotBorrow(first.Borrow, first.View, first.Reader));
                borrowed.RemoveAt(0); Assert.Equal(2, scope.ChargedCustodyFrames);
                var reader4 = new object(); Assert.True(fourth.TryCaptureRawRecoveryBorrow(reader4, out var session4, out var borrow4));
                Assert.NotNull(session4); Assert.NotNull(borrow4);
                borrowed.Add((fourth, reader4, session4, borrow4)); Assert.Equal(3, scope.ChargedCustodyFrames);
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                foreach (var item in borrowed)
                    try { Assert.True(item.Session.TryReturnSnapshotBorrow(item.Borrow, item.View, item.Reader)); }
                    catch (Exception error) { cleanup.Add(error); }
                await JoinRecoveryTasksAsync(retained, assertion, null, cleanup);
            }
            ThrowRecoveryTestFailures(assertion, cleanup); Assert.Equal(0, scope.ChargedCustodyFrames);
        });
    }

    [Fact]
    public async Task OwnedRecoveryConflictingOriginalTask_StillSelectsAndJoinsActualObserver()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var work = new ReturnedOriginalWorkCapture(_work);
            var factory = new RawSessionFreshStoreFactory();
            var scope = new Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope(3, 1, factory);
            var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
            var view = CreateOwnedRecoveryView(transactions, capture, factory, scope, work, [CreateAccount("Daily", Currency.INR)]);
            await view.OnNavigatedToAsync(); view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
            var reader = new object(); AddEditTransactionViewModel.OriginalTransactionRead? read = null;
            var retained = new List<Task?>(); var verified = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            Exception? assertion = null, settlement = null; var cleanup = new List<Exception>();
            work.AfterReturn = (ordinal, actual) =>
            {
                if (ordinal != 3) return; // Postlude, observer, then exact original envelope returned by the REAL lifetime.
                Assert.True(view.TryBorrowLastOriginalAction(reader, out read));
                var issued = Assert.IsType<AddEditTransactionViewModel.OriginalTransactionRead>(read);
                var frame = Assert.IsType<Innvt.Framework.Core.Recovery.FormRecoverySession<TransactionFormRawInput>.OriginalAction>(issued.Custody.ActionFrame);
                Assert.NotSame(actual, work.Returned[0]);
                // A genuine different returned Task, not a synthetic completion or private-field fault hook.
                issued.OriginalSession.RetainActionTask(frame, work.Returned[0]);
            };
            try
            {
                var command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
                var issued = Assert.IsType<AddEditTransactionViewModel.OriginalTransactionRead>(read);
                var custody = issued.Custody;
                var frame = Assert.IsType<Innvt.Framework.Core.Recovery.FormRecoverySession<TransactionFormRawInput>.OriginalAction>(custody.ActionFrame);
                var observer = Assert.IsType<OriginalActionFullTaskObserver>(custody.ActionObserver);
                Assert.Equal(3, work.Returned.Count);
                Assert.Same(work.Returned[2], custody.ActionFullTask); Assert.Same(work.Returned[2], observer.ActualOriginalTask);
                Assert.Same(work.Returned[0], frame.ActualFullTask); Assert.Same(work.Returned[2], frame.FirstConflictingTask);
                retained.AddRange(work.Returned);
                retained.AddRange([custody.ActionBodyTask, custody.ActionPostludeBodyTask, custody.ActionCallerTask,
                    observer.ActualObserverTask, observer.ActualObserverBodyTask]);
                var failure = Assert.IsType<Innvt.Framework.Core.Recovery.FormRecoverySession<TransactionFormRawInput>.ReservationFailureException>(custody.FirstCaughtActionFailure);
                var rawFirst = Assert.IsType<InvalidOperationException>(frame.FirstFailure);
                Assert.Same(frame, failure.OriginalFrame); Assert.Same(rawFirst, failure.InnerException);
                Assert.Same(rawFirst, frame.BookkeepingFailure);
                bool IsOriginalConflict(Exception error) => ReferenceEquals(error, rawFirst) ||
                    ReferenceEquals(error, failure) || error is AggregateException aggregate &&
                        aggregate.InnerExceptions.Count != 0 && aggregate.InnerExceptions.All(IsOriginalConflict) ||
                    error is Innvt.Framework.Core.Recovery.FormRecoverySession<TransactionFormRawInput>.ReservationFailureException reservation &&
                        ReferenceEquals(reservation.OriginalFrame, frame) && ReferenceEquals(reservation.InnerException, rawFirst) &&
                        IsOriginalConflict(reservation.LatestError);
                foreach (var task in retained.Where(task => task is not null).Cast<Task>().Distinct())
                {
                    var outcome = await Record.ExceptionAsync(() => task); // Exact genuine settlement; no timeout proves success.
                    if (outcome is not null) { Assert.True(IsOriginalConflict(outcome)); verified.Add(task); }
                }
                Assert.True(observer.OriginalAwaitCompleted); Assert.False(observer.OriginalAwaitSucceeded);
                Assert.True(custody.OriginalAndObserverReturnsJoined); Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls);
                Assert.Null(capture.RememberedDefault); Assert.Equal(0, capture.SavedTemplateCalls);
                Assert.Equal(1, scope.ChargedCustodyFrames); Assert.True(custody.HasOriginalCustody);
                Assert.Null(view.LastResolvedRecoveryReceipt); Assert.Same(rawFirst, frame.FirstFailure);
                var drain = work.CloseAdmission(); retained.Add(drain); await drain;
            }
            catch (Exception error) { assertion = error; }
            finally
            {
                work.AfterReturn = null; retained.AddRange(work.Returned);
                try { await OriginalUiTaskSettlement.JoinAsync(assertion, retained, verified); }
                catch (Exception error) { settlement = error; }
                if (read is not null)
                    try { Assert.True(view.ReturnOriginalActionRead(read, reader)); } catch (Exception error) { cleanup.Add(error); }
            }
            ThrowRecoveryTestFailures(settlement, cleanup);
            Assert.Equal(1, scope.ChargedCustodyFrames); // Reader final-use return is not an ACK for conflicting bookkeeping.
        });
    }

    private sealed class ReturnedOriginalWorkCapture(IAppWorkLifetime original) : IAppWorkLifetime
    {
        internal List<Task> Returned { get; } = [];
        internal Action<int, Task>? AfterReturn;
        public bool IsClosing => original.IsClosing;
        public CancellationToken Stopping => original.Stopping;
        private void Record(Task actual) { Returned.Add(actual); AfterReturn?.Invoke(Returned.Count, actual); }
        public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        { var actual = original.RunAsync(operation, ct); Record(actual); return actual; }
        public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
        { var actual = original.RunAsync(operation, ct); Record(actual); return actual; }
        public Task CloseAdmission() => original.CloseAdmission();
        public Task RequestStop() => original.RequestStop();
        public Task CloseAsync() => original.CloseAsync();
    }

    private static async Task AwaitOwnedFinancialEntryAsync(AddEditTransactionViewModel view, Task expected)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName == nameof(AddEditTransactionViewModel.StatusText) &&
                ReferenceEquals(view.LastOriginalActionCustody?.ActionDomainTask, expected)) entered.TrySetResult();
        };
        view.PropertyChanged += handler;
        try
        {
            if (ReferenceEquals(view.LastOriginalActionCustody?.ActionDomainTask, expected)) entered.TrySetResult();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); // Real existing post-retain notice; no settlement credit.
        }
        finally { view.PropertyChanged -= handler; }
    }

    private static AddEditTransactionViewModel CreateOwnedRecoveryView(
        RecordingTransactionService transactions, RecordingCaptureService capture,
        RawSessionFreshStoreFactory factory,
        Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope scope,
        IAppWorkLifetime work, IReadOnlyList<AccountSummaryDto> accounts)
    {
        var unlocked = new AppLockState(TimeProvider.System); unlocked.Configure(false);
        return new(new RecordingNavigationService(), transactions, capture, new StubAccountService(accounts),
            new FixedTimeProvider(), work, formRecoveryStores: factory, recoveryLockState: unlocked,
            recoveryRetentionScope: scope);
    }

    // Source31: four definitions/thirteen invocations; UNCOMPILED_UNRUN.
    [Theory]
    [InlineData("confirm-invalid-newvisit")]
    [InlineData("confirm-valid-newvisit")]
    [InlineData("template-invalid-newvisit")]
    [InlineData("template-valid-newvisit")]
    [InlineData("confirm-factorythrow")]
    [InlineData("template-factorythrow")]
    public async Task RawSessionFirstAcceptFactoryReentryOrThrowUsesOriginalCommandOutcome(string scenario)
    {
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
        var accounts = new[] { CreateAccount("Daily", Currency.INR) }; var factory = new RawSessionFreshStoreFactory();
        var view = new AddEditTransactionViewModel(new RecordingNavigationService(), transactions, capture,
            new StubAccountService(accounts), new FixedTimeProvider(), _work, formRecoveryStores: factory);
        await view.OnNavigatedToAsync();
        view.AmountText = scenario.Contains("invalid", StringComparison.Ordinal) ? "invalid old raw" : "100";
        view.TemplateName = "old template"; view.IsConfirming = true; view.StatusText = "old status";
        var throws = scenario.EndsWith("factorythrow", StringComparison.Ordinal);
        var failure = new IOException("Original raw factory failure");
        var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
        OriginalActionFullTaskObserver? observation = null; Task? command = null;
        FormRecoverySnapshot<TransactionFormRawInput>? newSnapshot = null; string? newStatus = null;
        factory.OnCreate = () =>
        {
            observation = view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            if (throws) throw failure;
            var leave = view.OnNavigatedFromAsync(); retained.Add(leave);
            if (!leave.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual departure in finally.");
            var next = view.OnNavigatedToAsync(); retained.Add(next);
            if (!next.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual new visit in finally.");
            view.AmountText = "200"; view.Note = "new visit";
            newSnapshot = view.CaptureRawRecoverySnapshot();
            var review = view.SaveCommand.ExecuteAsync(null); retained.Add(review);
            if (!review.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual new review in finally.");
            newStatus = view.StatusText;
        };
        try
        {
            command = scenario.StartsWith("template", StringComparison.Ordinal)
                ? view.SaveTemplateCommand.ExecuteAsync(null) : view.ConfirmSaveCommand.ExecuteAsync(null);
            retained.Add(command); observation ??= view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            Assert.NotNull(observation); Assert.NotNull(observation!.ActualOriginalTask);
            if (throws)
            {
                Assert.Same(failure, await Record.ExceptionAsync(() => command));
                Assert.Same(failure, await Record.ExceptionAsync(() => observation.ActualOriginalTask!));
                await observation.ActualObserverTask!;
                Assert.Same(failure, observation.OriginalFailure); Assert.Null(view.CurrentRawRecovery);
                Assert.Single(factory.Receivers); Assert.Empty(factory.ReturnedStores);
            }
            else
            {
                await command; await observation.ActualOriginalTask!; await observation.ActualObserverTask!;
                Assert.NotNull(newSnapshot); Assert.Same(newSnapshot, view.CurrentRawRecovery);
                Assert.Equal("200", newSnapshot!.ImmutablePayload.ImmutableRawInput.AmountText);
                Assert.Equal("new visit", view.Note); Assert.Equal(newStatus, view.StatusText); Assert.True(view.IsConfirming);
                Assert.Equal(2, factory.Receivers.Count); Assert.Equal(2, factory.ReturnedStores.Count);
                Assert.NotSame(factory.Receivers[0], factory.Receivers[1]); Assert.Null(observation.OriginalFailure);
                Assert.True(observation.OriginalAwaitSucceeded);
            }
            Assert.True(observation.OriginalAwaitCompleted); Assert.Null(observation.ReportingFailure);
            Assert.Null(observation.BeforeOriginalTaskFailure); Assert.Null(view.LastOriginalAction);
            Assert.Null(view.LastOriginalMutationTask); Assert.Null(view.LastOriginalActionCustody);
            Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls + capture.SavedTemplateCalls);
            Assert.Empty(capture.DeletedTemplateIds); Assert.Null(capture.RememberedDefault);
            Assert.All(factory.Receivers, receiver => Assert.Equal(0, receiver.ReadStarts + receiver.ChangeReserves));
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            factory.OnCreate = null; observation ??= view.LastOriginalFullTaskObservation;
            await JoinRecoveryTasksAsync(retained.Concat([command, observation?.ActualOriginalTask,
                observation?.ActualObserverBodyTask, observation?.ActualObserverTask]), assertion, throws ? failure : null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData("snapshot-newvisit-nested")]
    [InlineData("draft-read-newvisit-nested")]
    [InlineData("snapshot-samevisit-nested")]
    public async Task RawSessionSynchronousOrDraftNestedFactoryRefusesWithoutReplacingCurrent(string scenario)
    {
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
        var accounts = new[] { CreateAccount("Daily", Currency.INR) }; var factory = new RawSessionFreshStoreFactory();
        var lockState = new AppLockState(TimeProvider.System); lockState.Configure(true); lockState.Unlock();
        var view = new AddEditTransactionViewModel(new RecordingNavigationService(), transactions, capture,
            new StubAccountService(accounts), new FixedTimeProvider(), _work, formRecoveryStores: factory, recoveryLockState: lockState);
        await view.OnNavigatedToAsync(); view.AmountText = "old raw";
        var oldDraft = scenario.StartsWith("draft", StringComparison.Ordinal) ? view.DraftRecovery : null;
        FormRecoveryActions<TransactionFormRawInput>? newDraft = null;
        FormRecoverySnapshot<TransactionFormRawInput>? newSnapshot = null;
        var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null; Task? command = null;
        factory.OnCreate = () =>
        {
            if (!scenario.Contains("samevisit", StringComparison.Ordinal))
            {
                var leave = view.OnNavigatedFromAsync(); retained.Add(leave);
                if (!leave.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual departure in finally.");
                var next = view.OnNavigatedToAsync(); retained.Add(next);
                if (!next.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual new visit in finally.");
            }
            view.AmountText = "new nested raw"; newSnapshot = view.CaptureRawRecoverySnapshot();
            newDraft = view.DraftRecovery;
        };
        try
        {
            Assert.True(lockState.IsUnlocked);
            if (oldDraft is null)
                Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            else
            {
                command = oldDraft.ReadCommand.ExecuteAsync(null); retained.Add(command); await command;
                Assert.IsType<InvalidOperationException>(oldDraft.FirstFailure);
                Assert.Null(oldDraft.LastOriginalReservation); Assert.Null(oldDraft.LastOriginalTask);
                Assert.NotSame(oldDraft, newDraft); Assert.False(oldDraft.IsBusy);
            }
            Assert.NotNull(newSnapshot); Assert.Same(newSnapshot, view.CurrentRawRecovery);
            Assert.Equal("new nested raw", newSnapshot!.ImmutablePayload.ImmutableRawInput.AmountText);
            Assert.Same(newDraft, view.DraftRecovery); Assert.Equal(2, factory.Receivers.Count);
            Assert.NotSame(factory.Receivers[0], factory.Receivers[1]); Assert.Equal(2, factory.ReturnedStores.Count);
            Assert.All(factory.Receivers, receiver => Assert.Equal(0, receiver.ReadStarts + receiver.ChangeReserves));
            Assert.Null(view.LastOriginalFullTaskObservation); Assert.Null(view.LastOriginalAction);
            Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls + capture.SavedTemplateCalls);
            Assert.Empty(capture.DeletedTemplateIds);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            factory.OnCreate = null;
            await JoinRecoveryTasksAsync(retained.Append(command), assertion, null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RawSessionDirectDeleteFactoryRefusalOrThrowSettlesOnlyOwnedGate(bool throws)
    {
        var account = CreateAccount("Daily", Currency.INR); var template = CreateRecoveryTemplate(account, "Original");
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService(new([], [template]));
        var factory = new RawSessionFreshStoreFactory();
        var view = new AddEditTransactionViewModel(new RecordingNavigationService(), transactions, capture,
            new StubAccountService([account]), new FixedTimeProvider(), _work, formRecoveryStores: factory);
        await view.OnNavigatedToAsync(); var oldItem = Assert.Single(view.Templates);
        var failure = new IOException("Original delete factory failure");
        var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
        OriginalActionFullTaskObserver? observation = null, retryObservation = null; Task? command = null, retry = null;
        var retryEntered = false;
        FormRecoverySnapshot<TransactionFormRawInput>? newSnapshot = null;
        factory.OnCreate = () =>
        {
            observation = view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            if (throws) throw failure;
            var leave = view.OnNavigatedFromAsync(); retained.Add(leave);
            if (!leave.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual departure in finally.");
            var next = view.OnNavigatedToAsync(); retained.Add(next);
            if (!next.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual new visit in finally.");
            view.AmountText = "new deletion draft"; newSnapshot = view.CaptureRawRecoverySnapshot();
        };
        try
        {
            command = oldItem.DeleteCommand.ExecuteAsync(null); retained.Add(command);
            observation ??= view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            Assert.NotNull(observation); Assert.NotNull(observation!.ActualOriginalTask);
            if (throws)
            {
                Assert.Same(failure, await Record.ExceptionAsync(() => command));
                Assert.Same(failure, await Record.ExceptionAsync(() => observation.ActualOriginalTask!));
            }
            else
            {
                await command; await observation.ActualOriginalTask!;
                Assert.NotNull(newSnapshot); Assert.Same(newSnapshot, view.CurrentRawRecovery);
            }
            await observation.ActualObserverTask!; Assert.Null(observation.ReportingFailure);
            Assert.Same(throws ? failure : null, observation.OriginalFailure);
            Assert.Null(view.LastOriginalAction); Assert.Null(view.LastOriginalMutationTask);
            Assert.Null(view.LastOriginalActionCustody); Assert.Empty(capture.DeletedTemplateIds);
            factory.OnCreate = null;
            var retryItem = Assert.Single(view.Templates); retryEntered = true;
            retry = retryItem.DeleteCommand.ExecuteAsync(null); retained.Add(retry);
            retryObservation = view.LastOriginalFullTaskObservation;
            retained.Add(retryObservation?.ActualOriginalTask); retained.Add(retryObservation?.ActualObserverTask);
            retained.Add(retryObservation?.ActualObserverBodyTask); retained.Add(view.LastOriginalUiBodyTask);
            retained.Add(view.LastOriginalDomainTask); retained.Add(view.LastOriginalMutationTask);
            await retry; await retryObservation!.ActualObserverTask!;
            Assert.Collection(capture.DeletedTemplateIds, id => Assert.Equal(template.Id, id));
            Assert.Null(retryObservation.OriginalFailure); Assert.NotSame(observation, retryObservation);
            Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls + capture.SavedTemplateCalls);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            factory.OnCreate = null; observation ??= view.LastOriginalFullTaskObservation;
            if (retryEntered)
            {
                retryObservation ??= view.LastOriginalFullTaskObservation;
                retained.Add(view.LastOriginalMutationTask); retained.Add(view.LastOriginalUiBodyTask);
                retained.Add(view.LastOriginalDomainTask); retained.Add(view.LastOriginalDefaultTask);
            }
            await JoinRecoveryTasksAsync(retained.Concat([command, retry, observation?.ActualOriginalTask,
                observation?.ActualObserverBodyTask, observation?.ActualObserverTask, retryObservation?.ActualOriginalTask,
                retryObservation?.ActualObserverBodyTask, retryObservation?.ActualObserverTask]), assertion, throws ? failure : null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RawSessionAcceptedFirstSecondCaptureRetainsOriginalActionTaskIdentity(bool template)
    {
        var account = CreateAccount("Daily", Currency.INR); var dto = CreateRecoveryTemplate(account, "Accepted");
        var id = Guid.NewGuid(); var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveTemplate = new TaskCompletionSource<TransactionCaptureTemplateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var transactions = new RecordingTransactionService { AddCompletion = add };
        var capture = new RecordingCaptureService { TemplateCompletion = saveTemplate }; var factory = new RawSessionFreshStoreFactory();
        var view = new AddEditTransactionViewModel(new RecordingNavigationService(), transactions, capture,
            new StubAccountService([account]), new FixedTimeProvider(), _work, formRecoveryStores: factory);
        await view.OnNavigatedToAsync(); view.AmountText = "275"; view.TemplateName = "Accepted";
        var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
        OriginalActionFullTaskObserver? observation = null; Task? command = null;
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
        var child = template ? (Task)saveTemplate.Task : add.Task;
        try
        {
            if (!template) { var review = view.SaveCommand.ExecuteAsync(null); retained.Add(review); await review; }
            command = template ? view.SaveTemplateCommand.ExecuteAsync(null) : view.ConfirmSaveCommand.ExecuteAsync(null);
            retained.Add(command); observation = view.LastOriginalFullTaskObservation; custody = view.LastOriginalActionCustody;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask); retained.Add(view.LastOriginalMutationTask);
            retained.Add(view.LastOriginalUiBodyTask); retained.Add(view.LastOriginalDomainTask);
            var readiness = System.Diagnostics.Stopwatch.StartNew();
            while (view.LastOriginalDomainTask is null && !command.IsCompleted && readiness.Elapsed < TimeSpan.FromSeconds(5))
            {
                if (view.LastOriginalMutationTask is { } arrivedFull && !retained.Contains(arrivedFull)) retained.Add(arrivedFull);
                if (view.LastOriginalUiBodyTask is { } arrivedBody && !retained.Contains(arrivedBody)) retained.Add(arrivedBody);
                await Task.Yield(); // Observe entry only; never await or replace the held original.
            }
            custody = view.LastOriginalActionCustody;
            retained.Add(view.LastOriginalMutationTask); retained.Add(view.LastOriginalUiBodyTask);
            retained.Add(view.LastOriginalDomainTask);
            Assert.False(command.IsCompleted); Assert.False(child.IsCompleted);
            var action = view.LastOriginalAction!;
            OriginalActionCustodyAssertions.Rooted(custody, action, view.LastOriginalMutationTask!, view.LastOriginalUiBodyTask!, observation!);
            Assert.Same(child, view.LastOriginalDomainTask); Assert.NotNull(custody!.ActionSession);
            Assert.Same(action.Captured.ImmutablePayload.ImmutableRawInput, custody.ActionRaw);
            Assert.Same(action.OriginalReceiver, custody.ActionReceiver);
            Assert.Same(observation!.ActualOriginalTask, custody.ActionFullTask);
            Assert.Same(view.LastOriginalUiBodyTask, custody.ActionBodyTask);
            var current = view.CurrentRawRecovery!; var captured = action.Captured;
            Assert.Same(current, custody.ActionSession!.Current);
            Assert.Same(current.OriginalSession, captured.OriginalSession);
            Assert.Equal(2, captured.InputVersion); Assert.Equal(0, captured.SubmissionVersion);
            Assert.Equal(2, current.InputVersion); Assert.Equal(2, current.SubmissionVersion);
            Assert.Single(factory.Receivers); Assert.Single(factory.ReturnedStores);
            add.TrySetResult(id); saveTemplate.TrySetResult(dto);
            await command; await observation.ActualObserverTask!;
            Assert.Equal(template ? 0 : 1, transactions.AddCalls); Assert.Equal(template ? 1 : 0, capture.SavedTemplateCalls);
            Assert.True(action.OriginalReturnObserved); Assert.Null(observation.OriginalFailure);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            factory.OnCreate = null; observation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            add.TrySetResult(id); saveTemplate.TrySetResult(dto);
            await JoinRecoveryTasksAsync(retained.Concat([command, child, observation?.ActualOriginalTask,
                observation?.ActualObserverBodyTask, observation?.ActualObserverTask, view.LastOriginalUiBodyTask,
                view.LastOriginalDomainTask, view.LastOriginalDefaultTask]), assertion, null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    private sealed class RawSessionFreshStoreFactory : IFormRecoveryStoreFactory
    {
        internal Action? OnCreate { get; set; }
        internal List<RecoveryTestStores> Receivers { get; } = [];
        internal List<object> ReturnedStores { get; } = [];
        public IConditionalDocumentStore<FormRecoveryPayload<TInput>> Create<TInput>(
            FormRecoverySlot slot, IFormRecoveryPayloadCodec<TInput> codec) where TInput : class
        {
            var receiver = new RecoveryTestStores(); Receivers.Add(receiver);
            var callback = OnCreate; OnCreate = null; callback?.Invoke();
            var store = receiver.Create(slot, codec); ReturnedStores.Add(store);
            return store;
        }
        public string CreateRecordIdentity() => Receivers[^1].CreateRecordIdentity();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task HeldFinancialTaskAttemptsPendingStatusAndRetainsOriginalTask(bool editing, bool listenerThrows)
    {
        var account = CreateAccount("Daily", Currency.INR); var id = Guid.NewGuid();
        var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var correct = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transactions = new RecordingTransactionService
        {
            AddCompletion = add,
            CorrectCompletion = correct,
            EditedTransaction = new TransactionDto(id, account.Id, account.Name, 100m, Currency.INR,
                TransactionType.Expense, "food", "Food", "Original", new DateOnly(2026, 8, 2), [], false),
        };
        var capture = new RecordingCaptureService();
        var view = CreateViewModel(transactions, capture, new(), [account]);
        if (editing) view.EditingId = id;
        await view.OnNavigatedToAsync(); view.AmountText = "100"; view.CorrectionReason = "Original correction";
        await view.SaveCommand.ExecuteAsync(null);
        var failure = new IOException("Original pending StatusText observer failed");
        var retained = new List<Task?>(); Exception? assertion = null; var cleanup = new List<Exception>();
        Task? command = null, original = null, body = null, drain = null;
        var child = editing ? (Task)correct.Task : add.Task;
        var notified = false; var retainedBeforeNotification = false; var pendingBeforeNotification = false;
        System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
        {
            if (notified || args.PropertyName != nameof(view.StatusText) ||
                view.StatusText != "The original save is still in progress. Do not submit it again.") return;
            notified = true;
            original = view.LastOriginalMutationTask; body = view.LastOriginalUiBodyTask;
            retained.Add(original); retained.Add(body); retained.Add(view.LastOriginalDomainTask);
            retainedBeforeNotification = ReferenceEquals(child, view.LastOriginalDomainTask);
            pendingBeforeNotification = !child.IsCompleted && original is { IsCompleted: false } &&
                body is { IsCompleted: false } && view.IsSaving && !view.CanSaveRecord;
            if (listenerThrows) throw failure;
        };
        view.PropertyChanged += changed;
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
            original ??= view.LastOriginalMutationTask; body ??= view.LastOriginalUiBodyTask;
            retained.Add(original); retained.Add(body); retained.Add(view.LastOriginalDomainTask);
            var action = view.LastOriginalAction!;
            Assert.True(notified); Assert.True(retainedBeforeNotification); Assert.True(pendingBeforeNotification);
            Assert.Same(child, view.LastOriginalDomainTask); Assert.Same(original, action.ActualFullTask);
            Assert.False(command.IsCompleted); Assert.False(original!.IsCompleted); Assert.False(body!.IsCompleted);
            if (listenerThrows) Assert.Same(failure, action.FirstFailure);
            drain = _work.CloseAdmission(); retained.Add(drain);
            Assert.False(drain.IsCompleted); // Real work retirement cannot replace the original held child.
            add.TrySetResult(id); correct.TrySetResult();
            var outcome = await Record.ExceptionAsync(() => command);
            if (listenerThrows) Assert.Same(failure, outcome); else Assert.Null(outcome);
            Assert.True(action.OriginalReturnObserved);
            if (editing) Assert.Null(action.ActualReturnedValue);
            else Assert.Equal(id, Assert.IsType<Guid>(action.ActualReturnedValue));
            Assert.True(view.IsRecordSaved); Assert.False(view.CanSaveRecord);
            Assert.Null(capture.RememberedDefault); // Closing/failed original work never forces optional defaults.
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= changed;
            drain ??= _work.CloseAdmission(); retained.Add(drain);
            retained.Add(view.LastOriginalFullTaskObservation?.ActualObserverTask);
            add.TrySetResult(id); correct.TrySetResult();
            await JoinRecoveryTasksAsync(retained.Append(child), assertion, listenerThrows ? failure : null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
        await OriginalTaskObservationAssertions.JoinAndAssertAsync(original!, view.LastOriginalFullTaskObservation!);
    }

    [Fact]
    public async Task KnownAddPublishesSavedStatusBeforeHeldDefaults()
    {
        var id = Guid.NewGuid(); var add = new TaskCompletionSource<Guid>(); add.SetResult(id);
        var defaults = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transactions = new RecordingTransactionService { AddCompletion = add };
        var remembered = 0; var notified = false; var publishedBeforeDefaults = false;
        var capture = new RecordingCaptureService
        {
            RememberCompletion = defaults,
            OnRemember = _ => { remembered++; publishedBeforeDefaults = notified; entered.TrySetResult(); },
        };
        var view = CreateViewModel(transactions, capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
        var retained = new List<Task?>(); Exception? assertion = null; var cleanup = new List<Exception>();
        Task? command = null, original = null, body = null, drain = null;
        var knownDuringNotification = false;
        System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
        {
            if (notified || args.PropertyName != nameof(view.StatusText) ||
                view.StatusText != "Transaction saved locally. Do not save this record again.") return;
            notified = true;
            original = view.LastOriginalMutationTask; body = view.LastOriginalUiBodyTask;
            retained.Add(original); retained.Add(body); retained.Add(view.LastOriginalDomainTask);
            knownDuringNotification = remembered == 0 && capture.RememberedDefault is null &&
                view.LastOriginalDefaultTask is null && view.IsRecordSaved && !view.CanSaveRecord &&
                Equals(id, view.LastOriginalDomainReturn) && original is { IsCompleted: false };
        };
        view.PropertyChanged += changed;
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
            original ??= view.LastOriginalMutationTask; body ??= view.LastOriginalUiBodyTask;
            retained.Add(original); retained.Add(body); retained.Add(view.LastOriginalDomainTask);
            retained.Add(view.LastOriginalDefaultTask);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(knownDuringNotification); Assert.True(publishedBeforeDefaults); Assert.Equal(1, remembered);
            Assert.Same(defaults.Task, view.LastOriginalDefaultTask); Assert.False(defaults.Task.IsCompleted);
            Assert.False(command.IsCompleted); Assert.False(original!.IsCompleted); Assert.False(body!.IsCompleted);
            Assert.True(view.IsRecordSaved); Assert.False(view.CanSaveRecord);
            Assert.Equal("Transaction saved locally. Do not save this record again.", view.StatusText);
            var action = view.LastOriginalAction!;
            Assert.True(action.OriginalReturnObserved); Assert.Equal(id, Assert.IsType<Guid>(action.ActualReturnedValue));
            drain = _work.CloseAdmission(); retained.Add(drain); Assert.False(drain.IsCompleted);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= changed;
            drain ??= _work.CloseAdmission(); retained.Add(drain);
            defaults.TrySetResult();
            await JoinRecoveryTasksAsync(retained.Append(defaults.Task), assertion, null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KnownSavedStatusCallbackFailureOrDepartureRefusesOptionalDefaults(bool departure)
    {
        var id = Guid.NewGuid(); var add = new TaskCompletionSource<Guid>(); add.SetResult(id);
        var transactions = new RecordingTransactionService { AddCompletion = add };
        var remembered = 0; var capture = new RecordingCaptureService { OnRemember = _ => remembered++ };
        var navigation = new RecordingNavigationService();
        var view = CreateViewModel(transactions, capture, navigation, [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
        var failure = new IOException("Original known-saved StatusText observer failed");
        var retained = new List<Task?>(); Exception? assertion = null; var cleanup = new List<Exception>();
        Task? command = null, original = null, body = null, leave = null;
        Innvt.Framework.Core.Recovery.FormRecoverySession<Kanakkupilla.UI.Recovery.TransactionFormRawInput>.OriginalAction? action = null;
        var notified = false; var knownBeforeCallback = false; var left = false; var staleSavedNotifications = 0;
        System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
        {
            if (args.PropertyName != nameof(view.StatusText)) return;
            if (left && view.StatusText.Contains("Transaction saved locally", StringComparison.Ordinal)) staleSavedNotifications++;
            if (notified || view.StatusText != "Transaction saved locally. Do not save this record again.") return;
            notified = true;
            original = view.LastOriginalMutationTask; body = view.LastOriginalUiBodyTask; action = view.LastOriginalAction;
            retained.Add(original); retained.Add(body); retained.Add(view.LastOriginalDomainTask);
            knownBeforeCallback = view.IsRecordSaved && !view.CanSaveRecord &&
                Equals(id, view.LastOriginalDomainReturn) && action!.OriginalReturnObserved && remembered == 0;
            if (departure)
            {
                left = true; leave = view.OnNavigatedFromAsync(); retained.Add(leave);
            }
            else throw failure;
        };
        view.PropertyChanged += changed;
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
            retained.Add(original); retained.Add(body); retained.Add(view.LastOriginalDomainTask);
            Assert.True(notified); Assert.True(knownBeforeCallback); Assert.NotNull(action);
            Assert.Null(await Record.ExceptionAsync(() => command)); // Existing ordinary outer failure policy.
            Assert.True(action!.OriginalReturnObserved); Assert.Equal(id, Assert.IsType<Guid>(action.ActualReturnedValue));
            Assert.Same(original, action.ActualFullTask); Assert.Equal(0, remembered); Assert.Null(capture.RememberedDefault);
            Assert.False(navigation.NavigatedToDashboard);
            if (departure)
            {
                Assert.NotNull(leave); Assert.True(leave!.IsCompletedSuccessfully); // Departure clears; it is not a work drain.
                Assert.Null(view.LastOriginalAction); Assert.Equal(string.Empty, view.StatusText);
                Assert.Equal(0, staleSavedNotifications);
                var nextVisit = view.OnNavigatedToAsync(); retained.Add(nextVisit); await nextVisit;
                Assert.Null(view.LastOriginalAction); Assert.False(view.IsRecordSaved); Assert.True(view.CanSaveRecord);
                Assert.DoesNotContain("Transaction saved locally", view.StatusText);
            }
            else
            {
                Assert.Same(failure, action.FirstFailure); Assert.True(view.IsRecordSaved); Assert.False(view.CanSaveRecord);
                Assert.Contains("Transaction saved locally", view.StatusText);
            }
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= changed;
            var drain = _work.CloseAdmission(); retained.Add(drain); retained.Add(leave); retained.Add(add.Task);
            await JoinRecoveryTasksAsync(retained, assertion, departure ? null : failure, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NormalFinancialReturnSurvivesSavedPropertyNotificationFailure(bool editing, bool precommit)
    {
        var account = CreateAccount("Daily", Currency.INR);
        var id = Guid.NewGuid();
        var add = new TaskCompletionSource<Guid>(); add.SetResult(id);
        var correct = new TaskCompletionSource(); correct.SetResult();
        var template = CreateRecoveryTemplate(account, "Original");
        var transactions = new RecordingTransactionService
        {
            AddCompletion = add,
            CorrectCompletion = correct,
            EditedTransaction = new TransactionDto(id, account.Id, account.Name, 100m, Currency.INR,
                TransactionType.Expense, "food", "Food", "Original", new DateOnly(2026, 8, 2), [], false),
        };
        var capture = new RecordingCaptureService(new([], [template]));
        var view = CreateViewModel(transactions, capture, new(), [account]);
        if (editing) view.EditingId = id;
        await view.OnNavigatedToAsync(); view.AmountText = "100"; view.CorrectionReason = "Original correction";
        await view.SaveCommand.ExecuteAsync(null);
        var failure = new IOException("Saved property observer failed");
        var observed = false;
        var knownWhileProducerPending = false;
        System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
        {
            if (precommit && !observed && args.PropertyName == nameof(view.IsRecordSaved))
            {
                knownWhileProducerPending = view.IsRecordSaved && view.LastOriginalAction!.OriginalReturnObserved &&
                    view.LastOriginalMutationTask is { IsCompleted: false };
                observed = true; throw failure;
            }
        };
        System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
        {
            if (!precommit && !observed && args.PropertyName == nameof(view.IsRecordSaved))
            {
                knownWhileProducerPending = view.IsRecordSaved && view.LastOriginalAction!.OriginalReturnObserved &&
                    view.LastOriginalMutationTask is { IsCompleted: false };
                observed = true; throw failure;
            }
        };
        view.PropertyChanging += changing; view.PropertyChanged += changed;
        var retained = new List<Task?>(); Exception? assertion = null; var cleanup = new List<Exception>();
        try
        {
            var command = view.ConfirmSaveCommand.ExecuteAsync(null);
            retained.Add(command); retained.Add(view.LastOriginalMutationTask); retained.Add(view.LastOriginalUiBodyTask);
            retained.Add(view.LastOriginalDomainTask);
            var action = view.LastOriginalAction!;
            await command;
            Assert.True(observed); Assert.True(knownWhileProducerPending);
            Assert.True(action.OriginalReturnObserved); Assert.Same(failure, action.FirstFailure);
            if (editing) Assert.Null(action.ActualReturnedValue);
            else Assert.Equal(id, Assert.IsType<Guid>(action.ActualReturnedValue));
            Assert.True(view.IsRecordSaved); Assert.False(view.CanSaveRecord); Assert.Contains("saved locally", view.StatusText);
            view.PropertyChanging -= changing; view.PropertyChanged -= changed;
            view.IsRecordSaved = false; view.StatusText = string.Empty;
            view.KeepEditingCommand.Execute(null);
            Assert.True(view.IsRecordSaved); Assert.False(view.CanSaveRecord); Assert.Contains("saved locally", view.StatusText);
            if (!editing)
            {
                view.TemplateName = "Later template";
                var saveTemplate = view.SaveTemplateCommand.ExecuteAsync(null);
                retained.Add(saveTemplate); retained.Add(view.LastOriginalMutationTask);
                retained.Add(view.LastOriginalUiBodyTask); retained.Add(view.LastOriginalDomainTask);
                await saveTemplate;
                Assert.Contains("Template saved locally", view.StatusText); Assert.Contains("Transaction saved locally", view.StatusText);
                var deletion = view.Templates.Single(row => row.Id == template.Id).DeleteCommand.ExecuteAsync(null);
                retained.Add(deletion); retained.Add(view.LastOriginalMutationTask);
                retained.Add(view.LastOriginalUiBodyTask); retained.Add(view.LastOriginalDomainTask);
                await deletion;
                Assert.Contains("Template deleted", view.StatusText); Assert.Contains("saved locally", view.StatusText);
            }
            Assert.False(view.CanSaveRecord); Assert.True(view.IsRecordSaved);
            await view.SaveCommand.ExecuteAsync(null); view.IsConfirming = true;
            var repeat = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(repeat); await repeat;
            Assert.Equal(editing ? 0 : 1, transactions.AddCalls); Assert.Equal(editing ? 1 : 0, transactions.CorrectCalls);
            Assert.True(action.OriginalReturnObserved); Assert.Same(failure, action.FirstFailure);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanging -= changing; view.PropertyChanged -= changed;
            await JoinRecoveryTasksAsync(retained, assertion, null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EnteredFinancialFailureStaysUnresolvedAndCannotRepeat(bool editing, bool synchronous)
    {
        var account = CreateAccount("Daily", Currency.INR); var id = Guid.NewGuid();
        var failure = new IOException("Original entered financial failure");
        var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var correct = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var template = CreateRecoveryTemplate(account, "Original");
        var transactions = new RecordingTransactionService
        {
            AddCompletion = !editing && !synchronous ? add : null,
            CorrectCompletion = editing && !synchronous ? correct : null,
            AddInvocationFailure = !editing && synchronous ? failure : null,
            CorrectInvocationFailure = editing && synchronous ? failure : null,
            EditedTransaction = new TransactionDto(id, account.Id, account.Name, 100m, Currency.INR,
                TransactionType.Expense, "food", "Food", "Original", new DateOnly(2026, 8, 2), [], false),
        };
        var capture = new RecordingCaptureService(new([], [template]));
        var view = CreateViewModel(transactions, capture, new(), [account]);
        if (editing) view.EditingId = id;
        await view.OnNavigatedToAsync(); view.AmountText = "100"; view.Note = "Submitted original";
        view.CorrectionReason = "Original correction"; await view.SaveCommand.ExecuteAsync(null);
        var unresolvedWhileProducerPending = false;
        System.ComponentModel.PropertyChangedEventHandler outcomeChanged = (_, args) =>
        {
            if (args.PropertyName == nameof(view.StatusText) && view.StatusText.Contains("result is not confirmed", StringComparison.Ordinal))
                unresolvedWhileProducerPending |= !view.IsRecordSaved && !view.CanSaveRecord &&
                    view.LastOriginalMutationTask is { IsCompleted: false };
        };
        view.PropertyChanged += outcomeChanged;
        var retained = new List<Task?>(); Exception? assertion = null; var cleanup = new List<Exception>();
        try
        {
            var command = view.ConfirmSaveCommand.ExecuteAsync(null);
            retained.Add(command); retained.Add(view.LastOriginalMutationTask); retained.Add(view.LastOriginalUiBodyTask);
            retained.Add(view.LastOriginalDomainTask);
            var action = view.LastOriginalAction!;
            if (!synchronous)
            {
                Assert.Same(editing ? (Task)correct.Task : add.Task, view.LastOriginalDomainTask);
                Assert.False(command.IsCompleted);
                if (editing) correct.TrySetException(failure); else add.TrySetException(failure);
            }
            await command;
            Assert.False(action.OriginalReturnObserved); Assert.Same(failure, action.FirstFailure);
            Assert.True(unresolvedWhileProducerPending);
            Assert.False(view.IsRecordSaved); Assert.False(view.CanSaveRecord);
            Assert.Contains("result is not confirmed", view.StatusText);
            view.StatusText = string.Empty; view.KeepEditingCommand.Execute(null);
            view.CalculatorInputCommand.Execute("C"); view.AmountText = "100"; view.Note = "Later editor";
            Assert.Contains("result is not confirmed", view.StatusText);
            if (!editing)
            {
                view.TemplateName = "Later template";
                var saveTemplate = view.SaveTemplateCommand.ExecuteAsync(null);
                retained.Add(saveTemplate); retained.Add(view.LastOriginalMutationTask);
                retained.Add(view.LastOriginalUiBodyTask); retained.Add(view.LastOriginalDomainTask);
                await saveTemplate;
                Assert.Contains("Template saved locally", view.StatusText); Assert.Contains("result is not confirmed", view.StatusText);
                var deletion = view.Templates.Single(row => row.Id == template.Id).DeleteCommand.ExecuteAsync(null);
                retained.Add(deletion); retained.Add(view.LastOriginalMutationTask);
                retained.Add(view.LastOriginalUiBodyTask); retained.Add(view.LastOriginalDomainTask);
                await deletion;
                Assert.Contains("Template deleted", view.StatusText); Assert.Contains("result is not confirmed", view.StatusText);
            }
            Assert.False(view.IsRecordSaved); Assert.False(view.CanSaveRecord);
            await view.SaveCommand.ExecuteAsync(null); view.IsConfirming = true;
            var repeat = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(repeat); await repeat;
            Assert.Equal(editing ? 0 : 1, transactions.AddCalls); Assert.Equal(editing ? 1 : 0, transactions.CorrectCalls);
            Assert.Equal("Submitted original", action.Captured.ImmutablePayload.ImmutableRawInput.Note);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= outcomeChanged;
            if (!synchronous)
            {
                if (editing) correct.TrySetException(failure); else add.TrySetException(failure);
            }
            add.TrySetResult(id); correct.TrySetResult(); // Unentered controls also settle without unobserved faults.
            await JoinRecoveryTasksAsync(retained, assertion, failure, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData("factory")]
    [InlineData("statusChanging")]
    [InlineData("statusChanged")]
    public async Task InvalidConfirmPrepublicationOrStatusReentryKeepsNewVisitConfirmation(string boundary)
    {
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
        var accounts = new[] { CreateAccount("Daily", Currency.INR) };
        var stores = new RecoveryTestStores(); Action? onCreate = null;
        var factory = new InvalidConfirmDraftFactory(stores, () => onCreate?.Invoke());
        var view = new AddEditTransactionViewModel(new RecordingNavigationService(), transactions, capture,
            new StubAccountService(accounts), new FixedTimeProvider(), _work, formRecoveryStores: factory);
        await view.OnNavigatedToAsync(); view.AmountText = "invalid raw amount";
        view.IsConfirming = true; view.StatusText = "Before invalid confirmation";
        var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
        OriginalActionFullTaskObserver? observation = null; Task? command = null;
        var armed = true; var reentered = false; string? newStatus = null;
        void NewVisit()
        {
            if (!armed) return;
            armed = false;
            observation ??= view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            var leave = view.OnNavigatedFromAsync(); retained.Add(leave);
            if (!leave.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual departure in cleanup.");
            var next = view.OnNavigatedToAsync(); retained.Add(next);
            if (!next.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual new visit in cleanup.");
            view.AmountText = "200";
            var review = view.SaveCommand.ExecuteAsync(null); retained.Add(review);
            if (!review.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual new review in cleanup.");
            newStatus = view.StatusText; reentered = true;
        }
        System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
        { if (boundary == "statusChanging" && args.PropertyName == nameof(view.StatusText)) NewVisit(); };
        System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
        { if (boundary == "statusChanged" && args.PropertyName == nameof(view.StatusText)) NewVisit(); };
        onCreate = boundary == "factory" ? NewVisit : null;
        view.PropertyChanging += changing; view.PropertyChanged += changed;
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
            observation ??= view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            await command;
            Assert.NotNull(observation); Assert.NotNull(observation!.ActualOriginalTask);
            await observation.ActualOriginalTask!; await observation.ActualObserverTask!;
            Assert.True(reentered); Assert.True(view.IsConfirming); Assert.Equal(newStatus, view.StatusText);
            Assert.DoesNotContain("valid amount", view.StatusText);
            Assert.Null(view.LastOriginalAction); Assert.Null(observation.OriginalFailure);
            Assert.NotSame(observation.ActualObserverTask, observation.ActualOriginalTask);
            Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls + capture.SavedTemplateCalls);
            Assert.Empty(capture.DeletedTemplateIds); Assert.Null(capture.RememberedDefault);
            Assert.Equal(1, factory.CreateCalls);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            onCreate = null; view.PropertyChanging -= changing; view.PropertyChanged -= changed;
            observation ??= view.LastOriginalFullTaskObservation;
            await JoinRecoveryTasksAsync(retained.Concat([command, observation?.ActualOriginalTask,
                observation?.ActualObserverBodyTask, observation?.ActualObserverTask]), assertion, null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData("changing")]
    [InlineData("dependentChanged")]
    [InlineData("changed")]
    public async Task InvalidConfirmFalseCallbacksKeepNewVisitConfirmation(string boundary)
    {
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
        var view = CreateViewModel(transactions, capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "invalid raw amount"; view.IsConfirming = true;
        var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
        OriginalActionFullTaskObserver? observation = null; Task? command = null;
        var armed = true; var newReviewReady = false; var staleOwnChanged = 0;
        void NewVisit()
        {
            if (!armed) return;
            armed = false;
            observation ??= view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            var leave = view.OnNavigatedFromAsync(); retained.Add(leave);
            if (!leave.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual departure in cleanup.");
            var next = view.OnNavigatedToAsync(); retained.Add(next);
            if (!next.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual new visit in cleanup.");
            view.AmountText = "200";
            var review = view.SaveCommand.ExecuteAsync(null); retained.Add(review);
            if (!review.IsCompletedSuccessfully) throw new InvalidOperationException("Join the actual new review in cleanup.");
            newReviewReady = true;
        }
        System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
        { if (boundary == "changing" && args.PropertyName == nameof(view.IsConfirming)) NewVisit(); };
        System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
        {
            if (newReviewReady && args.PropertyName == nameof(view.IsConfirming)) staleOwnChanged++;
            if ((boundary == "dependentChanged" && args.PropertyName == nameof(view.IsCaptureVisible)) ||
                (boundary == "changed" && args.PropertyName == nameof(view.IsConfirming))) NewVisit();
        };
        view.PropertyChanging += changing; view.PropertyChanged += changed;
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
            observation ??= view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            await command;
            Assert.NotNull(observation); await observation!.ActualOriginalTask!; await observation.ActualObserverTask!;
            Assert.True(newReviewReady); Assert.True(view.IsConfirming); Assert.Equal(0, staleOwnChanged);
            Assert.Null(view.LastOriginalAction); Assert.Null(observation.OriginalFailure);
            Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls + capture.SavedTemplateCalls);
            Assert.Empty(capture.DeletedTemplateIds); Assert.Null(capture.RememberedDefault);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanging -= changing; view.PropertyChanged -= changed;
            observation ??= view.LastOriginalFullTaskObservation;
            await JoinRecoveryTasksAsync(retained.Concat([command, observation?.ActualOriginalTask,
                observation?.ActualObserverBodyTask, observation?.ActualObserverTask]), assertion, null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidConfirmNormalFalseOrderAndEquality(bool statusAlreadyClears)
    {
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
        var view = CreateViewModel(transactions, capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "invalid raw amount"; view.IsConfirming = true;
        var notifications = new List<string>(); var retained = new List<Task?>(); var cleanup = new List<Exception>();
        Exception? assertion = null; OriginalActionFullTaskObserver? observation = null; Task? command = null;
        var clearOnce = statusAlreadyClears;
        System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
        { if (args.PropertyName == nameof(view.IsConfirming)) notifications.Add("changing:confirmation"); };
        System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
        {
            if (args.PropertyName == nameof(view.IsCaptureVisible)) notifications.Add("changed:capture");
            if (args.PropertyName == nameof(view.IsConfirming)) notifications.Add("changed:confirmation");
            if (clearOnce && args.PropertyName == nameof(view.StatusText))
            { clearOnce = false; view.IsConfirming = false; }
        };
        view.PropertyChanging += changing; view.PropertyChanged += changed;
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
            observation = view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            await command;
            Assert.NotNull(observation); await observation!.ActualOriginalTask!; await observation.ActualObserverTask!;
            Assert.Collection(notifications,
                value => Assert.Equal("changing:confirmation", value),
                value => Assert.Equal("changed:capture", value),
                value => Assert.Equal("changed:confirmation", value));
            Assert.False(view.IsConfirming); Assert.True(view.CanSaveRecord); Assert.Contains("valid amount", view.StatusText);
            Assert.Equal("invalid raw amount", view.CurrentRawRecovery!.ImmutablePayload.ImmutableRawInput.AmountText);
            Assert.Null(view.LastOriginalAction); Assert.Null(observation.OriginalFailure);
            Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls + capture.SavedTemplateCalls);
            Assert.Empty(capture.DeletedTemplateIds); Assert.Null(capture.RememberedDefault);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanging -= changing; view.PropertyChanged -= changed;
            observation ??= view.LastOriginalFullTaskObservation;
            await JoinRecoveryTasksAsync(retained.Concat([command, observation?.ActualOriginalTask,
                observation?.ActualObserverBodyTask, observation?.ActualObserverTask]), assertion, null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData("statusChanged")]
    [InlineData("confirmingChanging")]
    [InlineData("captureChanged")]
    public async Task InvalidConfirmCallbackFailureRetainsOriginalFullAndObserver(string boundary)
    {
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
        var view = CreateViewModel(transactions, capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "invalid raw amount"; view.IsConfirming = true;
        var failure = new IOException("Original invalid confirmation callback failure");
        var retained = new List<Task?>(); var cleanup = new List<Exception>(); Exception? assertion = null;
        OriginalActionFullTaskObserver? observation = null; Task? command = null; var armed = true;
        void ThrowOriginal()
        {
            if (!armed) return;
            armed = false; observation ??= view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            throw failure;
        }
        System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
        { if (boundary == "confirmingChanging" && args.PropertyName == nameof(view.IsConfirming)) ThrowOriginal(); };
        System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
        {
            if ((boundary == "statusChanged" && args.PropertyName == nameof(view.StatusText)) ||
                (boundary == "captureChanged" && args.PropertyName == nameof(view.IsCaptureVisible))) ThrowOriginal();
        };
        view.PropertyChanging += changing; view.PropertyChanged += changed;
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(command);
            observation ??= view.LastOriginalFullTaskObservation;
            retained.Add(observation?.ActualOriginalTask); retained.Add(observation?.ActualObserverTask);
            retained.Add(observation?.ActualObserverBodyTask);
            Assert.NotNull(observation); Assert.NotNull(observation!.ActualOriginalTask);
            Assert.Same(failure, await Record.ExceptionAsync(() => command));
            Assert.Same(failure, await Record.ExceptionAsync(() => observation.ActualOriginalTask!));
            await observation.ActualObserverTask!;
            Assert.Same(failure, observation.OriginalFailure); Assert.Null(observation.ReportingFailure);
            Assert.True(observation.OriginalAwaitCompleted); Assert.False(observation.OriginalAwaitSucceeded);
            Assert.Equal(boundary != "captureChanged", view.IsConfirming);
            Assert.Null(view.LastOriginalAction);
            Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls + capture.SavedTemplateCalls);
            Assert.Empty(capture.DeletedTemplateIds); Assert.Null(capture.RememberedDefault);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanging -= changing; view.PropertyChanged -= changed;
            observation ??= view.LastOriginalFullTaskObservation;
            await JoinRecoveryTasksAsync(retained.Concat([command, observation?.ActualOriginalTask,
                observation?.ActualObserverBodyTask, observation?.ActualObserverTask]), assertion, failure, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    private sealed class InvalidConfirmDraftFactory(RecoveryTestStores original, Action onCreate) : IFormRecoveryStoreFactory
    {
        internal int CreateCalls { get; private set; }
        public Innvt.Framework.Abstractions.Persistence.IConditionalDocumentStore<Innvt.Framework.Abstractions.Recovery.FormRecoveryPayload<TInput>> Create<TInput>(
            FormRecoverySlot slot, IFormRecoveryPayloadCodec<TInput> codec) where TInput : class
        {
            CreateCalls++; onCreate();
            return original.Create(slot, codec);
        }
        public string CreateRecordIdentity() => original.CreateRecordIdentity();
    }

    [Fact]
    public async Task InvalidSubmittedFinancialInputRemainsEditable()
    {
        var transactions = new RecordingTransactionService();
        var view = CreateViewModel(transactions, new(), new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "invalid raw amount"; view.IsConfirming = true;
        var retained = new List<Task?>(); Exception? assertion = null; var cleanup = new List<Exception>();
        try
        {
            var invalid = view.ConfirmSaveCommand.ExecuteAsync(null); retained.Add(invalid); await invalid;
            Assert.Equal(0, transactions.AddCalls); Assert.Null(view.LastOriginalAction);
            Assert.True(view.CanSaveRecord); Assert.False(view.IsRecordSaved); Assert.False(view.IsConfirming);
            Assert.Contains("valid amount", view.StatusText);
            view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
            var valid = view.ConfirmSaveCommand.ExecuteAsync(null);
            retained.Add(valid); retained.Add(view.LastOriginalMutationTask);
            retained.Add(view.LastOriginalUiBodyTask); retained.Add(view.LastOriginalDomainTask); retained.Add(view.LastOriginalDefaultTask);
            await valid;
            Assert.Equal(1, transactions.AddCalls); Assert.True(view.IsRecordSaved); Assert.False(view.CanSaveRecord);
        }
        catch (Exception error) { assertion = error; }
        finally { await JoinRecoveryTasksAsync(retained, assertion, null, cleanup); }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("correct")]
    [InlineData("default")]
    [InlineData("template")]
    [InlineData("delete")]
    public async Task AppShutdown_WaitsForExactTransactionChildAndCompleteFormEnvelope(string boundary)
    {
        var account = CreateAccount("Daily", Currency.INR);
        var template = CreateRecoveryTemplate(account, "Original");
        var id = Guid.NewGuid();
        var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var correct = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var defaults = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var savedTemplate = new TaskCompletionSource<TransactionCaptureTemplateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transactions = new RecordingTransactionService
        {
            AddCompletion = boundary == "add" ? add : null,
            CorrectCompletion = boundary == "correct" ? correct : null,
            EditedTransaction = new TransactionDto(id, account.Id, account.Name, 100m, Currency.INR,
                TransactionType.Expense, "food", "Food", "Original", new DateOnly(2026, 8, 2), [], false),
        };
        var capture = new RecordingCaptureService(new([], [template]))
        {
            RememberCompletion = boundary == "default" ? defaults : null,
            TemplateCompletion = boundary == "template" ? savedTemplate : null,
            DeleteCompletion = boundary == "delete" ? deletion : null,
        };
        var navigation = new RecordingNavigationService();
        var view = CreateViewModel(transactions, capture, navigation, [account]);
        if (boundary == "correct") view.EditingId = id;
        await view.OnNavigatedToAsync();
        view.AmountText = "100"; view.TemplateName = "Original"; view.CorrectionReason = "Original reason";
        if (boundary is "add" or "correct" or "default") await view.SaveCommand.ExecuteAsync(null);
        var disposed = 0;
        var shutdown = new Kanakkupilla.UI.Services.AppShutdownCoordinator(_work, [],
            view.OnNavigatedFromAsync, () => { disposed++; return Task.CompletedTask; });
        Task? command = null, original = null, body = null, child = null, close = null;
        Innvt.Framework.Core.Recovery.FormRecoverySession<Kanakkupilla.UI.Recovery.TransactionFormRawInput>.OriginalAction? action = null;
        Exception? assertion = null; var errors = new List<Exception>();
        try
        {
            command = boundary switch
            {
                "template" => view.SaveTemplateCommand.ExecuteAsync(null),
                "delete" => Assert.Single(view.Templates).DeleteCommand.ExecuteAsync(null),
                _ => view.ConfirmSaveCommand.ExecuteAsync(null),
            };
            original = view.LastOriginalMutationTask; body = view.LastOriginalUiBodyTask; action = view.LastOriginalAction;
            child = boundary == "default" ? view.LastOriginalDefaultTask : view.LastOriginalDomainTask;
            var actualChild = boundary switch
            {
                "add" => (Task)add.Task,
                "correct" => correct.Task,
                "default" => defaults.Task,
                "template" => savedTemplate.Task,
                _ => deletion.Task,
            };
            Assert.Same(actualChild, child); Assert.NotNull(original); Assert.NotNull(body); Assert.NotNull(action);
            Assert.NotSame(body, original); Assert.Same(original, action!.ActualFullTask);
            close = shutdown.CloseAsync();
            Assert.False(close.IsCompleted); Assert.False(original!.IsCompleted); Assert.False(body!.IsCompleted);
            Assert.Equal(0, disposed);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            add.TrySetResult(id); correct.TrySetResult(); defaults.TrySetResult();
            savedTemplate.TrySetResult(template); deletion.TrySetResult();
            await JoinRecoveryTasksAsync([child, body, original, command, close], assertion, null, errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
        Assert.Equal(1, disposed); Assert.True(shutdown.IsQuiescent); Assert.False(navigation.NavigatedToDashboard);
        Assert.True(action!.OriginalReturnObserved);
        if (boundary == "template") Assert.Same(template, action.ActualReturnedValue);
        else if (boundary == "add") Assert.Equal(id, Assert.IsType<Guid>(action.ActualReturnedValue));
        else if (boundary is "correct" or "delete") Assert.Null(action.ActualReturnedValue);
        else Assert.IsType<Guid>(action.ActualReturnedValue); // The earlier actual Add return survives its held defaults child.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosedTransactionWork_RefusesBeforeRawValidationAndGate(bool template)
    {
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
        var view = CreateViewModel(transactions, capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "100"; view.TemplateName = "Original";
        if (!template) await view.SaveCommand.ExecuteAsync(null);
        var drain = _work.CloseAdmission(); Task? command = null;
        Exception? assertion = null; var errors = new List<Exception>();
        Exception? refusal = null;
        try
        {
            command = template ? view.SaveTemplateCommand.ExecuteAsync(null) : view.ConfirmSaveCommand.ExecuteAsync(null);
            refusal = await Record.ExceptionAsync(() => command);
            Assert.IsAssignableFrom<OperationCanceledException>(refusal);
            Assert.Null(view.LastOriginalAction); Assert.Equal(0, transactions.AddCalls + transactions.CorrectCalls);
            Assert.Equal(0, capture.SavedTemplateCalls); Assert.Empty(capture.DeletedTemplateIds);
            Assert.False(view.IsSaving);
        }
        catch (Exception error) { assertion = error; }
        finally { await JoinRecoveryTasksAsync([command, drain], assertion, refusal, errors); }
        ThrowRecoveryTestFailures(assertion, errors);
    }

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

    [Fact]
    public async Task DeferredAdd_CopiesTagsAndCannotMarkAReplacementDraftSaved()
    {
        var transactions = new RecordingTransactionService
        {
            AddCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var capture = new RecordingCaptureService();
        var navigation = new RecordingNavigationService();
        var viewModel = CreateViewModel(transactions, capture, navigation, [CreateAccount("Daily", Currency.INR)]);
        await viewModel.OnNavigatedToAsync();
        viewModel.AmountText = "100";
        viewModel.SelectedTags.Add("original");
        await viewModel.SaveCommand.ExecuteAsync(null);
        var write = viewModel.ConfirmSaveCommand.ExecuteAsync(null);
        viewModel.SelectedTags.Clear();
        viewModel.SelectedTags.Add("changed while queued");
        await viewModel.OnNavigatedFromAsync();
        await viewModel.OnNavigatedToAsync();
        viewModel.AmountText = "250";
        viewModel.SelectedTags.Add("new draft");

        transactions.AddCompletion.SetResult(Guid.NewGuid());
        await write;

        Assert.Equal(["original"], transactions.ReceivedTags);
        Assert.False(viewModel.IsRecordSaved);
        Assert.False(viewModel.IsSaving);
        Assert.Equal("250", viewModel.AmountText);
        Assert.Equal(["new draft"], viewModel.SelectedTags);
        Assert.Null(capture.RememberedDefault);
        Assert.False(navigation.NavigatedToDashboard);
    }

    [Fact]
    public async Task DeferredTemplateSave_CapturesValuesWithoutPublishingIntoTheNextVisit()
    {
        var capture = new RecordingCaptureService
        {
            TemplateCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var account = CreateAccount("Daily", Currency.INR);
        var viewModel = CreateViewModel(new RecordingTransactionService(), capture,
            new RecordingNavigationService(), [account]);
        await viewModel.OnNavigatedToAsync();
        viewModel.AmountText = "120";
        viewModel.TemplateName = "Original";
        var write = viewModel.SaveTemplateCommand.ExecuteAsync(null);
        await viewModel.OnNavigatedFromAsync();
        await viewModel.OnNavigatedToAsync();
        viewModel.TemplateName = "New draft";

        capture.TemplateCompletion.SetResult(new TransactionCaptureTemplateDto(Guid.NewGuid(), "Original", 120m,
            TransactionType.Expense, account.Id, account.Name, account.Currency, "food", "Food", null, null, true, null));
        await write;

        Assert.Equal(("Original", 120m), capture.RequestedTemplate);
        Assert.Equal("New draft", viewModel.TemplateName);
        Assert.Empty(viewModel.Templates);
        Assert.Empty(viewModel.StatusText);
        Assert.False(viewModel.IsSaving);
    }

    [Fact]
    public async Task OptionalDefaultIoFailure_AfterCommitShowsSavedStateAndPreventsDuplicateRetry()
    {
        var transactions = new RecordingTransactionService();
        var navigation = new RecordingNavigationService();
        var capture = new RecordingCaptureService { RememberFailure = new IOException("Preference storage unavailable") };
        var viewModel = CreateViewModel(transactions, capture, navigation, [CreateAccount("Daily", Currency.INR)]);
        await viewModel.OnNavigatedToAsync();
        viewModel.AmountText = "100";
        await viewModel.SaveCommand.ExecuteAsync(null);

        await viewModel.ConfirmSaveCommand.ExecuteAsync(null);
        Assert.Equal("Transaction saved locally. Capture defaults could not be updated. This record is already saved.", viewModel.StatusText);
        viewModel.KeepEditingCommand.Execute(null);
        viewModel.CalculatorInputCommand.Execute("C");
        await viewModel.SaveCommand.ExecuteAsync(null);
        await viewModel.ConfirmSaveCommand.ExecuteAsync(null);

        Assert.Equal(1, transactions.AddCalls);
        Assert.True(viewModel.IsRecordSaved);
        Assert.False(viewModel.CanSaveRecord);
        Assert.False(viewModel.IsConfirming);
        Assert.Contains("Transaction saved locally", viewModel.StatusText, StringComparison.Ordinal);
        Assert.Contains("defaults could not be updated", viewModel.StatusText, StringComparison.Ordinal);
        Assert.False(navigation.NavigatedToDashboard);
    }

    [Fact]
    public async Task HiddenTemplateCategory_RemainsCanonicalWhileItsPresentationLoads()
    {
        var account = CreateAccount("Daily", Currency.INR);
        var template = new TransactionCaptureTemplateDto(Guid.NewGuid(), "Insurance", 275m,
            TransactionType.Expense, account.Id, account.Name, account.Currency, "insurance",
            "Insurance", null, null, true, null);
        var capture = new RecordingCaptureService(new TransactionCaptureStateDto([], [template]));
        var release = new TaskCompletionSource<CategoryPresentationCatalogDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        CategoryPresentationItemDto Item(string key, bool visible) => new(TransactionType.Expense,
            key, key, key == "insurance" ? "Insurance custom" : key, "essentials", "Essentials", "Category.Group.Essentials", "shield",
            "#123456", visible, SpendingNature.Unspecified, [], 0, false);
        var visibleCatalog = new CategoryPresentationCatalogDto(TransactionType.Expense, 1, 0,
            [new("essentials", "Essentials", "Category.Group.Essentials", [Item("food", true)])]);
        var categories = RecordingServiceProxy.Create<ICategoryPresentationService>((method, args) =>
        {
            Assert.Equal(nameof(ICategoryPresentationService.GetCatalogAsync), method.Name);
            Assert.True((bool)args![2]!);
            return ++requests == 1 ? Task.FromResult(visibleCatalog) : release.Task;
        });
        var viewModel = new AddEditTransactionViewModel(new RecordingNavigationService(),
            new RecordingTransactionService(), capture, new StubAccountService([account]), new FixedTimeProvider(),
            _work, categories);
        await viewModel.OnNavigatedToAsync();

        Assert.Single(viewModel.Templates).ApplyCommand.Execute(null);
        Assert.Equal("insurance", viewModel.Category);
        Assert.Equal("insurance", viewModel.SelectedCategory?.Key);
        var hydrated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(AddEditTransactionViewModel.SelectedCategory) &&
                viewModel.SelectedCategory?.Label == "Insurance custom") hydrated.TrySetResult();
        };
        release.TrySetResult(new CategoryPresentationCatalogDto(TransactionType.Expense, 1, 1,
            [new("essentials", "Essentials", "Category.Group.Essentials", [Item("food", true), Item("insurance", false)])]));
        await hydrated.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal("insurance", viewModel.Category);
        Assert.False(viewModel.SelectedCategory?.IsVisible);
    }

    [Fact]
    public async Task OversizedSplitText_DoesNotOverflowSummaryOrReachPersistence()
    {
        var transactions = new RecordingTransactionService();
        var viewModel = CreateViewModel(transactions, new RecordingCaptureService(),
            new RecordingNavigationService(), [CreateAccount("Daily", Currency.INR)]);
        await viewModel.OnNavigatedToAsync();
        viewModel.AmountText = "100";
        viewModel.IsSplit = true;
        var maximum = decimal.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var split in viewModel.SplitAllocations)
            split.AmountText = maximum;

        Assert.Contains("supported range", viewModel.SplitSummary, StringComparison.OrdinalIgnoreCase);
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Contains("supported range", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.False(viewModel.IsConfirming);
        Assert.Equal(0, transactions.AddCalls);
    }
    [Fact]
    public async Task AddFlow_ReviewsWithoutWritingThenConfirmsExactlyOnce()
    {
        var account = CreateAccount("Daily", Currency.INR);
        var transactions = new RecordingTransactionService();
        var capture = new RecordingCaptureService();
        var navigation = new RecordingNavigationService();
        var viewModel = CreateViewModel(
            transactions,
            capture,
            navigation,
            [account]);

        await viewModel.OnNavigatedToAsync();
        viewModel.AmountText = "499";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsConfirming);
        Assert.False(viewModel.IsCaptureVisible);
        Assert.Equal(0, transactions.AddCalls);
        Assert.Null(capture.RememberedDefault);

        viewModel.KeepEditingCommand.Execute(null);
        Assert.False(viewModel.IsConfirming);
        Assert.Equal(0, transactions.AddCalls);

        await viewModel.SaveCommand.ExecuteAsync(null);
        await viewModel.ConfirmSaveCommand.ExecuteAsync(null);

        Assert.Equal(1, transactions.AddCalls);
        Assert.Equal(
            (TransactionType.Expense, account.Id, "food", (Guid?)null),
            capture.RememberedDefault);
        Assert.True(navigation.NavigatedToDashboard);
    }

    [Fact]
    public async Task Calculator_SupportsChainedEntryAndRejectsDivisionByZero()
    {
        var viewModel = CreateViewModel(
            new RecordingTransactionService(),
            new RecordingCaptureService(),
            new RecordingNavigationService(),
            [CreateAccount("Daily", Currency.INR)]);
        await viewModel.OnNavigatedToAsync();

        Enter(viewModel, "C", "5", "0", "+", "2", "5", "=", "*", "2", "=");

        Assert.Equal("150", viewModel.AmountText);
        Assert.Equal(150m, viewModel.Amount);
        Assert.Empty(viewModel.CalculatorContext);

        Enter(viewModel, "/", "0", "=");

        Assert.Equal("0", viewModel.AmountText);
        Assert.Equal("Cannot divide by zero.", viewModel.StatusText);
    }

    [Fact]
    public async Task DefaultsAndTemplates_OnlyPopulateAvailablePrimaryFields()
    {
        var daily = CreateAccount("Daily", Currency.INR);
        var salary = CreateAccount("Salary", Currency.INR);
        var template = new TransactionCaptureTemplateDto(
            Guid.NewGuid(),
            "Lunch",
            275m,
            TransactionType.Expense,
            daily.Id,
            "Daily",
            Currency.INR,
            "food",
            "Food & Dining",
            null,
            null,
            true,
            null);
        var capture = new RecordingCaptureService(new TransactionCaptureStateDto(
            [new TransactionCaptureDefaultDto(TransactionType.Income, salary.Id, "salary", null)],
            [template]));
        var viewModel = CreateViewModel(
            new RecordingTransactionService(),
            capture,
            new RecordingNavigationService(),
            [daily, salary]);
        await viewModel.OnNavigatedToAsync();

        viewModel.SelectTypeCommand.Execute(TransactionType.Income);

        Assert.Equal(salary.Id, viewModel.SelectedAccountId);
        Assert.Equal("salary", viewModel.Category);

        var templateItem = Assert.Single(viewModel.Templates);
        templateItem.ApplyCommand.Execute(null);

        Assert.Equal(TransactionType.Expense, viewModel.TransactionType);
        Assert.Equal(daily.Id, viewModel.SelectedAccountId);
        Assert.Equal("food", viewModel.Category);
        Assert.Equal(275m, viewModel.Amount);
        Assert.False(viewModel.IsConfirming);
        Assert.Equal(0, capture.SavedTemplateCalls);
    }

    [Fact]
    public async Task SaveTemplate_PersistsShortcutWithoutWritingTransaction()
    {
        var account = CreateAccount("Daily", Currency.INR);
        var transactions = new RecordingTransactionService();
        var capture = new RecordingCaptureService();
        var viewModel = CreateViewModel(
            transactions,
            capture,
            new RecordingNavigationService(),
            [account]);
        await viewModel.OnNavigatedToAsync();
        viewModel.AmountText = "120.50";
        viewModel.TemplateName = "Coffee";

        await viewModel.SaveTemplateCommand.ExecuteAsync(null);

        Assert.Equal(1, capture.SavedTemplateCalls);
        Assert.Equal(0, transactions.AddCalls);
        Assert.True(viewModel.HasTemplates);
        Assert.Equal("Coffee", Assert.Single(viewModel.Templates).Name);
        Assert.False(viewModel.IsConfirming);
    }

    [Fact]
    public async Task RecoveryRawCopy_PreservesInvalidTextAndOrderedIndependentRows()
    {
        var view = CreateViewModel(new(), new(), new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync();
        view.AmountText = " invalid amount ";
        view.TransactionDateText = " not a date ";
        view.Note = null;
        view.CorrectionReason = " reason ";
        view.TagInput = " unfinished ";
        view.TemplateName = " name ";
        view.SelectedTags.Add(" B "); view.SelectedTags.Add("a");
        view.IsSplit = true;
        view.SplitAllocations[0].AmountText = " pending ";
        view.SplitAllocations[1].AmountText = " 2.00 ";
        var snapshot = view.CaptureRawRecoverySnapshot();
        var raw = snapshot.ImmutablePayload.ImmutableRawInput;
        await view.OnNavigatedFromAsync();
        Assert.Equal(" invalid amount ", raw.AmountText);
        Assert.Equal(" not a date ", raw.TransactionDateText);
        Assert.Null(raw.Note);
        Assert.Equal(" reason ", raw.CorrectionReason);
        Assert.Equal(" unfinished ", raw.TagInput);
        Assert.Equal(" name ", raw.TemplateName);
        Assert.Equal(new[] { " B ", "a" }, raw.SelectedTags);
        Assert.Equal(new[] { " pending ", " 2.00 " }, raw.SplitAllocations.Select(row => row.AmountText));
        Assert.Equal(new[] { 0, 1 }, raw.SplitAllocations.Select(row => row.Ordinal));
        Assert.DoesNotContain("invalid amount", raw.ToString(), StringComparison.Ordinal);
        Assert.Null(view.CurrentRawRecovery);
        Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
    }

    [Fact]
    public async Task RecoveryReviewAndInvalidConfirmation_StayInert()
    {
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
        var view = CreateViewModel(transactions, capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "100";
        await view.SaveCommand.ExecuteAsync(null);
        Assert.Null(view.LastOriginalMutationTask);
        view.AmountText = " invalid ";
        await view.ConfirmSaveCommand.ExecuteAsync(null);
        view.TemplateName = "shortcut";
        await view.SaveTemplateCommand.ExecuteAsync(null);
        Assert.Equal(0, transactions.AddCalls); Assert.Equal(0, transactions.CorrectCalls);
        Assert.Equal(0, capture.SavedTemplateCalls); Assert.Null(capture.RememberedDefault);
        Assert.False(view.IsConfirming);
    }

    [Fact]
    public async Task RecoveryAdd_ReturnAndHeldDefaultBelongToTheSameFullProducer()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
        var add = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var defaults = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transactions = new RecordingTransactionService { AddCompletion = add };
        var capture = new RecordingCaptureService { RememberCompletion = defaults, OnRemember = _ => entered.TrySetResult() };
        var view = CreateViewModel(transactions, capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = " 100.00 "; view.Note = " original note ";
        view.SelectedTags.Add("original"); await view.SaveCommand.ExecuteAsync(null);
        Task? command = null, original = null; Exception? assertion = null; var cleanup = new List<Exception>();
        var id = Guid.NewGuid();
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody; original = view.LastOriginalMutationTask;
            Assert.NotNull(original); Assert.Same(add.Task, view.LastOriginalDomainTask);
            var action = Assert.IsType<Innvt.Framework.Core.Recovery.FormRecoverySession<Kanakkupilla.UI.Recovery.TransactionFormRawInput>.OriginalAction>(view.LastOriginalAction);
            Assert.Same(original, action.ActualFullTask);
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, action, original!, view.LastOriginalUiBodyTask!, originalObservation!);
            view.AmountText = "999"; view.Note = "later"; view.SelectedTags.Clear();
            add.TrySetResult(id); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Same(defaults.Task, view.LastOriginalDefaultTask);
            Assert.Equal(id, view.LastOriginalDomainReturn); Assert.True(action.OriginalReturnObserved);
            Assert.False(original!.IsCompleted); Assert.True(view.IsRecordSaved);
            Assert.True(custody!.HasOriginalCustody); Assert.Equal(1, transactions.AddCalls);
            Assert.Equal(" 100.00 ", action.Captured.ImmutablePayload.ImmutableRawInput.AmountText);
            Assert.Equal(new[] { "original" }, transactions.ReceivedTags);
            Assert.Equal(100m, transactions.ReceivedAmount); Assert.Equal(" original note ", transactions.ReceivedNote);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            add.TrySetResult(id); defaults.TrySetResult();
            await JoinRecoveryTasksAsync([add.Task, defaults.Task, original, command, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask], assertion, null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
        Assert.True(custody!.HasOriginalCustody);
    }

    [Fact]
    public async Task RecoveryCorrect_CopiesSplitInputAndOriginalVoidReturn()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
        var account = CreateAccount("Daily", Currency.INR); var id = Guid.NewGuid();
        var correct = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transaction = new TransactionDto(id, account.Id, account.Name, 100m, Currency.INR,
            TransactionType.Expense, "split", "Split", " note ", new DateOnly(2026, 8, 1), ["old"], false,
            SplitAllocations: [new(Guid.NewGuid(), "food", "Food", 40m, 0), new(Guid.NewGuid(), "transport", "Transport", 60m, 1)]);
        var transactions = new RecordingTransactionService { EditedTransaction = transaction, CorrectCompletion = correct };
        var capture = new RecordingCaptureService(); var view = CreateViewModel(transactions, capture, new(), [account]);
        view.EditingId = id; await view.OnNavigatedToAsync(); view.CorrectionReason = " original reason ";
        await view.SaveCommand.ExecuteAsync(null);
        Task? command = null, original = null; Exception? assertion = null; var cleanup = new List<Exception>();
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody; original = view.LastOriginalMutationTask;
            Assert.Same(correct.Task, view.LastOriginalDomainTask);
            var action = view.LastOriginalAction!;
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, action, original!, view.LastOriginalUiBodyTask!, originalObservation!);
            view.CorrectionReason = "later"; view.SplitAllocations[0].AmountText = "99";
            correct.TrySetResult(); await original!; await command;
            Assert.True(action.OriginalReturnObserved); Assert.Null(action.ActualReturnedValue);
            Assert.True(custody!.HasOriginalCustody); Assert.Null(view.LastOriginalDefaultTask);
            Assert.Equal(id, transactions.CorrectedId); Assert.Equal(" original reason ", transactions.ReceivedReason);
            Assert.Equal(new[] { 40m, 60m }, transactions.ReceivedSplits!.Select(row => row.Amount));
            Assert.Equal(0, transactions.AddCalls); Assert.Null(capture.RememberedDefault);
        }
        catch (Exception failure) { assertion = failure; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            correct.TrySetResult();
            await JoinRecoveryTasksAsync([correct.Task, original, command, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask], assertion, null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Fact]
    public async Task RecoveryDefaultFailure_RetainsTheAddReturnWithoutDuplicateRetry()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
        var failure = new IOException("Original default storage failure");
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService { RememberFailure = failure };
        var view = CreateViewModel(transactions, capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "100"; await view.SaveCommand.ExecuteAsync(null);
        Task? command = null, original = null; Exception? assertion = null; var cleanup = new List<Exception>();
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody; original = view.LastOriginalMutationTask;
            await command; var action = view.LastOriginalAction!;
            custody = view.LastOriginalActionCustody; Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, action, original!, view.LastOriginalUiBodyTask!, originalObservation!);
            Assert.True(action.OriginalReturnObserved); Assert.IsType<Guid>(action.ActualReturnedValue);
            Assert.Same(failure, action.FirstFailure); Assert.True(view.IsRecordSaved);
            Assert.Contains("already saved", view.StatusText, StringComparison.Ordinal);
            view.StatusText = string.Empty; view.KeepEditingCommand.Execute(null);
            view.CalculatorInputCommand.Execute("C");
            Assert.Contains("defaults could not be updated", view.StatusText, StringComparison.Ordinal);
            await view.SaveCommand.ExecuteAsync(null); await view.ConfirmSaveCommand.ExecuteAsync(null);
            Assert.Equal(1, transactions.AddCalls); Assert.True(custody!.HasOriginalCustody);
        }
        catch (Exception error) { assertion = error; }
        finally { originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation; await JoinRecoveryTasksAsync([view.LastOriginalDefaultTask, original, command, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask], assertion, failure, cleanup); }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Fact]
    public async Task RecoveryTemplate_LateDtoStaysWithTheOriginalSession()
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
        var account = CreateAccount("Daily", Currency.INR);
        var release = new TaskCompletionSource<TransactionCaptureTemplateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var capture = new RecordingCaptureService { TemplateCompletion = release }; var transactions = new RecordingTransactionService();
        var view = CreateViewModel(transactions, capture, new(), [account]);
        await view.OnNavigatedToAsync(); view.AmountText = "120"; view.TemplateName = " original ";
        var dto = new TransactionCaptureTemplateDto(Guid.NewGuid(), "original", 120m, TransactionType.Expense,
            account.Id, account.Name, account.Currency, "food", "Food", null, null, true, null);
        Task? command = null, original = null; Exception? assertion = null; var cleanup = new List<Exception>();
        try
        {
            command = view.SaveTemplateCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody; original = view.LastOriginalMutationTask;
            var action = view.LastOriginalAction!; Assert.Same(release.Task, view.LastOriginalDomainTask);
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, action, original!, view.LastOriginalUiBodyTask!, originalObservation!);
            await view.OnNavigatedFromAsync(); Assert.Null(view.LastOriginalMutationTask);
            await view.OnNavigatedToAsync(); view.TemplateName = "new visit";
            var current = view.CaptureRawRecoverySnapshot();
            Assert.True(custody!.HasOriginalCustody); Assert.False(view.HasDraftRecoveryAdapter);
            release.TrySetResult(dto); await original!; await command;
            Assert.Same(dto, action.ActualReturnedValue); Assert.True(action.OriginalReturnObserved);
            Assert.True(custody!.HasOriginalCustody);
            Assert.Equal(" original ", action.Captured.ImmutablePayload.ImmutableRawInput.TemplateName);
            Assert.Same(current, view.CurrentRawRecovery); Assert.Equal("new visit", view.TemplateName);
            Assert.Empty(view.Templates); Assert.Equal(0, transactions.AddCalls); Assert.Null(capture.RememberedDefault);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            release.TrySetResult(dto);
            await JoinRecoveryTasksAsync([release.Task, original, command, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask], assertion, null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoveryFailedPublication_ReleasesBothOriginalGatesWithoutWriting(bool template)
    {
        var failure = new InvalidOperationException("Original IsSaving observer failure");
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService();
        var view = CreateViewModel(transactions, capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "100"; view.TemplateName = "shortcut";
        if (!template) await view.SaveCommand.ExecuteAsync(null);
        System.ComponentModel.PropertyChangedEventHandler throwing = (_, args) =>
        { if (args.PropertyName == nameof(view.IsSaving) && view.IsSaving) throw failure; };
        view.PropertyChanged += throwing;
        Task? command = null, original = null; Exception? assertion = null; var cleanup = new List<Exception>();
        try
        {
            command = template ? view.SaveTemplateCommand.ExecuteAsync(null) : view.ConfirmSaveCommand.ExecuteAsync(null);
            original = view.LastOriginalMutationTask;
            Assert.NotNull(original); Assert.Same(failure, await Record.ExceptionAsync(() => original!));
            Assert.Same(failure, view.LastOriginalAction!.FirstFailure);
            Assert.Equal(0, transactions.AddCalls); Assert.Equal(0, capture.SavedTemplateCalls); Assert.Null(capture.RememberedDefault);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= throwing;
            await JoinRecoveryTasksAsync([original, command], assertion, failure, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
        Assert.True(view.CanSaveRecord); // IsSaving publication failed before any financial invocation.
        if (template) await view.SaveTemplateCommand.ExecuteAsync(null);
        else { await view.SaveCommand.ExecuteAsync(null); await view.ConfirmSaveCommand.ExecuteAsync(null); }
        Assert.Equal(template ? 1 : 0, capture.SavedTemplateCalls);
        Assert.Equal(template ? 0 : 1, transactions.AddCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoveryLateAdd_UsesItsOwnSessionAfterDeparture(bool fails)
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
        var failure = new IOException("Original transaction failure");
        var release = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var transactions = new RecordingTransactionService { AddCompletion = release }; var capture = new RecordingCaptureService();
        var view = CreateViewModel(transactions, capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "100"; view.Note = "old visit"; await view.SaveCommand.ExecuteAsync(null);
        Task? command = null, original = null; Exception? assertion = null; var cleanup = new List<Exception>();
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody; original = view.LastOriginalMutationTask;
            var action = view.LastOriginalAction!;
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, action, original!, view.LastOriginalUiBodyTask!, originalObservation!);
            await view.OnNavigatedFromAsync(); Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalAction);
            await view.OnNavigatedToAsync(); view.Note = "new visit";
            var current = view.CaptureRawRecoverySnapshot();
            Assert.True(custody!.HasOriginalCustody); Assert.False(view.HasDraftRecoveryAdapter);
            if (fails) release.TrySetException(failure); else release.TrySetResult(Guid.NewGuid());
            await original!; await command;
            Assert.Same(current, view.CurrentRawRecovery); Assert.Null(view.LastOriginalAction); Assert.False(view.IsRecordSaved);
            Assert.True(view.CanSaveRecord);
            Assert.True(custody!.HasOriginalCustody); Assert.Equal(1, transactions.AddCalls);
            Assert.DoesNotContain("result is not confirmed", view.StatusText);
            Assert.DoesNotContain("Transaction saved locally", view.StatusText);
            Assert.Equal("old visit", action.Captured.ImmutablePayload.ImmutableRawInput.Note);
            Assert.Equal("new visit", current.ImmutablePayload.ImmutableRawInput.Note); Assert.Null(capture.RememberedDefault);
            if (fails) Assert.Same(failure, action.FirstFailure); else Assert.True(action.OriginalReturnObserved);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            if (fails) release.TrySetException(failure); else release.TrySetResult(Guid.NewGuid());
            await JoinRecoveryTasksAsync([release.Task, original, command, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask], assertion, fails ? failure : null, cleanup);
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Fact]
    public async Task RecoveryThrowingLeave_DetachesBeforeTheOriginalTokenCallback()
    {
        var failure = new InvalidOperationException("Original visit cancellation callback");
        var defaults = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration registration = default;
        var capture = new RecordingCaptureService
        {
            RememberCompletion = defaults,
            OnRemember = ct => { registration = ct.Register(() => throw failure); entered.TrySetResult(); }
        };
        var view = CreateViewModel(new(), capture, new(), [CreateAccount("Daily", Currency.INR)]);
        await view.OnNavigatedToAsync(); view.AmountText = "100"; view.Note = "old visit"; await view.SaveCommand.ExecuteAsync(null);
        Task? command = null, original = null; Exception? assertion = null; var cleanup = new List<Exception>();
        try
        {
            command = view.ConfirmSaveCommand.ExecuteAsync(null); original = view.LastOriginalMutationTask;
            var action = view.LastOriginalAction!; await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var departure = await Record.ExceptionAsync(() => view.OnNavigatedFromAsync());
            Assert.NotNull(departure); Assert.Contains(failure, Assert.IsType<AggregateException>(departure).InnerExceptions);
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalAction);
            Assert.Throws<InvalidOperationException>(() => view.CaptureRawRecoverySnapshot());
            registration.Dispose(); await view.OnNavigatedToAsync(); view.Note = "new visit";
            var current = view.CaptureRawRecoverySnapshot(); defaults.TrySetResult(); await original!; await command;
            Assert.Same(current, view.CurrentRawRecovery); Assert.Equal("new visit", view.Note);
            Assert.Equal("old visit", action.Captured.ImmutablePayload.ImmutableRawInput.Note);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            defaults.TrySetResult();
            await JoinRecoveryTasksAsync([defaults.Task, original, command], assertion, null, cleanup);
            try { registration.Dispose(); } catch (Exception error) { cleanup.Add(error); }
        }
        ThrowRecoveryTestFailures(assertion, cleanup);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoveryTemplateDelete_PublicationFailureReleasesGateAndPreservesOrderedErrors(bool cleanupFails)
    {
        var account = CreateAccount("Daily", Currency.INR);
        var template = CreateRecoveryTemplate(account, "Original");
        var capture = new RecordingCaptureService(new([], [template]));
        var view = CreateViewModel(new(), capture, new(), [account]);
        await view.OnNavigatedToAsync();
        var first = new InvalidOperationException("Original saving publication");
        var second = new IOException("Original saving cleanup");
        var publicationArmed = true; var cleanupArmed = cleanupFails;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName != nameof(AddEditTransactionViewModel.IsSaving)) return;
            if (view.IsSaving && publicationArmed) { publicationArmed = false; throw first; }
            if (!view.IsSaving && cleanupArmed) { cleanupArmed = false; throw second; }
        };
        Task? command = null, original = null, retry = null, retryOriginal = null;
        Exception? assertion = null, outcome = null; var errors = new List<Exception>();
        view.PropertyChanged += handler;
        try
        {
            command = Assert.Single(view.Templates).DeleteCommand.ExecuteAsync(null);
            original = view.LastOriginalMutationTask;
            var action = view.LastOriginalAction;
            Assert.NotNull(original); Assert.NotNull(action); Assert.Same(original, action.ActualFullTask);
            outcome = await Record.ExceptionAsync(() => original!);
            if (cleanupFails)
            {
                var aggregate = Assert.IsType<AggregateException>(outcome);
                Assert.Collection(aggregate.InnerExceptions, error => Assert.Same(first, error), error => Assert.Same(second, error));
            }
            else Assert.Same(first, outcome);
            Assert.Same(first, action.FirstFailure); Assert.False(action.OriginalReturnObserved);
            Assert.Null(view.LastOriginalDomainTask); Assert.Empty(capture.DeletedTemplateIds); Assert.False(view.IsSaving);
            view.PropertyChanged -= handler;
            retry = Assert.Single(view.Templates).DeleteCommand.ExecuteAsync(null); retryOriginal = view.LastOriginalMutationTask;
            await retry;
            Assert.Equal([template.Id], capture.DeletedTemplateIds); Assert.Empty(view.Templates);
            Assert.True(view.LastOriginalAction!.OriginalReturnObserved); Assert.Null(view.LastOriginalDomainReturn);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= handler;
            await JoinRecoveryTasksAsync([original, command, retryOriginal, retry], assertion, outcome, errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoveryTemplateDelete_HeldChildRetainsOriginalVisitReturnAndFailure(bool fails)
    {
        OriginalActionFullTaskObserver? originalObservation = null;
        FormRecoveryActions<TransactionFormRawInput>.OriginalWork? custody = null;
        var account = CreateAccount("Daily", Currency.INR);
        var template = CreateRecoveryTemplate(account, "Original");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capture = new RecordingCaptureService(new([], [template])) { DeleteCompletion = release };
        var view = CreateViewModel(new(), capture, new(), [account]); await view.OnNavigatedToAsync();
        view.Note = "old visit"; view.TemplateName = "unrelated editor name";
        var failure = new IOException("Original deletion failure");
        Task? command = null, original = null, departure = null, nextVisit = null;
        Exception? assertion = null; var errors = new List<Exception>();
        try
        {
            command = Assert.Single(view.Templates).DeleteCommand.ExecuteAsync(null);
            originalObservation = view.LastOriginalFullTaskObservation;
            custody = view.LastOriginalActionCustody; original = view.LastOriginalMutationTask;
            var action = view.LastOriginalAction!;
            custody = view.LastOriginalActionCustody;
            Assert.False(view.HasDraftRecoveryAdapter);
            OriginalActionCustodyAssertions.Rooted(custody, action, original!, view.LastOriginalUiBodyTask!, originalObservation!);
            Assert.Same(release.Task, view.LastOriginalDomainTask); Assert.Same(original, action.ActualFullTask);
            Assert.Equal([template.Id], capture.DeletedTemplateIds);
            departure = view.OnNavigatedFromAsync(); await departure;
            Assert.Null(view.CurrentRawRecovery); Assert.Null(view.LastOriginalAction); Assert.Null(view.LastOriginalMutationTask);
            nextVisit = view.OnNavigatedToAsync(); await nextVisit;
            view.Note = "new visit"; view.AmountText = "invalid new draft"; view.TransactionDateText = "invalid date";
            view.SelectedAccount = null; view.SelectedAccountId = null;
            var current = view.CaptureRawRecoverySnapshot(); var newItem = Assert.Single(view.Templates);
            Assert.True(custody!.HasOriginalCustody); Assert.False(view.HasDraftRecoveryAdapter);
            if (fails) release.TrySetException(failure); else release.TrySetResult();
            await original!; await command;
            Assert.Same(current, view.CurrentRawRecovery); Assert.Same(newItem, Assert.Single(view.Templates));
            Assert.Equal("invalid new draft", view.AmountText); Assert.Equal("new visit", view.Note); Assert.Null(view.LastOriginalAction);
            Assert.Equal("old visit", action.Captured.ImmutablePayload.ImmutableRawInput.Note);
            Assert.Equal("unrelated editor name", action.Captured.ImmutablePayload.ImmutableRawInput.TemplateName);
            Assert.True(custody!.HasOriginalCustody); Assert.Equal([template.Id], capture.DeletedTemplateIds);
            if (fails) { Assert.Same(failure, action.FirstFailure); Assert.False(action.OriginalReturnObserved); }
            else { Assert.True(action.OriginalReturnObserved); Assert.Null(action.FirstFailure); }
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            originalObservation ??= custody?.ActionObserver ?? view.LastOriginalFullTaskObservation;
            if (fails) release.TrySetException(failure); else release.TrySetResult();
            await JoinRecoveryTasksAsync([release.Task, original, command, departure, nextVisit, originalObservation?.ActualOriginalTask, originalObservation?.ActualObserverBodyTask, originalObservation?.ActualObserverTask], assertion, fails ? failure : null, errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    [Fact]
    public async Task RecoveryTemplateRows_OldApplyAndDeleteCannotRecaptureNewVisitAndCurrentDeleteIgnoresEditorValidation()
    {
        var account = CreateAccount("Daily", Currency.INR); var template = CreateRecoveryTemplate(account, "Original");
        var transactions = new RecordingTransactionService(); var capture = new RecordingCaptureService(new([], [template]));
        var view = CreateViewModel(transactions, capture, new(), [account]); await view.OnNavigatedToAsync();
        var old = Assert.Single(view.Templates);
        Task? departure = null, nextVisit = null, oldDelete = null, currentDelete = null, original = null;
        Exception? assertion = null; var errors = new List<Exception>();
        try
        {
            departure = view.OnNavigatedFromAsync(); await departure; nextVisit = view.OnNavigatedToAsync(); await nextVisit;
            view.AmountText = "new invalid draft"; view.TransactionDateText = "new invalid date"; view.TemplateName = "new editor name";
            view.SelectedAccount = null; view.SelectedAccountId = null; view.Note = "new visit";
            var current = view.CaptureRawRecoverySnapshot();
            old.ApplyCommand.Execute(null); oldDelete = old.DeleteCommand.ExecuteAsync(null); await oldDelete;
            Assert.Same(current, view.CurrentRawRecovery); Assert.Equal("new invalid draft", view.AmountText);
            Assert.Equal("new invalid date", view.TransactionDateText); Assert.Equal("new editor name", view.TemplateName);
            Assert.Null(view.LastOriginalAction); Assert.Empty(capture.DeletedTemplateIds);
            var item = Assert.Single(view.Templates); item.ApplyCommand.Execute(null);
            Assert.Equal(template.Amount, view.Amount); Assert.Equal(template.Category, view.Category);
            view.SelectedAccount = null; view.SelectedAccountId = null; view.AmountText = "still invalid"; view.TransactionDateText = "still invalid";
            currentDelete = item.DeleteCommand.ExecuteAsync(null); original = view.LastOriginalMutationTask;
            await currentDelete;
            Assert.Equal([template.Id], capture.DeletedTemplateIds); Assert.Empty(view.Templates);
            Assert.True(view.LastOriginalAction!.OriginalReturnObserved); Assert.Null(view.LastOriginalDomainReturn);
            Assert.Equal("still invalid", view.CurrentRawRecovery!.ImmutablePayload.ImmutableRawInput.AmountText);
            Assert.Equal(0, transactions.AddCalls); Assert.Equal(0, transactions.CorrectCalls);
            Assert.Equal(0, capture.SavedTemplateCalls); Assert.Null(capture.RememberedDefault);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            await JoinRecoveryTasksAsync([departure, nextVisit, oldDelete, original, currentDelete], assertion, null, errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoveryTemplateRowPublication_ReentrantCollectionObserverStopsLaterOldPublication(bool onRemove)
    {
        var account = CreateAccount("Daily", Currency.INR); var template = CreateRecoveryTemplate(account, "Original");
        var release = new TaskCompletionSource<TransactionCaptureTemplateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var capture = new RecordingCaptureService(new([], [template])) { TemplateCompletion = release };
        var view = CreateViewModel(new(), capture, new(), [account]); await view.OnNavigatedToAsync();
        view.AmountText = "120"; view.TemplateName = "Changed";
        var returned = template with { Name = "Changed", Amount = 120m };
        Task? command = null, original = null, departure = null, nextVisit = null;
        Exception? assertion = null; var errors = new List<Exception>();
        var armed = true; var newVisitPublished = false; var laterOldHasTemplates = 0;
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<Kanakkupilla.UI.Recovery.TransactionFormRawInput>? current = null;
        System.Collections.Specialized.NotifyCollectionChangedEventHandler collection = (_, args) =>
        {
            var target = onRemove ? System.Collections.Specialized.NotifyCollectionChangedAction.Remove : System.Collections.Specialized.NotifyCollectionChangedAction.Add;
            if (!armed || args.Action != target) return;
            armed = false; departure = view.OnNavigatedFromAsync(); nextVisit = view.OnNavigatedToAsync();
            Assert.True(departure.IsCompletedSuccessfully); Assert.True(nextVisit.IsCompletedSuccessfully);
            view.AmountText = "new visit amount"; view.TemplateName = "new visit name"; current = view.CaptureRawRecoverySnapshot();
            newVisitPublished = true;
        };
        System.ComponentModel.PropertyChangedEventHandler properties = (_, args) =>
        {
            if (newVisitPublished && args.PropertyName == nameof(AddEditTransactionViewModel.HasTemplates)) laterOldHasTemplates++;
        };
        view.Templates.CollectionChanged += collection; view.PropertyChanged += properties;
        try
        {
            command = view.SaveTemplateCommand.ExecuteAsync(null); original = view.LastOriginalMutationTask; var action = view.LastOriginalAction!;
            Assert.Same(release.Task, view.LastOriginalDomainTask); release.TrySetResult(returned); await original!; await command;
            Assert.False(armed); Assert.NotNull(current); Assert.Same(current, view.CurrentRawRecovery);
            Assert.Equal("new visit amount", view.AmountText); Assert.Equal("new visit name", view.TemplateName);
            Assert.Equal(template.Name, Assert.Single(view.Templates).Name); Assert.Equal(0, laterOldHasTemplates);
            Assert.True(action.OriginalReturnObserved); Assert.Equal(1, capture.SavedTemplateCalls);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.Templates.CollectionChanged -= collection; view.PropertyChanged -= properties; release.TrySetResult(returned);
            await JoinRecoveryTasksAsync([release.Task, original, command, departure, nextVisit], assertion, null, errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecoveryTemplateApply_ReentrantInputObserverStopsRemainingOldFields(bool categoryRefresh)
    {
        var account = CreateAccount("Daily", Currency.INR); var template = CreateRecoveryTemplate(account, "Original") with
        { TransactionType = categoryRefresh ? TransactionType.Expense : TransactionType.Income };
        var capture = new RecordingCaptureService(new([], [template])); var view = CreateViewModel(new(), capture, new(), [account]);
        await view.OnNavigatedToAsync(); var item = Assert.Single(view.Templates); var armed = true;
        Task? departure = null, nextVisit = null; Exception? assertion = null; var errors = new List<Exception>();
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<Kanakkupilla.UI.Recovery.TransactionFormRawInput>? current = null;
        void EnterNewVisit()
        {
            armed = false; departure = view.OnNavigatedFromAsync(); nextVisit = view.OnNavigatedToAsync();
            Assert.True(departure.IsCompletedSuccessfully); Assert.True(nextVisit.IsCompletedSuccessfully);
            view.AmountText = "new amount"; view.Category = "new category"; view.Note = "new visit";
            current = view.CaptureRawRecoverySnapshot();
        }
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (armed && !categoryRefresh && args.PropertyName == nameof(AddEditTransactionViewModel.TransactionType)) EnterNewVisit();
        };
        System.Collections.Specialized.NotifyCollectionChangedEventHandler collection = (_, args) =>
        {
            if (armed && categoryRefresh && args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) EnterNewVisit();
        };
        view.PropertyChanged += handler; view.CategoryChoices.CollectionChanged += collection;
        try
        {
            item.ApplyCommand.Execute(null);
            Assert.False(armed); Assert.Same(current, view.CurrentRawRecovery);
            Assert.Equal("new amount", view.AmountText); Assert.Equal("new category", view.Category); Assert.Equal("new visit", view.Note);
            Assert.Empty(capture.DeletedTemplateIds); Assert.Equal(0, capture.SavedTemplateCalls);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= handler; view.CategoryChoices.CollectionChanged -= collection;
            await JoinRecoveryTasksAsync([departure, nextVisit], assertion, null, errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    [Fact]
    public async Task RecoveryTemplateReload_ClearObserverCannotRecreateOldRowsUnderANewerVisit()
    {
        var account = CreateAccount("Daily", Currency.INR); var template = CreateRecoveryTemplate(account, "Original");
        var capture = new RecordingCaptureService(new([], [template])); var view = CreateViewModel(new(), capture, new(), [account]);
        await view.OnNavigatedToAsync(); var armed = true;
        Task? originalEntry = null, departure = null, nextVisit = null;
        TransactionCaptureTemplateItemViewModel? newItem = null;
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<Kanakkupilla.UI.Recovery.TransactionFormRawInput>? current = null;
        Exception? assertion = null; var errors = new List<Exception>();
        System.Collections.Specialized.NotifyCollectionChangedEventHandler collection = (_, args) =>
        {
            if (!armed || args.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Reset) return;
            armed = false; departure = view.OnNavigatedFromAsync(); nextVisit = view.OnNavigatedToAsync();
            Assert.True(departure.IsCompletedSuccessfully); Assert.True(nextVisit.IsCompletedSuccessfully);
            newItem = Assert.Single(view.Templates); view.AmountText = "new visit amount"; current = view.CaptureRawRecoverySnapshot();
        };
        view.Templates.CollectionChanged += collection;
        try
        {
            originalEntry = view.OnNavigatedToAsync(); await originalEntry;
            Assert.False(armed); Assert.NotNull(newItem); Assert.Same(newItem, Assert.Single(view.Templates));
            Assert.Same(current, view.CurrentRawRecovery); Assert.Equal("new visit amount", view.AmountText);
            Assert.Empty(capture.DeletedTemplateIds); Assert.Equal(0, capture.SavedTemplateCalls);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.Templates.CollectionChanged -= collection;
            await JoinRecoveryTasksAsync([originalEntry, departure, nextVisit], assertion, null, errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RecoveryTemplateApply_SynchronousTypeHooksKeepTheirOriginalOwnerAcrossReentry(int boundary)
    {
        var account = CreateAccount("Daily", Currency.INR);
        var template = CreateRecoveryTemplate(account, "Original") with { TransactionType = TransactionType.Transfer };
        var capture = new RecordingCaptureService(new([], [template])); var transactions = new RecordingTransactionService();
        var view = CreateViewModel(transactions, capture, new(), [account]); await view.OnNavigatedToAsync();
        var oldItem = Assert.Single(view.Templates); var armed = true;
        Task? departure = null, nextVisit = null;
        Innvt.Framework.Abstractions.Recovery.FormRecoverySnapshot<Kanakkupilla.UI.Recovery.TransactionFormRawInput>? current = null;
        TransactionCategoryChoice[]? newChoices = null; TransactionSplitEditor[]? newSplits = null;
        Exception? assertion = null; var errors = new List<Exception>();
        void EnterNewVisit()
        {
            armed = false; departure = view.OnNavigatedFromAsync(); nextVisit = view.OnNavigatedToAsync();
            Assert.True(departure.IsCompletedSuccessfully); Assert.True(nextVisit.IsCompletedSuccessfully);
            view.TransactionType = TransactionType.Expense; view.AmountText = "500"; view.IsSplit = true;
            view.Category = "new category"; view.Note = "new visit"; view.TemplateName = "new name";
            newChoices = view.CategoryChoices.ToArray(); newSplits = view.SplitAllocations.ToArray();
            current = view.CaptureRawRecoverySnapshot();
        }
        System.ComponentModel.PropertyChangedEventHandler property = (_, args) =>
        {
            if (armed && boundary == 0 && args.PropertyName == nameof(AddEditTransactionViewModel.IsExpense)) EnterNewVisit();
        };
        System.Collections.Specialized.NotifyCollectionChangedEventHandler collection = (_, args) =>
        {
            if (!armed || boundary == 0) return;
            var action = boundary == 1 ? System.Collections.Specialized.NotifyCollectionChangedAction.Reset : System.Collections.Specialized.NotifyCollectionChangedAction.Add;
            if (args.Action == action) EnterNewVisit();
        };
        view.PropertyChanged += property; view.CategoryChoices.CollectionChanged += collection;
        try
        {
            oldItem.ApplyCommand.Execute(null);
            Assert.False(armed); Assert.NotNull(current); Assert.Same(current, view.CurrentRawRecovery);
            Assert.Equal(TransactionType.Expense, view.TransactionType); Assert.True(view.IsSplit);
            Assert.Equal("500", view.AmountText); Assert.Equal("new category", view.Category);
            Assert.Equal("new visit", view.Note); Assert.Equal("new name", view.TemplateName);
            Assert.NotNull(newChoices); Assert.NotNull(newSplits); Assert.Equal(2, newSplits.Length);
            Assert.Equal(newChoices.Length, view.CategoryChoices.Count); Assert.Equal(newSplits.Length, view.SplitAllocations.Count);
            for (var i = 0; i < newChoices.Length; i++) Assert.Same(newChoices[i], view.CategoryChoices[i]);
            for (var i = 0; i < newSplits.Length; i++) Assert.Same(newSplits[i], view.SplitAllocations[i]);
            Assert.Empty(capture.DeletedTemplateIds); Assert.Equal(0, capture.SavedTemplateCalls);
            Assert.Equal(0, transactions.AddCalls); Assert.Equal(0, transactions.CorrectCalls);
        }
        catch (Exception error) { assertion = error; }
        finally
        {
            view.PropertyChanged -= property; view.CategoryChoices.CollectionChanged -= collection;
            await JoinRecoveryTasksAsync([departure, nextVisit], assertion, null, errors);
        }
        ThrowRecoveryTestFailures(assertion, errors);
    }

    private static TransactionCaptureTemplateDto CreateRecoveryTemplate(AccountSummaryDto account, string name)
        => new(Guid.NewGuid(), name, 275m, TransactionType.Expense, account.Id, account.Name, account.Currency,
            "food", "Food", null, null, true, null);

    private static async Task JoinRecoveryTasksAsync(IEnumerable<Task?> tasks, Exception? assertion,
        Exception? expectedFailure, List<Exception> failures)
    {
        var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
        foreach (var task in tasks)
        {
            if (task is null || !joined.Add(task)) continue;
            var outcome = await Record.ExceptionAsync(() => task); // Actual settlement, no timeout wrapper.
            if (outcome is not null && (assertion is not null || !ReferenceEquals(outcome, expectedFailure)) &&
                !failures.Any(prior => ReferenceEquals(prior, outcome))) failures.Add(outcome);
        }
    }

    private static void ThrowRecoveryTestFailures(Exception? assertion, List<Exception> cleanup)
    {
        var failures = new List<Exception>();
        if (assertion is not null) failures.Add(assertion);
        foreach (var failure in cleanup)
            if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
    }

    private static void Enter(AddEditTransactionViewModel viewModel, params string[] tokens)
    {
        foreach (var token in tokens)
            viewModel.CalculatorInputCommand.Execute(token);
    }

    private AddEditTransactionViewModel CreateViewModel(
        RecordingTransactionService transactions,
        RecordingCaptureService capture,
        RecordingNavigationService navigation,
        IReadOnlyList<AccountSummaryDto> accounts)
        => new(
            navigation,
            transactions,
            capture,
            new StubAccountService(accounts),
            new FixedTimeProvider(),
            _work);

    private static AccountSummaryDto CreateAccount(string name, Currency currency)
        => new(
            Guid.NewGuid(),
            name,
            AccountType.Savings,
            currency,
            1_000m,
            null,
            false,
            0);

    private sealed class RecordingCaptureService : ITransactionCaptureService
    {
        private readonly TransactionCaptureStateDto _state;

        public RecordingCaptureService(TransactionCaptureStateDto? state = null)
            => _state = state ?? new TransactionCaptureStateDto([], []);

        public int SavedTemplateCalls { get; private set; }
        public Exception? RememberFailure { get; init; }
        public TaskCompletionSource? RememberCompletion { get; init; }
        public Action<CancellationToken>? OnRemember { get; init; }
        public Action? OnTemplateStart { get; init; }
        public Action? OnDeleteStart { get; init; }
        public TaskCompletionSource<TransactionCaptureTemplateDto>? TemplateCompletion { get; init; }
        public TaskCompletionSource? DeleteCompletion { get; init; }
        public List<Guid> DeletedTemplateIds { get; } = new();
        public (string Name, decimal Amount)? RequestedTemplate { get; private set; }
        public (TransactionType Type, Guid AccountId, string Category, Guid? TransferToAccountId)?
            RememberedDefault
        { get; private set; }

        public Task<TransactionCaptureStateDto> GetStateAsync(CancellationToken ct = default)
            => Task.FromResult(_state);

        public Task RememberDefaultAsync(
            TransactionType transactionType,
            Guid accountId,
            string category,
            Guid? transferToAccountId = null,
            CancellationToken ct = default)
        {
            if (RememberFailure is not null)
                return Task.FromException(RememberFailure);
            RememberedDefault = (transactionType, accountId, category, transferToAccountId);
            OnRemember?.Invoke(ct);
            return RememberCompletion?.Task ?? Task.CompletedTask;
        }

        public Task<TransactionCaptureTemplateDto> SaveTemplateAsync(
            string name,
            decimal amount,
            TransactionType transactionType,
            Guid accountId,
            string category,
            Guid? transferToAccountId = null,
            CancellationToken ct = default)
        {
            SavedTemplateCalls++;
            RequestedTemplate = (name, amount);
            OnTemplateStart?.Invoke();
            return TemplateCompletion?.Task ?? Task.FromResult(new TransactionCaptureTemplateDto(
                Guid.NewGuid(),
                name,
                amount,
                transactionType,
                accountId,
                "Daily",
                Currency.INR,
                category,
                "Food & Dining",
                transferToAccountId,
                null,
                true,
                null));
        }

        public Task DeleteTemplateAsync(Guid templateId, CancellationToken ct = default)
        {
            DeletedTemplateIds.Add(templateId);
            OnDeleteStart?.Invoke();
            return DeleteCompletion?.Task ?? Task.CompletedTask;
        }
    }

    private sealed class RecordingTransactionService : ITransactionService
    {
        public int AddCalls { get; private set; }
        public Action? OnAddStart { get; init; }
        public int CorrectCalls { get; private set; }
        public Exception? AddInvocationFailure { get; init; }
        public Exception? CorrectInvocationFailure { get; init; }
        public TransactionDto? EditedTransaction { get; init; }
        public TaskCompletionSource? CorrectCompletion { get; init; }
        public decimal ReceivedAmount { get; private set; }
        public string? ReceivedNote { get; private set; }
        public string? ReceivedReason { get; private set; }
        public Guid? CorrectedId { get; private set; }
        public IReadOnlyList<TransactionSplitInput>? ReceivedSplits { get; private set; }
        public TaskCompletionSource<Guid>? AddCompletion { get; init; }
        public IEnumerable<string>? ReceivedTags { get; private set; }

        public Task<TransactionDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(EditedTransaction);

        public Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(
            DateOnly from,
            DateOnly to,
            Guid? accountId = null,
            TransactionType? type = null,
            string? category = null,
            string? searchText = null,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<TransactionDto>>([]);

        public Task<Guid> AddAsync(
            Guid accountId,
            decimal amount,
            TransactionType type,
            string category,
            DateOnly date,
            string? note = null,
            Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default)
        {
            AddCalls++;
            OnAddStart?.Invoke(); // Optional fixture observation of this actual producer entry.
            ReceivedAmount = amount;
            ReceivedNote = note;
            ReceivedSplits = splits;
            ReceivedTags = tagNames;
            if (AddInvocationFailure is not null) throw AddInvocationFailure;
            return AddCompletion?.Task ?? Task.FromResult(Guid.NewGuid());
        }

        public Task CorrectAsync(
            Guid id,
            Guid accountId,
            decimal amount,
            TransactionType type,
            string category,
            DateOnly date,
            string correctionReason,
            string? note = null,
            Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default)
        {
            CorrectCalls++;
            CorrectedId = id;
            ReceivedAmount = amount;
            ReceivedNote = note;
            ReceivedReason = correctionReason;
            ReceivedTags = tagNames;
            ReceivedSplits = splits;
            if (CorrectInvocationFailure is not null) throw CorrectInvocationFailure;
            return CorrectCompletion?.Task ?? Task.CompletedTask;
        }

        public Task VoidAsync(Guid id, string reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(
            DateOnly from,
            DateOnly to,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<CategorySummaryDto>>([]);
    }

    private sealed class StubAccountService(IReadOnlyList<AccountSummaryDto> accounts)
        : IAccountService
    {
        public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult(accounts);

        public Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(accounts.FirstOrDefault(account => account.Id == id));

        public Task<Guid> AddAsync(
            string name,
            AccountType accountType,
            decimal initialBalance,
            Currency currency = Currency.INR,
            string? iconKey = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task UpdateAsync(
            Guid id,
            string name,
            AccountType accountType,
            string? iconKey = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task ArchiveAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
            => Task.FromResult(0m);
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public bool NavigatedToDashboard { get; private set; }

        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase { }
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase { }
        public void NavigateTo(ViewModelBase viewModel) { }
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
            => NavigatedToDashboard = typeof(TViewModel) == typeof(DashboardViewModel);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
            => new(2026, 8, 2, 12, 0, 0, TimeSpan.Zero);
    }
}
