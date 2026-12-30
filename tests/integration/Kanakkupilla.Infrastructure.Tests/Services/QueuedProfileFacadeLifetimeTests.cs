using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;
using Kanakkupilla.Infrastructure.Services.UiFacades;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

/// <summary>Actual facade boundary regressions; execution is deferred to the final coding gate.</summary>
public sealed class QueuedProfileFacadeLifetimeTests
{
    [Theory]
    [InlineData(ProfileOperation.BackupExport)]
    [InlineData(ProfileOperation.BackupImport)]
    [InlineData(ProfileOperation.DeleteLocalData)]
    [InlineData(ProfileOperation.PersonalDataExport)]
    [InlineData(ProfileOperation.FontScale)]
    [InlineData(ProfileOperation.AmountVisibility)]
    [InlineData(ProfileOperation.ResetPreferences)]
    [InlineData(ProfileOperation.NavigationLayout)]
    [InlineData(ProfileOperation.CategorySave)]
    [InlineData(ProfileOperation.CategoryReset)]
    [InlineData(ProfileOperation.CategoryResetAll)]
    [InlineData(ProfileOperation.RememberDefault)]
    [InlineData(ProfileOperation.SaveTemplate)]
    [InlineData(ProfileOperation.UndoLatestReview)]
    [InlineData(ProfileOperation.ReportCsv)]
    [InlineData(ProfileOperation.ReportXlsx)]
    [InlineData(ProfileOperation.ReportPdf)]
    [InlineData(ProfileOperation.ExchangeRate)]
    public async Task QueuedActualFacade_AfterReplacementDoesNotResolveOrTouchNewProfile(ProfileOperation operation)
    {
        await using var fixture = new Fixture();
        await using var held = await fixture.Coordinator.EnterAsync();
        using var source = new MemoryStream([1, 2, 3]);
        using var destination = Destination();
        var originalBytes = destination.ToArray();
        var queued = fixture.CallAsync(operation, source, destination);
        Assert.False(queued.IsCompleted);
        Assert.Equal(0, fixture.State.Resolutions);

        var replacement = Guid.NewGuid();
        fixture.State.CurrentProfile = replacement;
        fixture.Coordinator.InvalidateLifecycle();
        await held.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Equal(0, fixture.State.Resolutions);
        Assert.Empty(fixture.State.Calls);
        Assert.Empty(fixture.State.MutatedProfiles);
        Assert.Equal(0, fixture.State.Disposals);
        Assert.Equal(replacement, fixture.State.CurrentProfile);
        Assert.False(fixture.State.Deleted);
        Assert.False(fixture.State.Imported);
        Assert.Equal(1d, fixture.State.FontScale);
        Assert.False(fixture.State.AmountsHidden);
        Assert.False(fixture.State.PreferencesReset);
        Assert.Null(fixture.State.UndoneReviewId);
        Assert.Null(fixture.State.SavedCategory);
        Assert.Empty(fixture.State.SavedLayout);
        Assert.Equal(originalBytes, destination.ToArray());
        Assert.Equal(0L, source.Position);

        // A fresh caller for the replacement lifecycle is still accepted after rejection.
        await fixture.CallAsync(operation, source, destination).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, fixture.State.Resolutions);
        Assert.Equal(operation, Assert.Single(fixture.State.Calls));
        Assert.Equal(replacement, fixture.State.ResolvedProfile);
        Assert.Equal(1, fixture.State.Disposals);
    }

    [Theory]
    [InlineData(ProfileOperation.BackupExport)]
    [InlineData(ProfileOperation.BackupImport)]
    [InlineData(ProfileOperation.DeleteLocalData)]
    [InlineData(ProfileOperation.PersonalDataExport)]
    [InlineData(ProfileOperation.FontScale)]
    [InlineData(ProfileOperation.AmountVisibility)]
    [InlineData(ProfileOperation.ResetPreferences)]
    [InlineData(ProfileOperation.NavigationLayout)]
    [InlineData(ProfileOperation.CategorySave)]
    [InlineData(ProfileOperation.CategoryReset)]
    [InlineData(ProfileOperation.CategoryResetAll)]
    [InlineData(ProfileOperation.RememberDefault)]
    [InlineData(ProfileOperation.SaveTemplate)]
    [InlineData(ProfileOperation.UndoLatestReview)]
    [InlineData(ProfileOperation.ReportCsv)]
    [InlineData(ProfileOperation.ReportXlsx)]
    [InlineData(ProfileOperation.ReportPdf)]
    [InlineData(ProfileOperation.ExchangeRate)]
    public async Task CurrentQueuedActualFacade_PreservesRequestedInputAndOwnedScope(ProfileOperation operation)
    {
        await using var fixture = new Fixture();
        await using var held = await fixture.Coordinator.EnterAsync();
        using var source = new MemoryStream([1, 2, 3]);
        using var destination = Destination();
        var owner = fixture.State.CurrentProfile;
        var queued = fixture.CallAsync(operation, source, destination);
        Assert.False(queued.IsCompleted);
        Assert.Equal(0, fixture.State.Resolutions);
        await held.DisposeAsync();
        await queued.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, fixture.State.Resolutions);
        Assert.Equal(owner, fixture.State.ResolvedProfile);
        Assert.Equal(operation, Assert.Single(fixture.State.Calls));
        Assert.Equal(1, fixture.State.Disposals);
        if (IsExport(operation))
            Assert.Contains(owner.ToString(), Encoding.UTF8.GetString(destination.ToArray()));
        else
            Assert.Equal(owner, Assert.Single(fixture.State.MutatedProfiles));
        if (operation is ProfileOperation.BackupExport or ProfileOperation.BackupImport)
            Assert.Equal(Fixture.RecoveryPassword, fixture.State.RecoveryPassword);
        if (operation == ProfileOperation.BackupImport)
        {
            Assert.True(fixture.State.Imported);
            Assert.Equal(1L, source.Position);
        }
        if (operation == ProfileOperation.DeleteLocalData) Assert.True(fixture.State.Deleted);
        if (operation == ProfileOperation.FontScale) Assert.Equal(1.3d, fixture.State.FontScale);
        if (operation == ProfileOperation.AmountVisibility) Assert.True(fixture.State.AmountsHidden);
        if (operation == ProfileOperation.ResetPreferences) Assert.True(fixture.State.PreferencesReset);
        if (operation == ProfileOperation.NavigationLayout) Assert.Equal(Fixture.Layout, fixture.State.SavedLayout);
        if (operation == ProfileOperation.CategorySave) Assert.Equal(Fixture.Category, fixture.State.SavedCategory);
        if (operation is ProfileOperation.RememberDefault or ProfileOperation.SaveTemplate)
        {
            Assert.Equal(Fixture.AccountId, fixture.State.CaptureAccountId);
            Assert.Equal("food", fixture.State.CaptureCategory);
        }
        if (operation == ProfileOperation.SaveTemplate)
        {
            Assert.Equal("Lunch", fixture.State.TemplateName);
            Assert.Equal(125m, fixture.State.TemplateAmount);
        }
        if (operation == ProfileOperation.UndoLatestReview)
            Assert.Equal(fixture.State.LatestReviewId, fixture.State.UndoneReviewId);
        if (operation == ProfileOperation.ExchangeRate)
            Assert.Equal(Fixture.ExchangeRate, fixture.State.SavedExchangeRate);
    }

    [Theory]
    [InlineData(ProfileOperation.BackupExport)]
    [InlineData(ProfileOperation.DeleteLocalData)]
    public async Task AlreadyEnteredActualFacade_AfterLockFinishesItsOwnedWork(ProfileOperation operation)
    {
        await using var fixture = new Fixture();
        using var source = new MemoryStream([1, 2, 3]);
        using var destination = Destination();
        fixture.State.PauseEnteredOperation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = fixture.State.CurrentProfile;
        var started = fixture.CallAsync(operation, source, destination);
        await fixture.State.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        fixture.Coordinator.InvalidateLifecycle(); // Lock invalidates queued callers, not an owned scope.
        fixture.State.PauseEnteredOperation.SetResult();
        await started.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(owner, fixture.State.ResolvedProfile);
        Assert.Equal(operation, Assert.Single(fixture.State.Calls));
        Assert.Equal(1, fixture.State.Disposals);
        if (operation == ProfileOperation.BackupExport)
            Assert.Contains(owner.ToString(), Encoding.UTF8.GetString(destination.ToArray()));
        else
        {
            Assert.True(fixture.State.Deleted);
            Assert.Equal(owner, Assert.Single(fixture.State.MutatedProfiles));
        }
    }

    [Theory]
    [InlineData(ProfileOperation.DeleteTemplate)]
    [InlineData(ProfileOperation.DismissReview)]
    public async Task ExplicitIdQueuedMutation_AfterLockRetainsItsRequestedTarget(ProfileOperation operation)
    {
        await using var fixture = new Fixture();
        await using var held = await fixture.Coordinator.EnterAsync();
        using var source = new MemoryStream();
        using var destination = Destination();
        var queued = fixture.CallAsync(operation, source, destination);
        Assert.False(queued.IsCompleted);
        fixture.Coordinator.InvalidateLifecycle();
        await held.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Equal(0, fixture.State.Resolutions);
        Assert.Empty(fixture.State.Calls);
        Assert.Equal(0, fixture.State.Disposals);

        await fixture.CallAsync(operation, source, destination).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(operation, Assert.Single(fixture.State.Calls));
        Assert.Equal(Fixture.TargetId, fixture.State.ExplicitTargetId);
        Assert.Equal(1, fixture.State.Resolutions);
        Assert.Equal(1, fixture.State.Disposals);
    }

    private static bool IsExport(ProfileOperation operation)
        => operation is ProfileOperation.BackupExport or ProfileOperation.PersonalDataExport or
            ProfileOperation.ReportCsv or ProfileOperation.ReportXlsx or ProfileOperation.ReportPdf;

    private static MemoryStream Destination()
    {
        var stream = new MemoryStream();
        stream.Write([9, 8, 7]);
        return stream;
    }

    public enum ProfileOperation
    {
        BackupExport,
        BackupImport,
        DeleteLocalData,
        PersonalDataExport,
        FontScale,
        AmountVisibility,
        ResetPreferences,
        NavigationLayout,
        CategorySave,
        CategoryReset,
        CategoryResetAll,
        RememberDefault,
        SaveTemplate,
        UndoLatestReview,
        ReportCsv,
        ReportXlsx,
        ReportPdf,
        ExchangeRate,
        DeleteTemplate,
        DismissReview,
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public const string RecoveryPassword = "synthetic-test-recovery-password";
        public static readonly Guid AccountId = Guid.Parse("3975c37a-67bc-4b4a-88c4-3bd955fab431");
        public static readonly Guid TargetId = Guid.Parse("5c63b1f6-3c6d-453e-a0d7-cfa50f7bc19d");
        public static readonly IReadOnlyList<string> Layout = ["accounts", "plan", "reports"];
        public static readonly CategoryPresentationUpdateDto Category = new(
            TransactionType.Expense, "food", "Meals", "daily", "food", "#44AA66",
            true, SpendingNature.Need, ["lunch"], 1);
        public static readonly ExchangeRateSetupDto ExchangeRate = new(Currency.USD, 83m, "Manual source");
        public LocalDataOperationCoordinator Coordinator { get; } = new();
        public ProfileState State { get; } = new();
        private readonly ServiceProvider _provider;
        private readonly ScopedDataOperationRunner _runner;

        public Fixture()
        {
            var services = new ServiceCollection();
            services.AddScoped<IBackupService>(_ => new ScopedProfileService(State));
            services.AddScoped<IPersonalDataExportService>(_ => new ScopedProfileService(State));
            services.AddScoped<IFontScalePreferenceService>(_ => new ScopedProfileService(State));
            services.AddScoped<IPrivacyPresentationPreferenceService>(_ => new ScopedProfileService(State));
            services.AddScoped<IUserPreferenceResetService>(_ => new ScopedProfileService(State));
            services.AddScoped<INavigationPreferenceService>(_ => new ScopedProfileService(State));
            services.AddScoped<ICategoryPresentationService>(_ => new ScopedProfileService(State));
            services.AddScoped<ITransactionCaptureService>(_ => new ScopedProfileService(State));
            services.AddScoped<IStatementReviewService>(_ => new ScopedProfileService(State));
            services.AddScoped<IPhaseOneReportExportService>(_ => new ScopedProfileService(State));
            services.AddScoped<IWorkbookSetupService>(_ => new ScopedProfileService(State));
            _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            _runner = new ScopedDataOperationRunner(_provider.GetRequiredService<IServiceScopeFactory>(), Coordinator);
        }

        public Task CallAsync(ProfileOperation operation, Stream source, Stream destination) => operation switch
        {
            ProfileOperation.BackupExport => new BackupServiceFacade(_runner).ExportAsync(destination, RecoveryPassword),
            ProfileOperation.BackupImport => new BackupServiceFacade(_runner).ImportAsync(source, RecoveryPassword),
            ProfileOperation.DeleteLocalData => new BackupServiceFacade(_runner).DeleteLocalDataAsync(),
            ProfileOperation.PersonalDataExport => new PersonalDataExportServiceFacade(_runner).ExportJsonAsync(destination),
            ProfileOperation.FontScale => new FontScalePreferenceServiceFacade(_runner).SetScaleAsync(1.3d),
            ProfileOperation.AmountVisibility => new PrivacyPresentationPreferenceServiceFacade(_runner).SetAmountsHiddenAsync(true),
            ProfileOperation.ResetPreferences => new UserPreferenceResetServiceFacade(_runner).ResetAsync(),
            ProfileOperation.NavigationLayout => new NavigationPreferenceServiceFacade(_runner).SaveLayoutAsync(Layout),
            ProfileOperation.CategorySave => new CategoryPresentationServiceFacade(_runner).SaveAsync(Category),
            ProfileOperation.CategoryReset => new CategoryPresentationServiceFacade(_runner).ResetAsync(TransactionType.Expense, "food"),
            ProfileOperation.CategoryResetAll => new CategoryPresentationServiceFacade(_runner).ResetAllAsync(),
            ProfileOperation.RememberDefault => new TransactionCaptureServiceFacade(_runner).RememberDefaultAsync(TransactionType.Expense, AccountId, "food"),
            ProfileOperation.SaveTemplate => new TransactionCaptureServiceFacade(_runner).SaveTemplateAsync("Lunch", 125m, TransactionType.Expense, AccountId, "food"),
            ProfileOperation.UndoLatestReview => new StatementReviewServiceFacade(_runner).UndoLatestAsync(),
            ProfileOperation.ReportCsv => new PhaseOneReportExportServiceFacade(_runner).ExportSummaryCsvAsync(destination),
            ProfileOperation.ReportXlsx => new PhaseOneReportExportServiceFacade(_runner).ExportSummaryXlsxAsync(destination),
            ProfileOperation.ReportPdf => new PhaseOneReportExportServiceFacade(_runner).ExportSummaryPdfAsync(destination),
            ProfileOperation.ExchangeRate => new WorkbookSetupServiceFacade(_runner).UpsertExchangeRateAsync(ExchangeRate),
            ProfileOperation.DeleteTemplate => new TransactionCaptureServiceFacade(_runner).DeleteTemplateAsync(TargetId),
            ProfileOperation.DismissReview => new StatementReviewServiceFacade(_runner).DismissAsync(TargetId),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        public ValueTask DisposeAsync() => _provider.DisposeAsync();
    }

    private sealed class ProfileState
    {
        public Guid CurrentProfile { get; set; } = Guid.NewGuid();
        public Guid? ResolvedProfile { get; set; }
        public int Resolutions { get; set; }
        public int Disposals { get; set; }
        public List<ProfileOperation> Calls { get; } = [];
        public List<Guid> MutatedProfiles { get; } = [];
        public bool Deleted { get; set; }
        public bool Imported { get; set; }
        public double FontScale { get; set; } = 1d;
        public bool AmountsHidden { get; set; }
        public bool PreferencesReset { get; set; }
        public IReadOnlyList<string> SavedLayout { get; set; } = [];
        public CategoryPresentationUpdateDto? SavedCategory { get; set; }
        public Guid? CaptureAccountId { get; set; }
        public string? CaptureCategory { get; set; }
        public string? TemplateName { get; set; }
        public decimal? TemplateAmount { get; set; }
        public Guid LatestReviewId { get; } = Guid.NewGuid();
        public Guid? UndoneReviewId { get; set; }
        public Guid? ExplicitTargetId { get; set; }
        public ExchangeRateSetupDto? SavedExchangeRate { get; set; }
        public string? RecoveryPassword { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? PauseEnteredOperation { get; set; }
    }

    private sealed class ScopedProfileService : IBackupService, IPersonalDataExportService,
        IFontScalePreferenceService, IPrivacyPresentationPreferenceService, IUserPreferenceResetService,
        INavigationPreferenceService, ICategoryPresentationService, ITransactionCaptureService,
        IStatementReviewService, IPhaseOneReportExportService, IWorkbookSetupService, IDisposable
    {
        private readonly ProfileState _state;
        private readonly Guid _owner;
        private static readonly DateTimeOffset Timestamp = new(2026, 9, 30, 8, 0, 0, TimeSpan.Zero);
        private static readonly BackupMetadata Backup = new(1, Timestamp, "test", "test-schema", 3);

        public ScopedProfileService(ProfileState state)
        {
            _state = state;
            _owner = state.CurrentProfile;
            state.Resolutions++;
            state.ResolvedProfile = _owner;
        }

        private async Task EnterAsync(ProfileOperation operation)
        {
            _state.Calls.Add(operation);
            _state.Entered.TrySetResult();
            if (_state.PauseEnteredOperation is not null)
                await _state.PauseEnteredOperation.Task;
        }

        public async Task<BackupMetadata> ExportAsync(Stream destination, string recoveryPassword, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.BackupExport);
            _state.RecoveryPassword = recoveryPassword;
            await destination.WriteAsync(Encoding.UTF8.GetBytes($"backup:{_owner}"), ct);
            return Backup;
        }

        public async Task<BackupMetadata> ImportAsync(Stream source, string recoveryPassword, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.BackupImport);
            _state.RecoveryPassword = recoveryPassword;
            source.ReadByte();
            _state.Imported = true;
            _state.MutatedProfiles.Add(_owner);
            return Backup;
        }

        public async Task DeleteLocalDataAsync(CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.DeleteLocalData);
            _state.Deleted = true;
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task<PersonalDataExportMetadata> ExportJsonAsync(Stream destination, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.PersonalDataExport);
            await destination.WriteAsync(Encoding.UTF8.GetBytes($"json:{_owner}"), ct);
            return new(1, Timestamp, "test", 1);
        }

        public async Task SetScaleAsync(double scale, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.FontScale);
            _state.FontScale = scale;
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task SetAmountsHiddenAsync(bool hidden, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.AmountVisibility);
            _state.AmountsHidden = hidden;
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task ResetAsync(CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.ResetPreferences);
            _state.PreferencesReset = true;
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task SaveLayoutAsync(IReadOnlyList<string> slotFeatureIds, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.NavigationLayout);
            _state.SavedLayout = slotFeatureIds.ToArray();
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task SaveAsync(CategoryPresentationUpdateDto update, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.CategorySave);
            _state.SavedCategory = update;
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task ResetAsync(TransactionType transactionType, string canonicalKey, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.CategoryReset);
            Assert.Equal(TransactionType.Expense, transactionType);
            Assert.Equal("food", canonicalKey);
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task ResetAllAsync(CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.CategoryResetAll);
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task RememberDefaultAsync(TransactionType transactionType, Guid accountId, string category,
            Guid? transferToAccountId = null, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.RememberDefault);
            _state.CaptureAccountId = accountId;
            _state.CaptureCategory = category;
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task<TransactionCaptureTemplateDto> SaveTemplateAsync(string name, decimal amount,
            TransactionType transactionType, Guid accountId, string category,
            Guid? transferToAccountId = null, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.SaveTemplate);
            _state.CaptureAccountId = accountId;
            _state.CaptureCategory = category;
            _state.TemplateName = name;
            _state.TemplateAmount = amount;
            _state.MutatedProfiles.Add(_owner);
            return new(Fixture.TargetId, name, amount, transactionType, accountId, "Bank", Currency.INR,
                category, "Food", transferToAccountId, null, true, null);
        }

        public async Task UndoLatestAsync(CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.UndoLatestReview);
            _state.UndoneReviewId = _state.LatestReviewId;
            _state.MutatedProfiles.Add(_owner);
        }

        private async Task ExportReportAsync(ProfileOperation operation, Stream destination, CancellationToken ct)
        {
            await EnterAsync(operation);
            await destination.WriteAsync(Encoding.UTF8.GetBytes($"{operation}:{_owner}"), ct);
        }

        public Task ExportSummaryCsvAsync(Stream destination, CancellationToken ct = default)
            => ExportReportAsync(ProfileOperation.ReportCsv, destination, ct);
        public Task ExportSummaryXlsxAsync(Stream destination, CancellationToken ct = default)
            => ExportReportAsync(ProfileOperation.ReportXlsx, destination, ct);
        public Task ExportSummaryPdfAsync(Stream destination, CancellationToken ct = default)
            => ExportReportAsync(ProfileOperation.ReportPdf, destination, ct);

        public async Task DeleteTemplateAsync(Guid templateId, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.DeleteTemplate);
            _state.ExplicitTargetId = templateId;
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task DismissAsync(Guid statementImportRowId, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.DismissReview);
            _state.ExplicitTargetId = statementImportRowId;
            _state.MutatedProfiles.Add(_owner);
        }

        public async Task UpsertExchangeRateAsync(ExchangeRateSetupDto rate, CancellationToken ct = default)
        {
            await EnterAsync(ProfileOperation.ExchangeRate);
            _state.SavedExchangeRate = rate;
            _state.MutatedProfiles.Add(_owner);
        }

        public Task<IReadOnlyList<HouseholdMemberDto>> GetMembersAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddMemberAsync(HouseholdMemberSetupDto member, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ExchangeRateDto>> GetExchangeRatesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<NavigationLayoutDto> GetLayoutAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CategoryPresentationCatalogDto> GetCatalogAsync(TransactionType transactionType,
            string? searchText = null, bool includeHidden = false, string? preserveCanonicalKey = null,
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task<TransactionCaptureStateDto> GetStateAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<StatementReviewQueueDto> GetQueueAsync(string? searchText = null, int limit = 100,
            CancellationToken ct = default) => throw new NotSupportedException();
        public Task ApplyAsync(StatementReviewApplyRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ApplySuggestedBulkAsync(IReadOnlyList<Guid> statementImportRowIds, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetAliasActiveAsync(Guid aliasId, bool isActive, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<BackupMetadata> ReadMetadataAsync(Stream source, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<long> GetDatabaseSizeAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<double> GetScaleAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> GetAmountsHiddenAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public void Dispose() => _state.Disposals++;
    }
}
