using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class StatementImportViewModelTests
{
    private static readonly Guid AccountId = Guid.NewGuid();

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task UnexpectedStorageFailure_IsContainedAndCannotPublishAfterDeparture(bool committing, bool departing)
    {
        var previewFailure = new TaskCompletionSource<StatementImportPreviewDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var commitFailure = new TaskCompletionSource<StatementImportResultDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var imports = new RecordingStatementImportService
        {
            PreviewCompletion = committing ? null : previewFailure,
            CommitCompletion = committing ? commitFailure : null,
        };
        var viewModel = CreateViewModel(imports, new MemoryFileService());
        await viewModel.OnNavigatedToAsync();
        if (committing) await viewModel.PreviewFileCommand.ExecuteAsync(null);
        var pending = committing
            ? viewModel.ConfirmImportCommand.ExecuteAsync(null)
            : viewModel.PreviewFileCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsBusy);
        if (departing) await viewModel.OnNavigatedFromAsync();
        var failure = new System.Data.DataException("Local statement storage is unavailable.");
        if (committing) commitFailure.SetException(failure);
        else previewFailure.SetException(failure);
        await pending;

        Assert.False(viewModel.IsBusy);
        Assert.False(viewModel.CanConfirm);
        Assert.False(viewModel.HasPreview);
        await viewModel.ConfirmImportCommand.ExecuteAsync(null);
        Assert.Equal(committing ? 1 : 0, imports.CommitCalls);
        if (departing)
        {
            Assert.Empty(viewModel.StatusText);
            Assert.Empty(viewModel.AccountChoices);
            Assert.Empty(viewModel.PreviewRows);
            Assert.False(viewModel.HasPreview);
        }
        else
        {
            Assert.Contains("Local statement storage is unavailable.", viewModel.StatusText);
            if (committing) Assert.Contains("Preview the file again", viewModel.StatusText);
            Assert.DoesNotContain("Statement reconciled", viewModel.StatusText);
        }
    }

    [Fact]
    public async Task ChangingPreviewInputs_InvalidatesTheSensitiveServiceToken()
    {
        var invalidated = new List<Guid?>();
        var lifetime = RecordingServiceProxy.Create<IStatementImportPreviewLifetime>((method, args) =>
        {
            Assert.Equal(nameof(IStatementImportPreviewLifetime.Invalidate), method.Name);
            invalidated.Add((Guid?)args![0]);
            return null;
        });
        var imports = new RecordingStatementImportService();
        var viewModel = CreateViewModel(imports, new MemoryFileService(), lifetime);
        await viewModel.OnNavigatedToAsync();
        await viewModel.PreviewFileCommand.ExecuteAsync(null);

        viewModel.SelectedAccount = new AccountChoice(Guid.NewGuid(), "Other", 0m, Currency.INR);

        Assert.Equal(imports.Preview.PreviewId, invalidated[^1]);
        Assert.False(viewModel.HasPreview);
        Assert.False(viewModel.CanConfirm);
    }

    [Fact]
    public async Task AccountChangedAfterDuplicatePreview_ClearsAccountStatusAndCannotCommit()
    {
        var invalidated = new List<Guid?>();
        var lifetime = RecordingServiceProxy.Create<IStatementImportPreviewLifetime>((method, args) =>
        {
            Assert.Equal(nameof(IStatementImportPreviewLifetime.Invalidate), method.Name);
            invalidated.Add((Guid?)args![0]);
            return null;
        });
        var imports = new RecordingStatementImportService();
        const string blocker = "This exact file was already imported for the selected account.";
        imports.Preview = imports.Preview with
        {
            Rows = imports.Preview.Rows.Select(row => row with
            {
                Resolution = StatementImportPreviewResolution.SkipDuplicate,
                ResolutionMessage = "Already reconciled from an earlier statement.",
            }).ToArray(),
            Errors = [blocker],
            IsPreviouslyImported = true,
        };
        var viewModel = CreateViewModel(imports, new MemoryFileService(), lifetime);
        await viewModel.OnNavigatedToAsync();
        await viewModel.PreviewFileCommand.ExecuteAsync(null);
        Assert.Equal(AccountId, imports.LastOfxAccountId);
        Assert.True(viewModel.HasPreview);
        Assert.Equal(2, viewModel.PreviewRows.Count);
        Assert.Equal(blocker, viewModel.StatusText);
        Assert.False(viewModel.CanConfirm);

        viewModel.SelectedAccount = new AccountChoice(Guid.NewGuid(), "Other", 750m, Currency.INR);
        await viewModel.ConfirmImportCommand.ExecuteAsync(null);

        Assert.Equal(imports.Preview.PreviewId, invalidated[^1]);
        Assert.Empty(viewModel.StatusText);
        Assert.Empty(viewModel.PreviewRows);
        Assert.Empty(viewModel.ResolutionSummary);
        Assert.False(viewModel.HasPreview);
        Assert.False(viewModel.CanConfirm);
        Assert.Equal(0, imports.CommitCalls);
        Assert.Null(imports.CommittedPreviewId);
    }

    [Fact]
    public async Task CommitCompletionAfterDeparture_DoesNotPublishIntoClearedPreview()
    {
        var imports = new RecordingStatementImportService
        {
            CommitCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var viewModel = CreateViewModel(imports, new MemoryFileService());
        await viewModel.OnNavigatedToAsync();
        await viewModel.PreviewFileCommand.ExecuteAsync(null);
        var commit = viewModel.ConfirmImportCommand.ExecuteAsync(null);
        await viewModel.OnNavigatedFromAsync();
        var clearedStatus = viewModel.StatusText;
        imports.CommitCompletion.TrySetResult(new StatementImportResultDto(Guid.NewGuid(), 2, 0, 0,
            60m, Currency.INR, DateTime.UtcNow));
        await commit.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Empty(viewModel.PreviewRows);
        Assert.False(viewModel.HasPreview);
        Assert.Equal(clearedStatus, viewModel.StatusText);
    }

    [Fact]
    public async Task FormatAndAccountChangedDuringPicker_DiscardObsoleteSelectionAndDisposeFile()
    {
        var imports = new RecordingStatementImportService();
        var files = new MemoryFileService { DelayOpen = true };
        var viewModel = CreateViewModel(imports, files);
        await viewModel.OnNavigatedToAsync();
        var preview = viewModel.PreviewFileCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsBusy);

        viewModel.SelectedFormat = viewModel.FormatChoices.Single(choice => choice.Format == StatementImportFileFormat.KanakkupillaCsv);
        viewModel.SelectedAccount = new AccountChoice(Guid.NewGuid(), "Other", 0m, Currency.INR);
        var file = new MemoryUserFile("old-account.ofx");
        files.ReleaseOpen.TrySetResult(file);
        await preview.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Null(imports.LastRequest);
        Assert.Null(imports.LastOfxAccountId);
        Assert.False(viewModel.HasPreview);
        Assert.Equal(1, file.DisposeCount);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task AccountChangedDuringParsing_DoesNotPublishOrConfirmTheOldPreview()
    {
        var imports = new RecordingStatementImportService
        {
            PreviewCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var viewModel = CreateViewModel(imports, new MemoryFileService());
        await viewModel.OnNavigatedToAsync();
        var pending = viewModel.PreviewFileCommand.ExecuteAsync(null);
        Assert.Equal(AccountId, imports.LastOfxAccountId);
        viewModel.SelectedAccount = new AccountChoice(Guid.NewGuid(), "Other", 0m, Currency.INR);

        imports.PreviewCompletion.TrySetResult(imports.Preview);
        await pending.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(viewModel.HasPreview);
        Assert.False(viewModel.CanConfirm);
        Assert.Empty(viewModel.PreviewRows);
    }

    [Fact]
    public async Task NavigationDeparture_CancelsPendingPreviewAndKeepsEvidenceCleared()
    {
        var imports = new RecordingStatementImportService();
        var files = new MemoryFileService { DelayOpen = true };
        var viewModel = CreateViewModel(imports, files);
        await viewModel.OnNavigatedToAsync();
        var pending = viewModel.PreviewFileCommand.ExecuteAsync(null);
        await viewModel.OnNavigatedFromAsync();
        await pending.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(viewModel.IsBusy);
        Assert.False(viewModel.HasPreview);
        Assert.Null(imports.LastOfxAccountId);
        Assert.Empty(viewModel.AccountChoices);
        Assert.Null(viewModel.SelectedAccount);
        Assert.Equal("No file selected", viewModel.SelectedFileName);
        Assert.Empty(viewModel.PeriodStartText);
        Assert.Empty(viewModel.PeriodEndText);
        Assert.Empty(viewModel.OpeningBalanceText);
        Assert.Empty(viewModel.ClosingBalanceText);
    }

    [Fact]
    public async Task NativePickerIgnoringCancellation_ReturningAfterDepartureIsDisposedWithoutRestoringDraft()
    {
        var imports = new RecordingStatementImportService();
        var files = new MemoryFileService { DelayOpen = true, IgnoreCancellation = true };
        var viewModel = CreateViewModel(imports, files);
        await viewModel.OnNavigatedToAsync();
        viewModel.OpeningBalanceText = "1234.00";
        var preview = viewModel.PreviewFileCommand.ExecuteAsync(null);
        await viewModel.OnNavigatedFromAsync();
        var file = new MemoryUserFile("private-bank.qfx");
        files.ReleaseOpen.SetResult(file);
        await preview;

        Assert.Equal(1, file.DisposeCount);
        Assert.Null(imports.LastOfxAccountId);
        Assert.Empty(viewModel.AccountChoices);
        Assert.Empty(viewModel.OpeningBalanceText);
        Assert.False(viewModel.IsBusy);
        Assert.False(viewModel.HasPreview);
        Assert.Equal("No file selected", viewModel.SelectedFileName);
    }

    [Fact]
    public async Task OldCommitFinally_DoesNotClearTheReturningVisitsBusyPreview()
    {
        var imports = new RecordingStatementImportService
        {
            CommitCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var files = new MemoryFileService();
        var viewModel = CreateViewModel(imports, files);
        await viewModel.OnNavigatedToAsync();
        await viewModel.PreviewFileCommand.ExecuteAsync(null);
        var commit = viewModel.ConfirmImportCommand.ExecuteAsync(null);
        await viewModel.OnNavigatedFromAsync();
        await viewModel.OnNavigatedToAsync();
        files.DelayOpen = true;
        var preview = viewModel.PreviewFileCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsBusy);

        imports.CommitCompletion.SetResult(new StatementImportResultDto(Guid.NewGuid(), 2, 0, 0,
            60m, Currency.INR, DateTime.UtcNow));
        await commit;
        Assert.True(viewModel.IsBusy);
        Assert.DoesNotContain("imported", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);

        files.ReleaseOpen.SetResult(null);
        await preview;
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task PreviewAndConfirm_ExposeExactReconciliationAndCommitThePreviewToken()
    {
        var importService = new RecordingStatementImportService();
        var fileService = new MemoryFileService();
        var viewModel = CreateViewModel(importService, fileService);
        await viewModel.OnNavigatedToAsync();
        viewModel.SelectedFormat = viewModel.FormatChoices.Single(choice =>
            choice.Format == StatementImportFileFormat.KanakkupillaCsv);
        viewModel.PeriodStartText = "2026-07-01";
        viewModel.PeriodEndText = "2026-07-31";
        viewModel.OpeningBalanceText = "0.00";
        viewModel.ClosingBalanceText = "60.00";

        await viewModel.PreviewFileCommand.ExecuteAsync(null);

        Assert.True(viewModel.HasPreview);
        Assert.True(viewModel.CanConfirm);
        Assert.Equal("statement.csv", viewModel.SelectedFileName);
        Assert.Equal(AccountId, importService.LastRequest?.AccountId);
        Assert.Equal(2, viewModel.PreviewRows.Count);
        Assert.Contains("2 new", viewModel.ResolutionSummary, StringComparison.Ordinal);

        await viewModel.ConfirmImportCommand.ExecuteAsync(null);

        Assert.Equal(importService.Preview.PreviewId, importService.CommittedPreviewId);
        Assert.False(viewModel.CanConfirm);
        Assert.Contains("2 imported", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidBoundaries_DoNotOpenTheNativePickerOrCreateAPreview()
    {
        var importService = new RecordingStatementImportService();
        var fileService = new MemoryFileService();
        var viewModel = CreateViewModel(importService, fileService);
        await viewModel.OnNavigatedToAsync();
        viewModel.SelectedFormat = viewModel.FormatChoices.Single(choice =>
            choice.Format == StatementImportFileFormat.KanakkupillaCsv);
        viewModel.PeriodStartText = "31/07/2026";

        await viewModel.PreviewFileCommand.ExecuteAsync(null);

        Assert.Null(fileService.LastOpenRequest);
        Assert.Null(importService.LastRequest);
        Assert.False(viewModel.HasPreview);
        Assert.Contains("YYYY-MM-DD", viewModel.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CanceledPicker_PerformsNoImportMutation()
    {
        var importService = new RecordingStatementImportService();
        var fileService = new MemoryFileService { CancelOpen = true };
        var viewModel = CreateViewModel(importService, fileService);
        await viewModel.OnNavigatedToAsync();

        await viewModel.PreviewFileCommand.ExecuteAsync(null);

        Assert.NotNull(fileService.LastOpenRequest);
        Assert.Null(importService.LastRequest);
        Assert.Null(importService.CommittedPreviewId);
        Assert.Contains("canceled", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OfxPreview_UsesFileDefinedBoundariesMaskedSourceAndVisibleFallbackPolicy()
    {
        var importService = new RecordingStatementImportService();
        var fileService = new MemoryFileService { FileName = "bank.qfx" };
        var viewModel = CreateViewModel(importService, fileService);
        await viewModel.OnNavigatedToAsync();
        importService.Preview = importService.Preview with
        {
            SourceFormat = StatementImportSourceFormat.OfxXml,
            SourceAccountDisplay = "Bank account ending 5678",
            UsesFallbackCategories = true,
        };

        await viewModel.PreviewFileCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsCsvFormat);
        Assert.Equal(AccountId, importService.LastOfxAccountId);
        Assert.Null(importService.LastRequest);
        Assert.Equal("ofx", fileService.LastOpenRequest?.Extension);
        Assert.Contains("qfx", fileService.LastOpenRequest?.AdditionalExtensions ?? []);
        Assert.Equal("2026-07-01", viewModel.PeriodStartText);
        Assert.Equal("2026-07-31", viewModel.PeriodEndText);
        Assert.Equal("0.00", viewModel.OpeningBalanceText);
        Assert.Equal("60.00", viewModel.ClosingBalanceText);
        Assert.Contains("OFX 2.x XML", viewModel.SourceDetailText, StringComparison.Ordinal);
        Assert.Contains("ending 5678", viewModel.SourceDetailText, StringComparison.Ordinal);
        Assert.True(viewModel.HasFallbackCategories);
        Assert.Contains("Other Income", viewModel.CategoryDisclosureText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("IsBusy", "throw")]
    [InlineData("CanConfirm", "throw")]
    [InlineData("IsBusy", "leave")]
    [InlineData("CanConfirm", "leave")]
    [InlineData("IsBusy", "reenter")]
    [InlineData("CanConfirm", "reenter")]
    [InlineData("IsBusy", "invalidate")]
    [InlineData("CanConfirm", "invalidate")]
    [InlineData("IsBusy", "new-picker")]
    [InlineData("CanConfirm", "new-picker")]
    [InlineData("IsBusy", "valid")]
    [InlineData("CanConfirm", "valid")]
    [InlineData("IsBusy", "ready-reenter")]
    [InlineData("CanConfirm", "ready-reenter")]
    public async Task ConfirmationCallback_UsesCapturedPreviewOperationAndContainsPublicationFailure(string publisher, string callback)
    {
        var completion = new TaskCompletionSource<StatementImportResultDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var imports = new RecordingStatementImportService { CommitCompletion = completion };
        var files = new CallbackPickerService();
        var viewModel = CreateCallbackImportViewModel(imports, files);
        var tasks = new List<Task>();
        Exception? observation = null;
        var failures = new List<Exception>();
        var armed = false;
        Task? newPreview = null;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != publisher ||
                (publisher == nameof(viewModel.IsBusy) ? !viewModel.IsBusy : viewModel.CanConfirm)) return;
            armed = false;
            if (callback == "throw") throw new InvalidOperationException("import publication failed");
            if (callback is "leave" or "reenter" or "ready-reenter")
            {
                tasks.Add(viewModel.OnNavigatedFromAsync());
                if (callback is "reenter" or "ready-reenter") tasks.Add(viewModel.OnNavigatedToAsync());
            }
            else if (callback == "invalidate") viewModel.PeriodEndText = "2026-08-01";
            if (callback == "ready-reenter")
            {
                imports.Preview = imports.Preview with { PreviewId = Guid.NewGuid() };
                newPreview = viewModel.PreviewFileCommand.ExecuteAsync(null);
                tasks.Add(newPreview);
            }
            if (callback is "reenter" or "new-picker")
            {
                viewModel.IsBusy = false;
                files.HoldNextOpen = true;
                newPreview = viewModel.PreviewFileCommand.ExecuteAsync(null);
                tasks.Add(newPreview);
            }
        };
        try
        {
            var entry = viewModel.OnNavigatedToAsync();
            tasks.Add(entry);
            await entry.WaitAsync(TimeSpan.FromSeconds(2));
            var preview = viewModel.PreviewFileCommand.ExecuteAsync(null);
            tasks.Add(preview);
            await preview.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(viewModel.CanConfirm);
            var capturedPreview = imports.Preview.PreviewId;
            armed = true;
            viewModel.PropertyChanged += handler;
            var command = viewModel.ConfirmImportCommand.ExecuteAsync(null);
            tasks.Add(command);
            if (callback == "valid")
            {
                Assert.Equal(1, imports.CommitCalls);
                Assert.Equal(capturedPreview, imports.CommittedPreviewId);
                Assert.True(viewModel.IsBusy);
                Assert.False(viewModel.CanConfirm);
                Assert.False(command.IsCompleted);
                Assert.False(completion.Task.IsCompleted);
                completion.TrySetResult(CreateCallbackImportResult());
                await command.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.False(viewModel.IsBusy);
                Assert.Contains("2 imported", viewModel.StatusText, StringComparison.Ordinal);
            }
            else
            {
                await command.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.Equal(0, imports.CommitCalls);
                Assert.Null(imports.CommittedPreviewId);
                if (callback == "throw")
                {
                    Assert.False(viewModel.IsBusy);
                    Assert.False(viewModel.HasPreview);
                    Assert.Contains("Import could not be confirmed: import publication failed", viewModel.StatusText, StringComparison.Ordinal);
                }
                if (callback == "ready-reenter")
                {
                    await Assert.IsAssignableFrom<Task>(newPreview).WaitAsync(TimeSpan.FromSeconds(2));
                    Assert.True(newPreview!.IsCompletedSuccessfully);
                    Assert.True(viewModel.HasPreview);
                    Assert.True(viewModel.CanConfirm);
                    Assert.False(viewModel.IsBusy);
                    Assert.NotEqual(capturedPreview, imports.Preview.PreviewId);
                    Assert.Equal(2, files.OpenedFiles.Count);
                    Assert.Contains("Preview reconciles exactly", viewModel.StatusText, StringComparison.Ordinal);
                }
                else if (newPreview is not null)
                {
                    Assert.Same(files.HeldOpenTask, files.ReturnedTasks[^1]);
                    Assert.False(newPreview.IsCompleted);
                    Assert.True(viewModel.IsBusy);
                    Assert.Equal(2, files.ReturnedTasks.Count);
                    files.ReleaseOpen();
                    await newPreview.WaitAsync(TimeSpan.FromSeconds(2));
                    Assert.False(viewModel.IsBusy);
                    Assert.Contains("selection canceled", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
                }
                else Assert.False(viewModel.IsBusy);
                if (callback != "ready-reenter") Assert.False(viewModel.CanConfirm);
            }
            Assert.Equal(1, files.OpenedFiles[0].DisposeCount);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            viewModel.PropertyChanged -= handler;
            completion.TrySetResult(CreateCallbackImportResult());
            files.ReleaseOpen();
            if (imports.CommitCalls > 0) tasks.Add(completion.Task);
            tasks.AddRange(files.ReturnedTasks);
            Exception? departureFailure = null;
            try { tasks.Add(viewModel.OnNavigatedFromAsync()); }
            catch (Exception failure) { departureFailure = failure; }
            await SettleImportCallbackTasksAsync(tasks, observation, null, failures);
            if (departureFailure is not null) AddImportCallbackFailure(failures, departureFailure, observation);
        }
        ThrowImportCallbackFailures(observation, failures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnteredConfirmation_SettlesOriginalResultWithoutClearingNewPicker(bool childFails)
    {
        var completion = new TaskCompletionSource<StatementImportResultDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var imports = new RecordingStatementImportService { CommitCompletion = completion };
        var files = new CallbackPickerService();
        var viewModel = CreateCallbackImportViewModel(imports, files);
        var tasks = new List<Task>();
        var childFailure = childFails ? new System.Data.DataException("old entered import failed") : null;
        Exception? observation = null;
        var failures = new List<Exception>();
        try
        {
            var entry = viewModel.OnNavigatedToAsync();
            tasks.Add(entry);
            await entry.WaitAsync(TimeSpan.FromSeconds(2));
            var preview = viewModel.PreviewFileCommand.ExecuteAsync(null);
            tasks.Add(preview);
            await preview.WaitAsync(TimeSpan.FromSeconds(2));
            var previewId = imports.Preview.PreviewId;
            var commit = viewModel.ConfirmImportCommand.ExecuteAsync(null);
            tasks.Add(commit);
            Assert.Equal(previewId, imports.CommittedPreviewId);
            Assert.False(commit.IsCompleted);
            var departure = viewModel.OnNavigatedFromAsync();
            tasks.Add(departure);
            await departure.WaitAsync(TimeSpan.FromSeconds(2));
            var reentry = viewModel.OnNavigatedToAsync();
            tasks.Add(reentry);
            await reentry.WaitAsync(TimeSpan.FromSeconds(2));
            files.HoldNextOpen = true;
            var newPreview = viewModel.PreviewFileCommand.ExecuteAsync(null);
            tasks.Add(newPreview);
            Assert.True(viewModel.IsBusy);
            if (childFailure is null) completion.TrySetResult(CreateCallbackImportResult());
            else completion.TrySetException(childFailure);
            await commit.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(completion.Task.IsCompleted);
            Assert.True(viewModel.IsBusy);
            Assert.False(newPreview.IsCompleted);
            Assert.Same(files.HeldOpenTask, files.ReturnedTasks[^1]);
            Assert.Equal(1, imports.CommitCalls);
            Assert.Equal(previewId, imports.CommittedPreviewId);
            Assert.DoesNotContain("Statement reconciled", viewModel.StatusText, StringComparison.Ordinal);
            Assert.DoesNotContain("old entered import failed", viewModel.StatusText, StringComparison.Ordinal);
            files.ReleaseOpen();
            await newPreview.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(viewModel.IsBusy);
            Assert.False(viewModel.HasPreview);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            if (childFailure is null) completion.TrySetResult(CreateCallbackImportResult());
            else completion.TrySetException(childFailure);
            files.ReleaseOpen();
            if (imports.CommitCalls > 0) tasks.Add(completion.Task);
            tasks.AddRange(files.ReturnedTasks);
            Exception? departureFailure = null;
            try { tasks.Add(viewModel.OnNavigatedFromAsync()); }
            catch (Exception failure) { departureFailure = failure; }
            await SettleImportCallbackTasksAsync(tasks, observation, childFailure, failures);
            if (departureFailure is not null) AddImportCallbackFailure(failures, departureFailure, observation);
        }
        ThrowImportCallbackFailures(observation, failures);
    }

    private static StatementImportViewModel CreateCallbackImportViewModel(
        RecordingStatementImportService imports, CallbackPickerService files)
        => new(new StubNavigationService(), imports, new StubAccountService(), files,
            new FixedTimeProvider(new DateTimeOffset(2026, 7, 20, 12, 0, 0, TimeSpan.Zero)));
    private static StatementImportResultDto CreateCallbackImportResult()
        => new(Guid.NewGuid(), 2, 0, 0, 60m, Currency.INR, new DateTime(2026, 7, 20, 12, 0, 0, DateTimeKind.Utc));
    private static async Task SettleImportCallbackTasksAsync(
        IEnumerable<Task> tasks, Exception? observation, Exception? expectedChildFailure, List<Exception> failures)
    {
        var distinct = new List<Task>();
        foreach (var task in tasks)
            if (!distinct.Any(prior => ReferenceEquals(prior, task))) distinct.Add(task);
        foreach (var task in distinct)
        {
            try { await task; }
            catch (Exception failure)
            {
                if (observation is not null || !ReferenceEquals(failure, expectedChildFailure))
                    AddImportCallbackFailure(failures, failure, observation);
            }
        }
    }
    private static void AddImportCallbackFailure(List<Exception> failures, Exception failure, Exception? observation)
    {
        if (!ReferenceEquals(failure, observation) && !failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
    }
    private static void ThrowImportCallbackFailures(Exception? observation, List<Exception> failures)
    {
        if (observation is not null) failures.Insert(0, observation);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
    }
    private sealed class CallbackPickerService : IUserFileService
    {
        private readonly TaskCompletionSource<IUserFile?> _heldOpen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool HoldNextOpen { get; set; }
        public Task<IUserFile?> HeldOpenTask => _heldOpen.Task;
        public List<Task> ReturnedTasks { get; } = new();
        public List<MemoryUserFile> OpenedFiles { get; } = new();
        public Task<IUserFile?> OpenFileAsync(UserFilePickerRequest request, CancellationToken ct = default)
        {
            Task<IUserFile?> task;
            if (HoldNextOpen)
            {
                HoldNextOpen = false;
                task = _heldOpen.Task;
            }
            else
            {
                var file = new MemoryUserFile("statement.csv");
                OpenedFiles.Add(file);
                task = Task.FromResult<IUserFile?>(file);
            }
            ReturnedTasks.Add(task);
            return task;
        }
        public Task<IUserFile?> SaveFileAsync(UserFilePickerRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();
        public void ReleaseOpen() => _heldOpen.TrySetResult(null);
    }

    private static StatementImportViewModel CreateViewModel(
        RecordingStatementImportService importService,
        MemoryFileService fileService,
        IStatementImportPreviewLifetime? previewLifetime = null)
        => new(
            new StubNavigationService(),
            importService,
            new StubAccountService(),
            fileService,
            new FixedTimeProvider(new DateTimeOffset(2026, 7, 20, 12, 0, 0, TimeSpan.Zero)),
            previewLifetime: previewLifetime);

    private sealed class RecordingStatementImportService : IStatementImportService
    {
        public int CommitCalls { get; private set; }
        public StatementImportRequest? LastRequest { get; private set; }
        public Guid? CommittedPreviewId { get; private set; }
        public Guid? LastOfxAccountId { get; private set; }
        public StatementImportPreviewDto Preview { get; set; } = CreatePreview();
        public TaskCompletionSource<StatementImportPreviewDto>? PreviewCompletion { get; init; }
        public TaskCompletionSource<StatementImportResultDto>? CommitCompletion { get; init; }

        public Task<StatementImportPreviewDto> PreviewAsync(
            Stream source,
            string sourceFileName,
            StatementImportRequest request,
            CancellationToken ct = default)
        {
            LastRequest = request;
            return PreviewCompletion?.Task ?? Task.FromResult(Preview);
        }

        public Task<StatementImportPreviewDto> PreviewOfxAsync(
            Stream source,
            string sourceFileName,
            Guid accountId,
            CancellationToken ct = default)
        {
            LastOfxAccountId = accountId;
            return PreviewCompletion?.Task ?? Task.FromResult(Preview);
        }

        public Task<StatementImportResultDto> CommitAsync(Guid previewId, CancellationToken ct = default)
        {
            CommitCalls++;
            CommittedPreviewId = previewId;
            return CommitCompletion?.Task ?? Task.FromResult(new StatementImportResultDto(
                Guid.NewGuid(),
                2,
                0,
                0,
                60m,
                Currency.INR,
                new DateTime(2026, 7, 20, 12, 0, 0, DateTimeKind.Utc)));
        }

        private static StatementImportPreviewDto CreatePreview()
            => new(
                Guid.NewGuid(),
                "statement.csv",
                new string('a', 64),
                "kanakkupilla-statement-csv-v1",
                AccountId,
                "Main",
                Currency.INR,
                new DateOnly(2026, 7, 1),
                new DateOnly(2026, 7, 31),
                0m,
                60m,
                100m,
                40m,
                0m,
                60m,
                [
                    new StatementImportRowPreviewDto(
                        2, "SAL-1", new DateOnly(2026, 7, 1), TransactionType.Income,
                        100m, Currency.INR, "salary", "Salary", [], 100m,
                        StatementImportPreviewResolution.ImportNew, null, "Will import."),
                    new StatementImportRowPreviewDto(
                        3, "SHOP-1", new DateOnly(2026, 7, 2), TransactionType.Expense,
                        40m, Currency.INR, "shopping", "Shop", [], 60m,
                        StatementImportPreviewResolution.ImportNew, null, "Will import."),
                ],
                [],
                false);
    }

    private sealed class StubAccountService : IAccountService
    {
        public Task<IReadOnlyList<AccountSummaryDto>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AccountSummaryDto>>(
            [
                new(AccountId, "Main", AccountType.Savings, Currency.INR, 0m, null, false, 0),
            ]);

        public Task<AccountSummaryDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<AccountSummaryDto?>(null);
        public Task<Guid> AddAsync(string name, AccountType accountType, decimal initialBalance,
            Currency currency = Currency.INR, string? iconKey = null, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task UpdateAsync(Guid id, string name, AccountType accountType, string? iconKey = null,
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task ArchiveAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AccountDeletionResult> DeleteAsync(Guid id, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<decimal> GetTotalBalanceAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class MemoryFileService : IUserFileService
    {
        public bool CancelOpen { get; init; }
        public bool DelayOpen { get; set; }
        public bool IgnoreCancellation { get; init; }
        public TaskCompletionSource<IUserFile?> ReleaseOpen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string FileName { get; init; } = "statement.csv";
        public UserFilePickerRequest? LastOpenRequest { get; private set; }

        public Task<IUserFile?> SaveFileAsync(UserFilePickerRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();

        public async Task<IUserFile?> OpenFileAsync(UserFilePickerRequest request, CancellationToken ct = default)
        {
            LastOpenRequest = request;
            return DelayOpen
                ? await (IgnoreCancellation ? ReleaseOpen.Task : ReleaseOpen.Task.WaitAsync(ct))
                : CancelOpen ? null : new MemoryUserFile(FileName);
        }
    }

    private sealed class MemoryUserFile(string name) : IUserFile
    {
        public int DisposeCount { get; private set; }
        public string Name => name;
        public Task<Stream> OpenReadAsync(CancellationToken ct = default)
            => Task.FromResult<Stream>(new MemoryStream("statement"u8.ToArray()));
        public Task<Stream> OpenWriteAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task DeleteAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void Dispose() => DisposeCount++;
    }

    private sealed class StubNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase { }
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase { }
        public void NavigateTo(ViewModelBase viewModel) { }
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase { }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
