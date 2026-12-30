using System.Xml.Linq;
using System.Reflection;
using Avalonia.Controls;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

public sealed class CategoryPresentationViewModelTests
{
    [Fact]
    public async Task Workspace_LoadsGroupedCatalogAndSelectsDetailOnlyWhenExpanded()
    {
        var categories = new FakeCategoryPresentationService();
        var navigation = new FakeNavigationService();
        var localization = new FallbackLocalizationService();
        var services = new ServiceCollection()
            .AddSingleton<ICategoryPresentationService>(categories)
            .AddKeyedSingleton<ICategoryPresentationService>(LocalDataServiceKeys.Ui, categories)
            .AddSingleton<INavigationService>(navigation)
            .AddSingleton<ILocalizationService>(localization)
            .AddTransient<CategoryPresentationEditorViewModel>()
            .BuildServiceProvider();
        var viewModel = new CategoryPresentationViewModel(
            categories,
            navigation,
            services,
            localization);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal(1, viewModel.VisibleCount);
        Assert.Equal("1 visible · 0 hidden", viewModel.SummaryText);
        Assert.Single(viewModel.Groups);
        Assert.Null(viewModel.SelectedCategory);

        await viewModel.SetExpandedWorkspaceAsync(true);

        Assert.NotNull(viewModel.SelectedCategory);
        Assert.Equal("food", viewModel.SelectedCategory.CanonicalKey);
        Assert.True(Assert.Single(viewModel.Groups[0].Categories).IsSelected);

        await viewModel.SelectIncomeCommand.ExecuteAsync(null);

        Assert.Equal(TransactionType.Income, viewModel.SelectedTransactionType);
        Assert.Equal("salary", viewModel.SelectedCategory?.CanonicalKey);
        Assert.Contains(categories.Requests, request => request.Type == TransactionType.Income);
    }

    [Fact]
    public async Task Editor_SavesCanonicalOverlayAndClosesCompactRoute()
    {
        var categories = new FakeCategoryPresentationService();
        var navigation = new FakeNavigationService { CanGoBackValue = true };
        var viewModel = new CategoryPresentationEditorViewModel(
            categories,
            navigation,
            new FallbackLocalizationService());
        viewModel.Configure(TransactionType.Expense, "food", embedded: false);
        await viewModel.OnNavigatedToAsync();
        viewModel.DisplayNameOverride = "Meals out";
        viewModel.AliasesText = "Lunch\nDining out";
        viewModel.SelectedNature = viewModel.NatureChoices.Single(choice =>
            choice.Value == SpendingNature.Want);
        viewModel.IsVisible = false;

        await viewModel.SaveCommand.ExecuteAsync(null);

        var saved = Assert.IsType<CategoryPresentationUpdateDto>(categories.SavedUpdate);
        Assert.Equal("food", saved.CanonicalKey);
        Assert.Equal("Meals out", saved.DisplayNameOverride);
        Assert.Equal(["Lunch", "Dining out"], saved.SearchAliases);
        Assert.Equal(SpendingNature.Want, saved.Nature);
        Assert.False(saved.IsVisible);
        Assert.Equal(1, navigation.GoBackCount);
    }

    [Fact]
    public async Task Editor_ResetRequiresExplicitSecondAction()
    {
        var categories = new FakeCategoryPresentationService();
        var viewModel = new CategoryPresentationEditorViewModel(
            categories,
            new FakeNavigationService(),
            new FallbackLocalizationService());
        viewModel.Configure(TransactionType.Expense, "food", embedded: true);
        await viewModel.OnNavigatedToAsync();

        await viewModel.ResetCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsResetPending);
        Assert.Equal(0, categories.ResetCount);

        await viewModel.ResetCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsResetPending);
        Assert.Equal(1, categories.ResetCount);
        Assert.Contains("restored", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CategoryChoice_SearchesLabelsGroupsCanonicalKeysAndAliasesAccentInsensitively()
    {
        var choice = new TransactionCategoryChoice(
            "food_and_dining",
            "Meals out",
            "Lifestyle",
            searchAliases: ["Déjeuner", "Cafe"]);

        Assert.True(choice.MatchesSearch("meals"));
        Assert.True(choice.MatchesSearch("life"));
        Assert.True(choice.MatchesSearch("food dining"));
        Assert.True(choice.MatchesSearch("dejeuner"));
        Assert.True(choice.MatchesSearch("cafe meals"));
        Assert.False(choice.MatchesSearch("salary"));
    }

    [Fact]
    public async Task EditorSaveAfterDeparture_CannotCloseTheCurrentRouteOrPublishStatus()
    {
        var categories = new FakeCategoryPresentationService
        {
            SaveCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var navigation = new FakeNavigationService { CanGoBackValue = true };
        var editor = new CategoryPresentationEditorViewModel(categories, navigation, new FallbackLocalizationService());
        editor.Configure(TransactionType.Expense, "food", embedded: false);
        await editor.OnNavigatedToAsync();
        editor.DisplayNameOverride = "Meals";
        var save = editor.SaveCommand.ExecuteAsync(null);
        await editor.OnNavigatedFromAsync();

        categories.SaveCompletion.SetResult();
        await save;

        Assert.Equal("Meals", categories.SavedUpdate?.DisplayNameOverride);
        Assert.Equal(0, navigation.GoBackCount);
        Assert.Empty(editor.DisplayNameOverride);
        Assert.Empty(editor.StatusMessage);
        Assert.False(editor.IsSaving);
    }

    [Fact]
    public async Task ReplacedEmbeddedEditor_LateSaveCannotReloadOrReplaceTheNewSelection()
    {
        var categories = new FakeCategoryPresentationService
        {
            SaveCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var navigation = new FakeNavigationService();
        var localization = new FallbackLocalizationService();
        using var services = new ServiceCollection()
            .AddKeyedSingleton<ICategoryPresentationService>(LocalDataServiceKeys.Ui, categories)
            .AddSingleton<INavigationService>(navigation)
            .AddSingleton<ILocalizationService>(localization)
            .AddTransient<CategoryPresentationEditorViewModel>()
            .BuildServiceProvider();
        var workspace = new CategoryPresentationViewModel(categories, navigation, services, localization);
        await workspace.OnNavigatedToAsync();
        await workspace.SetExpandedWorkspaceAsync(true);
        var oldEditor = workspace.SelectedCategory!;
        var save = oldEditor.SaveCommand.ExecuteAsync(null);
        await workspace.SelectIncomeCommand.ExecuteAsync(null);
        var newEditor = workspace.SelectedCategory;
        var requestsBeforeCompletion = categories.Requests.Count;

        categories.SaveCompletion.SetResult();
        await save;

        Assert.NotSame(oldEditor, newEditor);
        Assert.Same(newEditor, workspace.SelectedCategory);
        Assert.Equal("salary", newEditor?.CanonicalKey);
        Assert.Equal(requestsBeforeCompletion, categories.Requests.Count);
        Assert.Empty(oldEditor.StatusMessage);
    }

    [Fact]
    public async Task CatalogCompletionAfterDeparture_DoesNotRestorePrivateChoices()
    {
        var categories = new FakeCategoryPresentationService();
        var catalog = await categories.GetCatalogAsync(TransactionType.Expense);
        categories.CatalogCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var workspace = new CategoryPresentationViewModel(categories, new FakeNavigationService(),
            new ServiceCollection().BuildServiceProvider(), new FallbackLocalizationService());
        var load = workspace.OnNavigatedToAsync();
        await workspace.OnNavigatedFromAsync();

        categories.CatalogCompletion.SetResult(catalog);
        await load;

        Assert.Empty(workspace.Groups);
        Assert.Null(workspace.SelectedCategory);
        Assert.Empty(workspace.SummaryText);
        Assert.False(workspace.IsLoading);
    }

    [Fact]
    public async Task ResetAfterReconfiguration_DoesNotLoadOrInvokeThePreviousCallback()
    {
        var categories = new FakeCategoryPresentationService
        {
            ResetCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var callbacks = 0;
        var editor = new CategoryPresentationEditorViewModel(categories, new FakeNavigationService(), new FallbackLocalizationService());
        editor.Configure(TransactionType.Expense, "food", embedded: true,
            onChanged: () => { callbacks++; return Task.CompletedTask; });
        await editor.OnNavigatedToAsync();
        await editor.ResetCommand.ExecuteAsync(null);
        var reset = editor.ResetCommand.ExecuteAsync(null);
        editor.Configure(TransactionType.Income, "salary", embedded: true);
        await editor.OnNavigatedToAsync();

        categories.ResetCompletion.SetResult();
        await reset;

        Assert.Equal("salary", editor.CanonicalKey);
        Assert.Equal(0, callbacks);
        Assert.Empty(editor.StatusMessage);
        Assert.False(editor.IsSaving);
    }

    [Fact]
    public async Task CategoryChoiceLoader_ExcludesHiddenChoicesUnlessPreservingExistingSelection()
    {
        var categories = new FakeCategoryPresentationService
        {
            ItemVisible = false,
            SearchAliases = ["Lunch"],
        };

        var newRecordChoices = await TransactionCategoryChoiceLoader.LoadAsync(
            categories,
            TransactionType.Expense);
        var existingRecordChoices = await TransactionCategoryChoiceLoader.LoadAsync(
            categories,
            TransactionType.Expense,
            ["food"]);

        Assert.Empty(newRecordChoices);
        var preserved = Assert.Single(existingRecordChoices);
        Assert.False(preserved.IsVisible);
        Assert.Equal(["Lunch"], preserved.SearchAliases);
        Assert.True(preserved.MatchesSearch("lunch"));
    }

    [Fact]
    public void CategoryPicker_SynchronizesCanonicalKeyWithoutSubmittingDisplayName()
    {
        var food = new TransactionCategoryChoice("food", "Meals out");
        var rent = new TransactionCategoryChoice("rent", "Home rent");
        var picker = new CategoryPicker
        {
            ItemsSource = new[] { food, rent },
            SelectedCanonicalKey = "food",
        };

        Assert.Same(food, picker.SelectedItem);
        Assert.Equal("food", picker.SelectedCanonicalKey);

        picker.SelectedItem = rent;

        Assert.Equal("rent", picker.SelectedCanonicalKey);
        Assert.NotEqual(rent.Label, picker.SelectedCanonicalKey);
    }

    [Fact]
    public void CategoryPicker_UsesTheAutoCompleteBoxThemeContract()
    {
        var picker = new CategoryPicker();
        var styleKeyProperty = typeof(CategoryPicker).GetProperty(
            "StyleKeyOverride",
            BindingFlags.Instance | BindingFlags.NonPublic);

        Assert.NotNull(styleKeyProperty);
        Assert.Equal(typeof(CategoryPicker), styleKeyProperty.DeclaringType);
        Assert.Equal(typeof(AutoCompleteBox), styleKeyProperty.GetValue(picker));
    }

    [Fact]
    public void EveryBundledLanguageContainsTheCompleteCategoryResourceSet()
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
        var expected = ReadCategoryResources(Path.Combine(stringsDirectory, "Strings.en.axaml"));

        Assert.Equal(12, dictionaries.Length);
        Assert.Equal(78, expected.Count);
        Assert.Equal(36, expected.Keys.Count(key => key.StartsWith(
            "Category.Name.",
            StringComparison.Ordinal)));
        foreach (var path in dictionaries)
        {
            var actual = ReadCategoryResources(path);
            Assert.True(
                expected.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(actual.Keys),
                $"{Path.GetFileName(path)} does not match the complete category resource set.");
            Assert.DoesNotContain(actual, pair => string.IsNullOrWhiteSpace(pair.Value));
        }
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public async Task EditorMutation_CallbackRefusalPreservesOriginalGate(
        bool reset, bool resetPublisher, bool throwCallback)
    {
        var categories = new FakeCategoryPresentationService();
        var editor = new CategoryPresentationEditorViewModel(categories,
            new FakeNavigationService(), new FallbackLocalizationService());
        editor.Configure(TransactionType.Expense, "food", embedded: true);
        await editor.OnNavigatedToAsync();
        if (reset || resetPublisher) await editor.ResetCommand.ExecuteAsync(null);
        var failure = new InvalidOperationException("original category callback failure");
        Task? command = null, nextVisit = null, probe = null;
        Exception? observation = null;
        var armed = true;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != (resetPublisher
                    ? nameof(editor.IsResetPending) : nameof(editor.IsSaving)) ||
                (resetPublisher ? editor.IsResetPending : !editor.IsSaving)) return;
            armed = false;
            if (throwCallback) throw failure;
            editor.Configure(TransactionType.Income, "salary", embedded: true);
            nextVisit = editor.OnNavigatedToAsync();
        };
        editor.PropertyChanged += handler;
        try
        {
            command = reset ? editor.ResetCommand.ExecuteAsync(null) : editor.SaveCommand.ExecuteAsync(null);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            if (nextVisit is not null) await nextVisit.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            Assert.Null(categories.SavedUpdate);
            Assert.Equal(0, categories.ResetCount);
            Assert.False(editor.IsSaving);
            if (throwCallback) Assert.Equal(failure.Message, editor.StatusMessage);
            else Assert.Equal("salary", editor.CanonicalKey);
            editor.PropertyChanged -= handler;
            probe = reset ? editor.ResetCommand.ExecuteAsync(null) : editor.SaveCommand.ExecuteAsync(null);
            if (reset && !throwCallback)
            {
                await probe.WaitAsync(TimeSpan.FromSeconds(2));
                probe = editor.ResetCommand.ExecuteAsync(null);
            }
            await probe.WaitAsync(TimeSpan.FromSeconds(2));
            if (reset) Assert.Equal(1, categories.ResetCount);
            else Assert.NotNull(categories.SavedUpdate);
        }
        catch (Exception error) { observation = error; }
        finally { editor.PropertyChanged -= handler; }
        await SettleCategoryCallbackTestAsync(editor, observation, null,
            categories.OriginalMutationTasks.Concat(new[] { command, nextVisit, probe }));
    }

    [Fact]
    public async Task EditorSave_SubmitsOriginalInputsBeforeBusyObserversChangeThem()
    {
        var categories = new FakeCategoryPresentationService();
        var editor = new CategoryPresentationEditorViewModel(categories,
            new FakeNavigationService(), new FallbackLocalizationService());
        editor.Configure(TransactionType.Expense, "food", embedded: true);
        await editor.OnNavigatedToAsync();
        editor.DisplayNameOverride = "Original meals";
        editor.AliasesText = "  Lunch\r\nDining  \n";
        editor.SortOrder = 7;
        var group = editor.SelectedGroup!.Key;
        var icon = editor.SelectedIcon!.Key;
        var color = editor.SelectedColor!.Hex;
        var nature = editor.SelectedNature!.Value;
        var armed = true;
        Task? command = null;
        Exception? observation = null;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(editor.IsSaving) || !editor.IsSaving) return;
            armed = false;
            editor.DisplayNameOverride = "Later input";
            editor.AliasesText = "Later alias";
            editor.SelectedGroup = editor.GroupChoices.Last();
            editor.SelectedIcon = editor.IconChoices.Last();
            editor.SelectedColor = editor.ColorChoices.Last();
            editor.SelectedNature = editor.NatureChoices.Last();
            editor.IsVisible = false;
            editor.SortOrder = 99;
        };
        editor.PropertyChanged += handler;
        try
        {
            command = editor.SaveCommand.ExecuteAsync(null);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            var saved = Assert.IsType<CategoryPresentationUpdateDto>(categories.SavedUpdate);
            Assert.False(armed);
            Assert.Equal(TransactionType.Expense, saved.TransactionType);
            Assert.Equal("food", saved.CanonicalKey);
            Assert.Equal("Original meals", saved.DisplayNameOverride);
            Assert.Equal(group, saved.GroupKey);
            Assert.Equal(icon, saved.IconKey);
            Assert.Equal(color, saved.ColorHex);
            Assert.Equal(nature, saved.Nature);
            Assert.True(saved.IsVisible);
            Assert.Equal(7, saved.SortOrder);
            Assert.Equal(new[] { "Lunch", "Dining" }, saved.SearchAliases);
        }
        catch (Exception error) { observation = error; }
        finally { editor.PropertyChanged -= handler; }
        await SettleCategoryCallbackTestAsync(editor, observation, null,
            categories.OriginalMutationTasks.Concat(new[] { command }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EditorMutation_HeldOriginalChildCannotPublishIntoReconfiguredVisit(bool reset, bool fail)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var categories = new FakeCategoryPresentationService
        {
            SaveCompletion = reset ? null : held,
            ResetCompletion = reset ? held : null,
        };
        var callbacks = 0;
        var editor = new CategoryPresentationEditorViewModel(categories,
            new FakeNavigationService(), new FallbackLocalizationService());
        editor.Configure(TransactionType.Expense, "food", embedded: true,
            onChanged: () => { callbacks++; return Task.CompletedTask; });
        await editor.OnNavigatedToAsync();
        if (reset) await editor.ResetCommand.ExecuteAsync(null);
        var income = await categories.GetCatalogAsync(TransactionType.Income);
        var nextCatalog = new TaskCompletionSource<CategoryPresentationCatalogDto>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new InvalidOperationException("original held category child");
        Task? command = null, nextVisit = null;
        Exception? observation = null;
        try
        {
            command = reset ? editor.ResetCommand.ExecuteAsync(null) : editor.SaveCommand.ExecuteAsync(null);
            Assert.Same(held.Task, Assert.Single(categories.OriginalMutationTasks));
            Assert.False(command.IsCompleted);
            editor.Configure(TransactionType.Income, "salary", embedded: true);
            categories.CatalogCompletion = nextCatalog;
            nextVisit = editor.OnNavigatedToAsync();
            if (fail) held.SetException(failure); else held.SetResult();
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal("salary", editor.CanonicalKey);
            Assert.True(editor.IsLoading);
            Assert.Empty(editor.StatusMessage);
            Assert.Equal(0, callbacks);
            if (fail) Assert.Same(failure, await Record.ExceptionAsync(() => held.Task));
            nextCatalog.SetResult(income);
            await nextVisit.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(editor.IsLoading);
        }
        catch (Exception error) { observation = error; }
        finally
        {
            held.TrySetResult();
            nextCatalog.TrySetResult(income);
        }
        await SettleCategoryCallbackTestAsync(editor, observation, fail ? failure : null,
            categories.OriginalMutationTasks.Concat(new[] { nextCatalog.Task, command, nextVisit }));
    }

    private static async Task SettleCategoryCallbackTestAsync(
        CategoryPresentationEditorViewModel editor, Exception? observation,
        Exception? expectedChildFailure, IEnumerable<Task?> tasks)
    {
        var failures = new List<Exception>();
        if (observation is not null) failures.Add(observation);
        Task? retirement = null;
        Exception? retirementFailure = null;
        try { retirement = editor.OnNavigatedFromAsync(); }
        catch (Exception error) { retirementFailure = error; }
        foreach (var task in tasks.Append(retirement).Where(task => task is not null).Distinct())
        {
            try { await task!; }
            catch (Exception error)
            {
                if (observation is null && ReferenceEquals(error, expectedChildFailure)) continue;
                if (!failures.Any(prior => ReferenceEquals(prior, error))) failures.Add(error);
            }
        }
        if (retirementFailure is not null) failures.Add(retirementFailure);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Category observation and ordered original cleanup.", failures);
    }

    private static IReadOnlyDictionary<string, string> ReadCategoryResources(string path)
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
            .Where(item => item.Key?.StartsWith("Category.", StringComparison.Ordinal) == true)
            .ToDictionary(item => item.Key!, item => item.Value, StringComparer.Ordinal);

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

    private sealed class FakeCategoryPresentationService : ICategoryPresentationService
    {
        public List<(TransactionType Type, string? Search, bool Hidden, string? Preserve)> Requests { get; } = [];
        public CategoryPresentationUpdateDto? SavedUpdate { get; private set; }
        public int ResetCount { get; private set; }
        public bool ItemVisible { get; init; } = true;
        public IReadOnlyList<string> SearchAliases { get; init; } = [];
        public List<Task> OriginalMutationTasks { get; } = [];
        public TaskCompletionSource? SaveCompletion { get; set; }
        public TaskCompletionSource? ResetCompletion { get; set; }
        public TaskCompletionSource<CategoryPresentationCatalogDto>? CatalogCompletion { get; set; }

        public Task<CategoryPresentationCatalogDto> GetCatalogAsync(
            TransactionType transactionType,
            string? searchText = null,
            bool includeHidden = false,
            string? preserveCanonicalKey = null,
            CancellationToken ct = default)
        {
            Requests.Add((transactionType, searchText, includeHidden, preserveCanonicalKey));
            var key = transactionType switch
            {
                TransactionType.Income => "salary",
                TransactionType.Transfer => "transfer",
                _ => "food",
            };
            var theme = CategoryThemeConfig.GetTheme(key);
            var group = CategoryPresentationPolicy.GetGroups(transactionType).First();
            var item = new CategoryPresentationItemDto(
                transactionType,
                key,
                theme.DisplayName,
                theme.DisplayName,
                group.Key,
                group.DisplayName,
                group.LocalizationKey,
                theme.IconKey,
                theme.GradientStart,
                ItemVisible,
                SpendingNature.Unspecified,
                SearchAliases,
                0,
                false);
            return CatalogCompletion?.Task ?? Task.FromResult(new CategoryPresentationCatalogDto(
                transactionType,
                ItemVisible ? 1 : 0,
                ItemVisible ? 0 : 1,
                [new CategoryPresentationGroupDto(
                    group.Key,
                    group.DisplayName,
                    group.LocalizationKey,
                    [item])]));
        }

        public Task SaveAsync(CategoryPresentationUpdateDto update, CancellationToken ct = default)
        {
            SavedUpdate = update;
            var original = SaveCompletion?.Task ?? Task.CompletedTask;
            OriginalMutationTasks.Add(original);
            return original;
        }

        public Task ResetAsync(
            TransactionType transactionType,
            string canonicalKey,
            CancellationToken ct = default)
        {
            ResetCount++;
            var original = ResetCompletion?.Task ?? Task.CompletedTask;
            OriginalMutationTasks.Add(original);
            return original;
        }

        public Task ResetAllAsync(CancellationToken ct = default)
        {
            ResetCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public bool CanGoBackValue { get; init; }
        public int GoBackCount { get; private set; }
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => CanGoBackValue;
        public bool CanHandleBackRequest => CanGoBackValue;
        public event Action<ViewModelBase>? CurrentViewChanged;
        public event Action<bool>? BackRequestAvailabilityChanged;

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
            => throw new NotSupportedException();

        public void NavigateTo<TViewModel>(Action<TViewModel> configure)
            where TViewModel : ViewModelBase
            => throw new NotSupportedException();

        public void NavigateTo(ViewModelBase viewModel)
            => CurrentViewChanged?.Invoke(viewModel);

        public bool TryHandleBackRequest() => TryGoBack();

        public bool TryGoBack()
        {
            if (!CanGoBackValue)
                return false;
            GoBackCount++;
            BackRequestAvailabilityChanged?.Invoke(false);
            return true;
        }

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
            => throw new NotSupportedException();
    }

    private sealed class FallbackLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged;
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) => LanguageChanged?.Invoke(language);
    }
}
