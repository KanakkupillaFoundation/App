using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Kanakkupilla.Application.Interfaces.Platform;
using System.Globalization;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Kanakkupilla.UI.Tests;

public sealed class BudgetGoalListViewModelTests : IAsyncLifetime
{
    private readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime _goalWork = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var failures = new List<Exception>();
        var drain = _goalWork.CloseAdmission();
        try { await _goalWork.RequestStop(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await drain; }
        catch (Exception failure) { failures.Add(failure); }
        try { _goalWork.Dispose(); }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original fixture work retirement failed.", failures);
    }


    [Fact]
    public async Task BudgetArchive_RequiresASecondExplicitAction()
    {
        var service = new RecordingBudgetService();
        var viewModel = new BudgetListViewModel(new NoOpNavigationService(), service);
        await viewModel.OnNavigatedToAsync();
        var budget = Assert.Single(viewModel.Budgets);

        await budget.ArchiveCommand.ExecuteAsync(budget);

        Assert.True(budget.IsArchivePending);
        Assert.Equal(0, service.ArchiveCalls);

        await budget.ArchiveCommand.ExecuteAsync(budget);

        Assert.Equal(1, service.ArchiveCalls);
        Assert.Contains("history is preserved", viewModel.BudgetActionStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GoalArchive_RequiresASecondExplicitAction()
    {
        var service = new RecordingGoalService();
        var viewModel = new GoalListViewModel(new NoOpNavigationService(), service);
        await viewModel.OnNavigatedToAsync();
        var goal = Assert.Single(viewModel.Goals);

        await goal.ArchiveCommand.ExecuteAsync(goal);

        Assert.True(goal.IsArchivePending);
        Assert.Equal(0, service.ArchiveCalls);

        await goal.ArchiveCommand.ExecuteAsync(goal);

        Assert.Equal(1, service.ArchiveCalls);
        Assert.Contains("history are preserved", viewModel.GoalActionStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GoalDetails_ExposeDefinitionAndContributionEvidence()
    {
        var viewModel = new GoalListViewModel(new NoOpNavigationService(), new RecordingGoalService());
        await viewModel.OnNavigatedToAsync();
        var goal = Assert.Single(viewModel.Goals);

        await goal.DetailsCommand.ExecuteAsync(goal);

        Assert.True(goal.AreDetailsVisible);
        Assert.Single(goal.HistoryItems);
        Assert.Single(goal.ContributionItems);
        Assert.Contains("manual", goal.HistoryItems[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("saving", goal.ContributionItems[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GoalEditor_SavesManualProgressAndNativeTargetDate()
    {
        var service = new RecordingGoalService();
        var viewModel = new AddEditGoalViewModel(
            new NoOpNavigationService(),
            service,
            TimeProvider.System,
            _goalWork)
        {
            Name = "Reserve",
            TargetAmountText = "100000",
            ManualSavedAmountText = "15000",
            HasTargetDate = true,
            TargetDate = new DateTimeOffset(2027, 7, 19, 0, 0, 0, TimeSpan.Zero),
        };

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(1, service.AddCalls);
        Assert.Equal(15_000m, service.LastManualSavedAmount);
        Assert.Equal(new DateOnly(2027, 7, 19), service.LastTargetDate);
    }

    [Fact]
    public void GoalTemplate_PrefillsOnlyLocalizedNameAndPackagedIcon()
    {
        var viewModel = new AddEditGoalViewModel(
            new NoOpNavigationService(),
            new RecordingGoalService(),
            TimeProvider.System,
            _goalWork)
        {
            Name = "My plan",
            TargetAmountText = "250000",
            ManualSavedAmountText = "40000",
            Currency = Currency.USD,
            HasTargetDate = true,
            TargetDate = new DateTimeOffset(2028, 4, 12, 0, 0, 0, TimeSpan.Zero),
        };

        viewModel.SelectedTemplate = viewModel.Templates.Single(item => item.Key == "education");

        Assert.Equal("Education", viewModel.Name);
        Assert.Equal("IconEducation", viewModel.IconKey);
        Assert.Equal("250000", viewModel.TargetAmountText);
        Assert.Equal("40000", viewModel.ManualSavedAmountText);
        Assert.Equal(Currency.USD, viewModel.Currency);
        Assert.True(viewModel.HasTargetDate);
        Assert.Equal(new DateTime(2028, 4, 12), viewModel.TargetDate.Date);
        Assert.Equal(
            ["DisplayName", "IconKey", "Key"],
            typeof(GoalTemplateOption).GetProperties()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task GoalCard_PublishesLiteralPaceAndIncludedExcludedEvidence()
    {
        var viewModel = new GoalListViewModel(
            new NoOpNavigationService(),
            new RecordingGoalService());

        await viewModel.OnNavigatedToAsync();

        var goal = Assert.Single(viewModel.Goals);
        Assert.Contains("Required daily pace", goal.RequiredDailyLabel, StringComparison.Ordinal);
        Assert.Contains("Required monthly pace", goal.RequiredMonthlyLabel, StringComparison.Ordinal);
        Assert.Contains("30.44-day month", goal.RequiredMonthlyLabel, StringComparison.Ordinal);
        Assert.Contains("manual opening progress", goal.SourceIncludedLabel, StringComparison.Ordinal);
        Assert.Contains("confirmed linked", goal.SourceIncludedLabel, StringComparison.Ordinal);
        Assert.Contains("account balances", goal.SourceExcludedLabel, StringComparison.Ordinal);
        Assert.Contains("asset values", goal.SourceExcludedLabel, StringComparison.Ordinal);
        Assert.Contains("not a forecast", goal.MethodLabel, StringComparison.Ordinal);
        Assert.Contains("recommendation", goal.MethodLabel, StringComparison.Ordinal);
        Assert.Equal("goal-progress-v1", goal.CalculationMethodVersion);
        Assert.Null(goal.IconKey);
        Assert.Equal("IconSaving", goal.DisplayIconKey);
    }

    [Fact]
    public void EveryBundledLanguageContainsTheCompleteGoalResourceSetAndPlaceholders()
    {
        var stringsDirectory = Path.Combine(
            FindRepositoryRoot().FullName,
            "src",
            "Kanakkupilla.UI",
            "Localization");
        // Primary language files use Strings.<language>.axaml; modules add another segment.
        var dictionaries = Directory.GetFiles(stringsDirectory, "Strings.*.axaml")
            .Where(path => Path.GetFileName(path).Split('.').Length == 3)
            .ToArray();
        var expected = ReadGoalResources(Path.Combine(stringsDirectory, "Strings.en.axaml"));

        Assert.Equal(12, dictionaries.Length);
        Assert.Equal(74, expected.Count);
        foreach (var path in dictionaries)
        {
            var actual = ReadGoalResources(path);
            Assert.True(
                expected.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(actual.Keys),
                $"{Path.GetFileName(path)} does not match the complete goal resource set.");
            Assert.DoesNotContain(actual, pair => string.IsNullOrWhiteSpace(pair.Value));

            foreach (var key in expected.Keys)
            {
                Assert.Equal(
                    ReadFormatPlaceholders(expected[key]),
                    ReadFormatPlaceholders(actual[key]));
            }
        }
    }

    [Fact]
    public async Task BudgetLanguageChange_ReprojectsCachedEvidenceWithoutReloadOrCardReplacement()
    {
        var localizer = new ChangingLocalization();
        var service = new RecordingBudgetService
        {
            History = [new(Guid.NewGuid(), 1, BudgetRevisionKind.Created, "groceries", 20_000m,
                Currency.INR, Frequency.Monthly, new(2026, 7, 1), null, true, new(2026, 7, 1), DateTime.UnixEpoch)],
        };
        var list = new BudgetListViewModel(new NoOpNavigationService(), service, localizer);
        await list.OnNavigatedToAsync();
        var card = Assert.Single(list.Budgets);
        await card.HistoryCommand.ExecuteAsync(card);
        await card.ArchiveCommand.ExecuteAsync(card);
        var archive = card.ArchiveCommand;
        var culture = CultureInfo.CurrentCulture;
        var limit = card.FormattedLimit;

        localizer.SetLanguage(AppLanguage.Tamil);

        Assert.Same(card, Assert.Single(list.Budgets));
        Assert.Same(archive, card.ArchiveCommand);
        Assert.Equal(1, service.ReadCalls);
        Assert.Equal(1, service.HistoryCalls);
        Assert.Equal(0, service.ArchiveCalls);
        Assert.True(card.IsArchivePending);
        Assert.True(card.IsHistoryVisible);
        Assert.Equal(20_000m, card.LimitAmount);
        Assert.Equal(limit, card.FormattedLimit);
        Assert.Equal(0.4, card.UsagePercentage);
        Assert.Equal("Tamil|" + string.Format(culture, "{0:P0} of limit used", 0.4), card.UsageLabel);
        Assert.StartsWith("Tamil|", card.StateLabel);
        Assert.StartsWith("Tamil|", card.ArchiveLabel);
        Assert.StartsWith("Tamil|", Assert.Single(card.HistoryItems));
        Assert.StartsWith("Tamil|", list.BudgetActionStatus);
        Assert.Same(culture, CultureInfo.CurrentCulture);
    }

    [Fact]
    public async Task GoalLanguageChange_ReprojectsDetailsWithoutFetchingOrChangingFinancialInputs()
    {
        var localizer = new ChangingLocalization();
        var service = new RecordingGoalService();
        var list = new GoalListViewModel(new NoOpNavigationService(), service, localizer);
        await list.OnNavigatedToAsync();
        var card = Assert.Single(list.Goals);
        await card.DetailsCommand.ExecuteAsync(card);
        await card.ArchiveCommand.ExecuteAsync(card);
        var edit = card.EditCommand;
        var amount = card.FormattedSaved;

        localizer.SetLanguage(AppLanguage.Hindi);

        Assert.Same(card, Assert.Single(list.Goals));
        Assert.Same(edit, card.EditCommand);
        Assert.Equal(1, service.ReadCalls);
        Assert.Equal(1, service.HistoryCalls);
        Assert.Equal(1, service.ContributionCalls);
        Assert.Equal(0, service.ArchiveCalls);
        Assert.True(card.AreDetailsVisible);
        Assert.True(card.IsArchivePending);
        Assert.Equal(amount, card.FormattedSaved);
        Assert.Equal(300_000m, card.TargetAmount);
        Assert.Equal(100_000m, card.ManualSavedAmount);
        Assert.StartsWith("Hindi|", card.ProgressLabel);
        Assert.StartsWith("Hindi|", card.IconAutomationLabel);
        Assert.StartsWith("Hindi|", Assert.Single(card.HistoryItems));
        Assert.StartsWith("Hindi|", Assert.Single(card.ContributionItems));
        Assert.StartsWith("Hindi|", card.ArchiveLabel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NotifyingTextSetter_ReentryCannotOverwriteNewerLanguage(bool goal)
    {
        var localizer = new ChangingLocalization();
        if (goal)
        {
            var list = new GoalListViewModel(new NoOpNavigationService(), new RecordingGoalService(), localizer);
            await list.OnNavigatedToAsync();
            var card = Assert.Single(list.Goals);
            card.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(card.StateLabel) && localizer.CurrentLanguage == AppLanguage.Tamil)
                    localizer.SetLanguage(AppLanguage.Hindi);
            };
            localizer.SetLanguage(AppLanguage.Tamil);
            Assert.StartsWith("Hindi|", card.ProgressLabel);
            Assert.StartsWith("Hindi|", card.StateLabel);
            Assert.StartsWith("Hindi|", card.SourceIncludedLabel);
            Assert.StartsWith("Hindi|", card.ArchiveLabel);
        }
        else
        {
            var list = new BudgetListViewModel(new NoOpNavigationService(), new RecordingBudgetService(), localizer);
            await list.OnNavigatedToAsync();
            var card = Assert.Single(list.Budgets);
            card.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(card.StateLabel) && localizer.CurrentLanguage == AppLanguage.Tamil)
                    localizer.SetLanguage(AppLanguage.Hindi);
            };
            localizer.SetLanguage(AppLanguage.Tamil);
            Assert.StartsWith("Hindi|", card.UsageLabel);
            Assert.StartsWith("Hindi|", card.StateLabel);
            Assert.StartsWith("Hindi|", card.ThresholdExplanation);
            Assert.StartsWith("Hindi|", card.ArchiveLabel);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TextCallbackDepartureAndNewVisit_StopsOldSettersAndStaleAsynchronousCards(bool goal)
    {
        var localizer = new ChangingLocalization();
        ViewModelBase view;
        Task pending;
        Task returning = Task.CompletedTask;
        if (goal)
        {
            var service = new RecordingGoalService();
            var list = new GoalListViewModel(new NoOpNavigationService(), service, localizer);
            view = list;
            await view.OnNavigatedToAsync();
            var old = Assert.Single(list.Goals);
            service.PendingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
            pending = list.RefreshCommand.ExecuteAsync(null);
            old.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(old.StateLabel) || localizer.CurrentLanguage != AppLanguage.Tamil) return;
                _ = view.OnNavigatedFromAsync();
                service.PendingRead = null;
                localizer.SetLanguage(AppLanguage.Hindi);
                returning = view.OnNavigatedToAsync();
            };
            var delayed = service.PendingRead!;
            localizer.SetLanguage(AppLanguage.Tamil);
            Assert.Empty(list.Goals);
            Assert.Equal("Included: manual opening progress and confirmed linked saving or investment contributions.", old.SourceIncludedLabel);
            delayed.SetResult(await new RecordingGoalService().GetAllProgressAsync());
            await Task.WhenAll(pending, returning);
            var current = Assert.Single(list.Goals);
            Assert.NotSame(old, current);
            Assert.StartsWith("Hindi|", current.StateLabel);
            Assert.StartsWith("Hindi|", current.SourceIncludedLabel);
        }
        else
        {
            var service = new RecordingBudgetService();
            var list = new BudgetListViewModel(new NoOpNavigationService(), service, localizer);
            view = list;
            await view.OnNavigatedToAsync();
            var old = Assert.Single(list.Budgets);
            service.PendingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
            pending = list.RefreshCommand.ExecuteAsync(null);
            old.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(old.StateLabel) || localizer.CurrentLanguage != AppLanguage.Tamil) return;
                _ = view.OnNavigatedFromAsync();
                service.PendingRead = null;
                localizer.SetLanguage(AppLanguage.Hindi);
                returning = view.OnNavigatedToAsync();
            };
            var delayed = service.PendingRead!;
            localizer.SetLanguage(AppLanguage.Tamil);
            Assert.Empty(list.Budgets);
            Assert.Equal("Near limit begins at 80%; over budget begins above 100%.", old.ThresholdExplanation);
            delayed.SetResult(await new RecordingBudgetService().GetAllStatusAsync());
            await Task.WhenAll(pending, returning);
            var current = Assert.Single(list.Budgets);
            Assert.NotSame(old, current);
            Assert.StartsWith("Hindi|", current.StateLabel);
            Assert.StartsWith("Hindi|", current.ThresholdExplanation);
        }
        Assert.Equal(1, localizer.ListenerCount);
        await view.OnNavigatedFromAsync();
        Assert.Equal(0, localizer.ListenerCount);
    }

    [Fact]
    public async Task ActualNavigationPinBarrier_RetiresLanguageSubscriptionAndRejectsPendingHistory()
    {
        var localizer = new ChangingLocalization();
        var history = new TaskCompletionSource<IReadOnlyList<BudgetRevisionDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new RecordingBudgetService { PendingHistory = history };
        var state = new AppLockState(TimeProvider.System);
        state.Configure(true);
        state.Unlock();
        NavigationService navigation = null!;
        var services = new ServiceCollection();
        services.AddSingleton<LockViewModel>(_ => new(
            RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) => method.Name switch
            {
                nameof(IPhaseOneSetupService.GetSecuritySettingsAsync) => Task.FromResult(new SecuritySettingsDto(true, false, false)),
                _ => throw new NotSupportedException(method.Name),
            }),
            RecordingServiceProxy.Create<IBiometricUnlockService>((_, _) => false), state, navigation,
            RecordingServiceProxy.Create<IAppReadinessReporter>((_, _) => null)));
        using var provider = services.BuildServiceProvider();
        navigation = new(provider, NullLogger<NavigationService>.Instance, state);
        var list = new BudgetListViewModel(navigation, service, localizer);
        navigation.NavigateTo(list);
        var card = Assert.Single(list.Budgets);
        var pending = card.HistoryCommand.ExecuteAsync(card);

        state.Lock();
        navigation.NavigateTo(new EmptyViewModel()); // Real lock redirect calls the actual list's OnNavigatedFrom.
        Assert.IsType<LockViewModel>(navigation.CurrentView);
        Assert.Equal(0, localizer.ListenerCount);
        var previous = card.StateLabel;
        localizer.SetLanguage(AppLanguage.Tamil);
        history.SetResult([]);
        await pending;

        Assert.Empty(list.Budgets);
        Assert.Empty(card.HistoryItems);
        Assert.False(card.IsHistoryVisible);
        Assert.Equal(previous, card.StateLabel);
        Assert.Equal(1, service.ReadCalls);
    }

    private sealed class EmptyViewModel : ViewModelBase { }

    private sealed class ChangingLocalization : ILocalizationService
    {
        private Action<AppLanguage>? _changed;
        public AppLanguage CurrentLanguage { get; private set; } = AppLanguage.English;
        public int ListenerCount => _changed?.GetInvocationList().Length ?? 0;
        public event Action<AppLanguage>? LanguageChanged { add => _changed += value; remove => _changed -= value; }
        public string GetString(string key, string fallback)
            => CurrentLanguage == AppLanguage.English ? fallback : CurrentLanguage + "|" + fallback;
        public void SetLanguage(AppLanguage language) { CurrentLanguage = language; _changed?.Invoke(language); }
    }

    private static IReadOnlyDictionary<string, string> ReadGoalResources(string path)
        => XDocument.Load(path)
            .Root!
            .Elements()
            .Select(element => new
            {
                Key = element.Attribute(XName.Get(
                    "Key",
                    "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value,
                Value = element.Value,
            })
            .Where(item => item.Key?.StartsWith("Goal.", StringComparison.Ordinal) == true)
            .ToDictionary(item => item.Key!, item => item.Value, StringComparer.Ordinal);

    private static string[] ReadFormatPlaceholders(string value)
        => Regex.Matches(value, @"\{\d+(?::[^}]*)?\}")
            .Select(match => match.Value)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static DirectoryInfo FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "Kanakkupilla.slnx")))
        {
            directory = directory.Parent;
        }

        return directory ?? throw new InvalidOperationException("Repository root was not found.");
    }

    private sealed class RecordingBudgetService : IBudgetService
    {
        private static readonly BudgetStatusDto Budget = new(
            Guid.Parse("51d49a7a-d965-4294-b134-11732e703bec"),
            "groceries",
            "Groceries",
            20_000m,
            8_000m,
            12_000m,
            Currency.INR,
            Frequency.Monthly,
            0.4,
            new DateOnly(2026, 7, 1),
            new DateOnly(2026, 7, 31),
            new DateOnly(2026, 12, 31));

        public int ArchiveCalls { get; private set; }
        public int ReadCalls { get; private set; }
        public int HistoryCalls { get; private set; }
        public IReadOnlyList<BudgetRevisionDto> History { get; init; } = [];
        public TaskCompletionSource<IReadOnlyList<BudgetStatusDto>>? PendingRead { get; set; }
        public TaskCompletionSource<IReadOnlyList<BudgetRevisionDto>>? PendingHistory { get; init; }

        public Task<IReadOnlyList<BudgetStatusDto>> GetAllStatusAsync(CancellationToken ct = default)
        {
            ReadCalls++;
            return PendingRead?.Task ?? Task.FromResult<IReadOnlyList<BudgetStatusDto>>([Budget]);
        }

        public Task<BudgetStatusDto?> GetStatusByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<BudgetStatusDto?>(Budget);

        public Task<IReadOnlyList<BudgetRevisionDto>> GetHistoryAsync(
            Guid id,
            CancellationToken ct = default)
        {
            HistoryCalls++;
            return PendingHistory?.Task ?? Task.FromResult(History);
        }

        public Task<Guid> AddAsync(
            string category,
            decimal limitAmount,
            Frequency frequency = Frequency.Monthly,
            Currency currency = Currency.INR,
            DateOnly? startDate = null,
            DateOnly? endDate = null,
            CancellationToken ct = default)
            => Task.FromResult(Budget.Id);

        public Task UpdateAsync(
            Guid id,
            decimal limitAmount,
            Frequency frequency,
            DateOnly? endDate = null,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task ArchiveAsync(Guid id, CancellationToken ct = default)
        {
            ArchiveCalls++;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingGoalService : IGoalService
    {
        private static readonly GoalProgressDto Goal = new(
            Guid.Parse("ef628b08-fba5-4941-b024-ce9ac9689aec"),
            "Emergency fund",
            300_000m,
            120_000m,
            180_000m,
            Currency.INR,
            0.4,
            new DateOnly(2027, 7, 19),
            null,
            true,
            15_000m,
            false,
            ManualSavedAmount: 100_000m,
            RecordedContributionAmount: 20_000m,
            ContributionCount: 1,
            StartDate: new DateOnly(2026, 7, 19),
            LifecycleState: GoalLifecycleState.Active,
            AlertState: GoalAlertState.None,
            RequiredDailySavings: 500m,
            CalculationMethodVersion: "goal-progress-v1",
            RevisionCount: 1);

        public int ArchiveCalls { get; private set; }
        public int ReadCalls { get; private set; }
        public int HistoryCalls { get; private set; }
        public int ContributionCalls { get; private set; }
        public TaskCompletionSource<IReadOnlyList<GoalProgressDto>>? PendingRead { get; set; }
        public int AddCalls { get; private set; }
        public decimal LastManualSavedAmount { get; private set; }
        public DateOnly? LastTargetDate { get; private set; }

        public Task<IReadOnlyList<GoalProgressDto>> GetAllProgressAsync(CancellationToken ct = default)
        {
            ReadCalls++;
            return PendingRead?.Task ?? Task.FromResult<IReadOnlyList<GoalProgressDto>>([Goal]);
        }

        public Task<GoalProgressDto?> GetProgressByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<GoalProgressDto?>(Goal);

        public Task<IReadOnlyList<GoalRevisionDto>> GetHistoryAsync(
            Guid id,
            CancellationToken ct = default)
        {
            HistoryCalls++;
            return Task.FromResult<IReadOnlyList<GoalRevisionDto>>([
                new(
                    Guid.NewGuid(),
                    1,
                    GoalRevisionKind.Created,
                    "Emergency fund",
                    300_000m,
                    120_000m,
                    Currency.INR,
                    new DateOnly(2026, 7, 19),
                    new DateOnly(2027, 7, 19),
                    null,
                    false,
                    new DateOnly(2026, 7, 19),
                    DateTime.UtcNow),
            ]);
        }

        public Task<IReadOnlyList<GoalContributionDto>> GetContributionHistoryAsync(
            Guid id,
            CancellationToken ct = default)
        {
            ContributionCalls++;
            return Task.FromResult<IReadOnlyList<GoalContributionDto>>([
                new(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    new DateOnly(2026, 8, 19),
                    5_000m,
                    Currency.INR,
                    5_000m,
                    Currency.INR,
                    "Saving",
                    "Emergency fund",
                    null,
                    null,
                    DateTime.UtcNow),
            ]);
        }

        public Task<Guid> AddAsync(
            string name,
            decimal targetAmount,
            Currency currency = Currency.INR,
            DateOnly? targetDate = null,
            string? iconKey = null,
            decimal manualSavedAmount = 0m,
            CancellationToken ct = default)
        {
            AddCalls++;
            LastManualSavedAmount = manualSavedAmount;
            LastTargetDate = targetDate;
            return Task.FromResult(Goal.Id);
        }

        public Task UpdateAsync(
            Guid id,
            string name,
            decimal targetAmount,
            DateOnly? targetDate = null,
            string? iconKey = null,
            decimal manualSavedAmount = 0m,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task ArchiveAsync(Guid id, CancellationToken ct = default)
        {
            ArchiveCalls++;
            return Task.CompletedTask;
        }
    }

    private sealed class NoOpNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;

        public event Action<ViewModelBase>? CurrentViewChanged
        {
            add { }
            remove { }
        }

        public event Action<bool>? BackRequestAvailabilityChanged
        {
            add { }
            remove { }
        }

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
        {
        }

        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase
        {
        }

        public void NavigateTo(ViewModelBase viewModel)
        {
        }

        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
        {
        }
    }
}
