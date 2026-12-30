using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Markup.Xaml.Styling;
using Innvt.Framework.Core.Localization;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Globalization;
using System.Reflection;
using AvaloniaApplication = Avalonia.Application;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class LocalizationServiceTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public Task BundledDictionariesAndSharedResolution_AgreeAcrossEverySupportedLanguage()
        => InApp(app =>
        {
            var gateway = new ResourceInclude((Uri?)null)
            { Source = new("avares://Kanakkupilla.UI/Strings/Strings.gateway.en.axaml") }.Loaded;
            app.Resources.MergedDictionaries.Add(gateway); // Actual compiled-instance route, not a second publisher.
            var service = new LocalizationService(NullLogger<LocalizationService>.Instance);
            var culture = CultureInfo.CurrentCulture;
            foreach (var language in Enum.GetValues<AppLanguage>())
            {
                service.SetLanguage(language);
                Assert.Equal(language, service.CurrentLanguage);
                foreach (var key in new[] { "Budget.Usage", "Goal.Progress.Format", "Gateway.Title" })
                {
                    Assert.True(app.TryFindResource(key, out var value));
                    Assert.Equal(Assert.IsType<string>(value), service.GetString(key, "missing"));
                }
                Assert.Equal("caller fallback", service.GetString("Not.Bundled", "caller fallback"));
                Assert.Same(culture, CultureInfo.CurrentCulture);
                Assert.Equal(LocalizationQuality.CommunityReviewPending, AppOriginal(service).Metadata.Quality);
            }
        });

    [Fact]
    public Task InvalidSelectionAndFailedEnglishAcquisition_DoNotPublishSuccessOrMutateResources()
        => InApp(app =>
        {
            var attempts = 0;
            var fail = true;
            var service = Create(_ =>
            {
                attempts++;
                if (fail) throw new IOException("pack unavailable");
                return English();
            });
            var changed = new List<AppLanguage>();
            service.LanguageChanged += changed.Add;
            service.SetLanguage((AppLanguage)12345);
            Assert.Equal(0, attempts);
            service.SetLanguage(AppLanguage.Tamil);
            Assert.Equal(1, attempts);
            Assert.Empty(changed);
            Assert.Empty(app.Resources.MergedDictionaries);
            Assert.Equal("caller", service.GetString("Hello", "caller"));
            fail = false;
            service.SetLanguage(AppLanguage.English);
            Assert.Equal([AppLanguage.English], changed);
            Assert.Equal("English", service.GetString("Hello", "caller"));
        });

    [Fact]
    public Task FailedTranslation_AppliesEnglishWithTruthfulRequestedAndFallbackProvenance()
        => InApp(app =>
        {
            var service = Create(language => language == AppLanguage.English
                ? English() : throw new IOException("translation unavailable"));
            var changed = new List<AppLanguage>();
            service.LanguageChanged += changed.Add;
            service.SetLanguage(AppLanguage.Hindi);
            Assert.Equal(AppLanguage.English, service.CurrentLanguage);
            Assert.Equal([AppLanguage.English], changed);
            var text = AppText(service, "Hello");
            Assert.Equal("hi", text.RequestedLanguageTag);
            Assert.Equal("en", text.ResolvedLanguageTag);
            Assert.Equal(LocalizationQuality.OriginalFallback, text.Quality);
            Assert.Equal("English", text.Text);
            Assert.True(app.TryFindResource("Hello", out var actual));
            Assert.Equal(text.Text, actual);
            service.SetLanguage(AppLanguage.English);
            Assert.Equal("en", Composition(service).RequestedLanguageTag);
        });

    [Fact]
    public Task PartialTranslation_PreservesAppliedLanguageAndPerKeyOriginalFallback()
        => InApp(app =>
        {
            var service = Create(language => language == AppLanguage.English ? English() : Translation(language));
            service.SetLanguage(AppLanguage.Hindi);
            Assert.Equal(AppLanguage.Hindi, service.CurrentLanguage);
            var original = AppText(service, "OriginalOnly");
            Assert.Equal(LocalizationQuality.OriginalFallback, original.Quality);
            Assert.Equal("hi", original.RequestedLanguageTag);
            Assert.Equal("en", original.ResolvedLanguageTag);
            Assert.Equal("English fallback", service.GetString("OriginalOnly", "caller"));
            Assert.True(app.TryFindResource("OriginalOnly", out var value));
            Assert.Equal(original.Text, value);
        });

    [Fact]
    public Task NestedChoiceAndThrowingObserver_LeaveLatestValidChoiceCongruentAndQueueReusable()
        => InApp(app =>
        {
            var service = Create(language => language == AppLanguage.English ? English() : Translation(language));
            var observations = new List<(AppLanguage Language, string Text, object? Resource)>();
            service.LanguageChanged += language =>
            {
                if (language == AppLanguage.Tamil)
                {
                    service.SetLanguage(AppLanguage.Hindi);
                    service.SetLanguage((AppLanguage)(-1)); // Invalid choice cannot displace the valid pending request.
                    throw new InvalidOperationException("observer failed");
                }
            };
            service.LanguageChanged += language =>
            {
                app.TryFindResource("Hello", out var value);
                observations.Add((language, service.GetString("Hello", "caller"), value));
            };
            service.SetLanguage(AppLanguage.Tamil);
            Assert.Equal([AppLanguage.Tamil, AppLanguage.Hindi], observations.Select(item => item.Language));
            Assert.All(observations, item => Assert.Equal(item.Text, item.Resource));
            Assert.Equal("Hindi", service.GetString("Hello", "caller"));
            Assert.Equal(AppLanguage.Hindi, service.CurrentLanguage);
            service.SetLanguage(AppLanguage.English);
            Assert.Equal("English", service.GetString("Hello", "caller"));
        });

    [Fact]
    public Task ResourceNotificationReentry_IsDeferredUntilTheCurrentPublicationCompletes()
        => InApp(app =>
        {
            LocalizationService service = null!;
            var english = English();
            var requested = false;
            ((IResourceProvider)english).OwnerChanged += (_, _) =>
            {
                if (requested) return;
                requested = true;
                service.SetLanguage(AppLanguage.Hindi);
            };
            service = Create(language => language == AppLanguage.English ? english : Translation(language));
            var changed = new List<AppLanguage>();
            service.LanguageChanged += changed.Add;
            service.SetLanguage(AppLanguage.English);
            Assert.Equal([AppLanguage.English, AppLanguage.Hindi], changed);
            Assert.Equal(AppLanguage.Hindi, service.CurrentLanguage);
            Assert.Equal("Hindi", service.GetString("Hello", "caller"));
            Assert.True(app.TryFindResource("Hello", out var value));
            Assert.Equal("Hindi", value);
        });

    [Fact]
    public Task ReplacementRoot_RejectsQueuedOldRootSelectionAndPermitsAFreshExplicitRequest()
        => InApp(app =>
        {
            LocalizationService service = null!;
            var replacement = new ResourceDictionary();
            replacement.MergedDictionaries.Add(new ResourceDictionary { ["Hello"] = "replacement" });
            var first = true;
            service = Create(language =>
            {
                if (language != AppLanguage.English) return Translation(language);
                var dictionary = English();
                if (first)
                {
                    first = false;
                    var replaced = false;
                    ((IResourceProvider)dictionary).OwnerChanged += (_, _) =>
                    {
                        if (replaced) return;
                        replaced = true;
                        service.SetLanguage(AppLanguage.Hindi); // Bound to the old root.
                        app.Resources = replacement;
                    };
                }
                return dictionary;
            });
            var changed = new List<AppLanguage>();
            service.LanguageChanged += changed.Add;
            service.SetLanguage(AppLanguage.English);
            Assert.Empty(changed);
            Assert.Single(replacement.MergedDictionaries);
            Assert.Equal("replacement", service.GetString("Hello", "caller"));
            service.SetLanguage(AppLanguage.Tamil); // New request explicitly observes the new root.
            Assert.Equal([AppLanguage.Tamil], changed);
            Assert.Equal("Tamil", service.GetString("Hello", "caller"));
        });

    [Fact]
    public Task ThrowingResourceOwnerNotification_RecoversOnlyItsOwnAddedDictionaryAndClearsBusyState()
        => InApp(app =>
        {
            var first = true;
            var service = Create(_ =>
            {
                var dictionary = English();
                if (first)
                {
                    first = false;
                    var failed = false;
                    ((IResourceProvider)dictionary).OwnerChanged += (_, _) =>
                    {
                        if (failed) return;
                        failed = true;
                        throw new InvalidOperationException("owner notification failed");
                    };
                }
                return dictionary;
            });
            var changed = new List<AppLanguage>();
            service.LanguageChanged += changed.Add;
            service.SetLanguage(AppLanguage.English);
            Assert.Empty(changed);
            Assert.Empty(app.Resources.MergedDictionaries);
            service.SetLanguage(AppLanguage.English);
            Assert.Equal([AppLanguage.English], changed);
            Assert.Equal("English", service.GetString("Hello", "caller"));
        });

    [Fact]
    public Task BundledCommonAliases_UseOriginalNamespaceAndTruthfulEnglishFallbackForEveryLanguage()
        => InApp(app =>
        {
            var gateway = new ResourceInclude((Uri?)null)
            { Source = new("avares://Kanakkupilla.UI/Strings/Strings.gateway.en.axaml") }.Loaded;
            app.Resources.MergedDictionaries.Add(gateway);
            var service = new LocalizationService(NullLogger<LocalizationService>.Instance);
            foreach (var language in Enum.GetValues<AppLanguage>())
            {
                service.SetLanguage(language);
                var composition = Composition(service);
                Assert.Equal("kanakkupilla", composition.ApplicationNamespaceId);
                Assert.NotEqual(composition.ApplicationNamespaceId, composition.CommonNamespaceId);
                Assert.False(AppOriginal(service).Messages.ContainsKey("Action.Back"));
                Assert.False(AppOriginal(service).Messages.ContainsKey("Common.Retry"));
                foreach (var (alias, commonKey, expected) in new[]
                    { ("Action.Back", "back", "Back"), ("Common.Retry", "retry", "Retry") })
                {
                    var scoped = composition.Resolve(CommonLocalization.NamespaceId, commonKey);
                    Assert.Equal(CommonLocalization.NamespaceId, scoped.NamespaceId);
                    Assert.Equal(LocalizationOrigin.Original, scoped.OriginalMetadata.Origin);
                    Assert.Equal(LocalizationQuality.CommunityReviewPending, scoped.OriginalMetadata.Quality);
                    Assert.Equal("en", scoped.Value.ResolvedLanguageTag);
                    Assert.Equal(language == AppLanguage.English
                        ? LocalizationQuality.CommunityReviewPending : LocalizationQuality.OriginalFallback,
                        scoped.Value.Quality);
                    Assert.True(app.TryFindResource(alias, out var value));
                    Assert.Equal(expected, value);
                    Assert.Equal(expected, service.GetString(alias, "missing"));
                    Assert.False(composition.Resolve(composition.ApplicationNamespaceId, commonKey).Value.IsAvailable);
                }
                Assert.Throws<ArgumentException>(() => composition.Resolve("another.application", "back"));
            }
        });

    [Fact]
    public Task CommonAliases_ReachBoundControlsAcrossResourceNotificationReentry()
        => InApp(app =>
        {
            LocalizationService service = null!;
            var english = English();
            var queued = false;
            ((IResourceProvider)english).OwnerChanged += (_, _) =>
            {
                if (queued) return;
                queued = true;
                service.SetLanguage(AppLanguage.Hindi);
            };
            service = Create(language => language == AppLanguage.English ? english : Translation(language));
            var back = new Button();
            var retry = new Button();
            using var backBinding = back.Bind(ContentControl.ContentProperty, new DynamicResourceExtension("Action.Back"));
            using var retryBinding = retry.Bind(ContentControl.ContentProperty, new DynamicResourceExtension("Common.Retry"));
            var window = new Window { Content = new StackPanel { Children = { back, retry } } };
            var observations = new List<(AppLanguage Language, object? Back, object? Retry, string HostText, string ScopedText)>();
            service.LanguageChanged += language => observations.Add((language, back.Content, retry.Content,
                service.GetString("Hello", "missing"), AppText(service, "Hello").Text));
            window.Show();
            try
            {
                service.SetLanguage(AppLanguage.English);
                Assert.Equal([AppLanguage.English, AppLanguage.Hindi], observations.Select(item => item.Language));
                Assert.All(observations, item =>
                {
                    Assert.Equal("Back", item.Back);
                    Assert.Equal("Retry", item.Retry);
                    Assert.Equal(item.HostText, item.ScopedText);
                });
                Assert.Equal("hi", Composition(service).RequestedLanguageTag);
                Assert.Equal("Back", back.Content);
                Assert.Equal("Retry", retry.Content);
            }
            finally { window.Close(); }
        });

    [Fact]
    public Task UnrelatedHostOverrides_KeepTheirPrecedenceAcrossAliasReplacement()
        => InApp(app =>
        {
            var service = Create(language => language == AppLanguage.English ? English() : Translation(language));
            service.SetLanguage(AppLanguage.English);
            var foreign = new ResourceDictionary
            {
                ["Action.Back"] = "Host Back",
                ["Common.Retry"] = "Host Retry",
                ["Theme.Marker"] = "host palette",
            };
            app.Resources.MergedDictionaries.Add(foreign);
            service.SetLanguage(AppLanguage.Hindi);
            Assert.Contains(foreign, app.Resources.MergedDictionaries);
            Assert.Equal("Host Back", service.GetString("Action.Back", "missing"));
            Assert.Equal("Host Retry", service.GetString("Common.Retry", "missing"));
            Assert.Equal("host palette", service.GetString("Theme.Marker", "missing"));
            Assert.Equal("Back", Composition(service).Resolve(CommonLocalization.NamespaceId, "back").Value.Text);
            Assert.Equal("Hindi", service.GetString("Hello", "missing"));
            app.Resources["Common.Retry"] = "Direct Retry";
            service.SetLanguage(AppLanguage.Tamil);
            Assert.Equal("Host Back", service.GetString("Action.Back", "missing"));
            Assert.Equal("Direct Retry", service.GetString("Common.Retry", "missing"));
        });

    [Fact]
    public Task AppNavigationAndDistinctTranslatedLoadingContexts_RemainApplicationScoped()
        => InApp(app =>
        {
            var gateway = new ResourceInclude((Uri?)null)
            { Source = new("avares://Kanakkupilla.UI/Strings/Strings.gateway.en.axaml") }.Loaded;
            app.Resources.MergedDictionaries.Add(gateway);
            var service = new LocalizationService(NullLogger<LocalizationService>.Instance);
            foreach (var language in new[] { AppLanguage.Tamil, AppLanguage.Odia, AppLanguage.Assamese })
            {
                service.SetLanguage(language);
                Assert.Equal("Main navigation", service.GetString("Nav.Region", "missing"));
                Assert.Equal("Current destination", service.GetString("Nav.Current", "missing"));
                Assert.NotEqual(service.GetString("Budget.History.Loading", "missing"),
                    service.GetString("Goal.Details.Loading", "missing"));
                var composition = Composition(service);
                Assert.Equal("Navigation", composition.Resolve(CommonLocalization.NamespaceId, "navigation-region").Value.Text);
                Assert.Equal("Current item", composition.Resolve(CommonLocalization.NamespaceId, "current-item").Value.Text);
                Assert.Equal("Loading", composition.Resolve(CommonLocalization.NamespaceId, "loading").Value.Text);
                Assert.Equal("Loading", AppOriginal(service).Messages["Budget.History.Loading"]);
                Assert.Equal("Loading", AppOriginal(service).Messages["Goal.Details.Loading"]);
                Assert.Equal(service.GetString("Budget.History.Loading", "missing"), AppText(service, "Budget.History.Loading").Text);
            }
        });

    [Fact]
    public Task CompositionFormatting_ClonesHostCultureWithoutRewritingFinanceTemplatesOrGlobalCulture()
        => InApp(app =>
        {
            var gateway = new ResourceInclude((Uri?)null)
            { Source = new("avares://Kanakkupilla.UI/Strings/Strings.gateway.en.axaml") }.Loaded;
            app.Resources.MergedDictionaries.Add(gateway);
            var previous = CultureInfo.CurrentCulture;
            var uiCulture = CultureInfo.CurrentUICulture;
            var hostCulture = (CultureInfo)CultureInfo.GetCultureInfo("fr-FR").Clone();
            CultureInfo.CurrentCulture = hostCulture;
            try
            {
                var service = new LocalizationService(NullLogger<LocalizationService>.Instance);
                service.SetLanguage(AppLanguage.Tamil);
                var formatting = Composition(service).Formatting;
                Assert.Same(hostCulture, CultureInfo.CurrentCulture);
                Assert.Same(uiCulture, CultureInfo.CurrentUICulture);
                Assert.Equal("ta", formatting.RequestedLanguageTag);
                Assert.Equal("fr-FR", formatting.ResolvedCultureName);
                Assert.NotSame(hostCulture, formatting.Culture);
                Assert.True(formatting.Culture.IsReadOnly);
                var capturedSeparator = formatting.Culture.NumberFormat.NumberDecimalSeparator;
                hostCulture.NumberFormat.NumberDecimalSeparator = ";";
                Assert.Equal(capturedSeparator, formatting.Culture.NumberFormat.NumberDecimalSeparator);
                var template = service.GetString("Goal.Progress.Format", "missing");
                Assert.Contains("{0:P0}", template);
                Assert.Equal(template, AppText(service, "Goal.Progress.Format").Text);
                Assert.True(app.TryFindResource("Goal.Progress.Format", out var value));
                Assert.Equal(template, value);
            }
            finally { CultureInfo.CurrentCulture = previous; }
        });

    [Fact]
    public Task ThrowingOldAliasRemoval_RestoresOwnedReferencesAndKeepsTheQueueReusable()
        => InApp(app =>
        {
            var service = Create(language => language == AppLanguage.English ? English() : Translation(language));
            service.SetLanguage(AppLanguage.English);
            var aliases = Assert.IsAssignableFrom<IResourceDictionary>(typeof(LocalizationService)
                .GetField("_aliases", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(service));
            var failed = false;
            ((IResourceProvider)aliases).OwnerChanged += (_, _) =>
            {
                if (failed) return;
                failed = true;
                throw new InvalidOperationException("old alias removal notification failed");
            };
            var changes = new List<AppLanguage>();
            service.LanguageChanged += changes.Add;
            var foreign = new ResourceDictionary { ["Theme.Marker"] = "kept" };
            app.Resources.MergedDictionaries.Add(foreign);
            service.SetLanguage(AppLanguage.Hindi);
            Assert.Empty(changes);
            Assert.Equal(AppLanguage.English, service.CurrentLanguage);
            Assert.Contains(aliases, app.Resources.MergedDictionaries);
            Assert.Contains(foreign, app.Resources.MergedDictionaries);
            Assert.Equal("English", service.GetString("Hello", "missing"));
            Assert.Equal("Back", service.GetString("Action.Back", "missing"));
            Assert.Equal("en", Composition(service).RequestedLanguageTag);
            service.SetLanguage(AppLanguage.Tamil);
            Assert.Equal([AppLanguage.Tamil], changes);
            Assert.Equal("Tamil", service.GetString("Hello", "missing"));
            Assert.Equal("Retry", service.GetString("Common.Retry", "missing"));
        });

    private static LocalizationService Create(Func<AppLanguage, IResourceDictionary> acquire)
    {
        var constructor = typeof(LocalizationService).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null, [typeof(ILogger<LocalizationService>), typeof(Func<AppLanguage, IResourceDictionary>),
                typeof(Func<IResourceDictionary, IResourceDictionary>)], modifiers: null)!;
        return (LocalizationService)constructor.Invoke([NullLogger<LocalizationService>.Instance, acquire,
            (Func<IResourceDictionary, IResourceDictionary>)(_ => new ResourceDictionary { ["Gateway.Title"] = "Gateway" })]);
    }

    private static LocalizationComposition Composition(LocalizationService service)
        => Assert.IsType<LocalizationComposition>(typeof(LocalizationService).GetField("_composition",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(service));

    private static LocalizationCatalog AppOriginal(LocalizationService service)
        => Composition(service).GetOriginal(Composition(service).ApplicationNamespaceId);

    private static LocalizedText AppText(LocalizationService service, string key)
        => Composition(service).Resolve(Composition(service).ApplicationNamespaceId, key).Value;

    private static ResourceDictionary English() => new()
    {
        ["Hello"] = "English",
        ["OriginalOnly"] = "English fallback",
    };

    private static ResourceDictionary Translation(AppLanguage language) => new() { ["Hello"] = language.ToString() };

    private static async Task InApp(Action<AvaloniaApplication> verify)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(LocalizationServiceTests));
        await session.Dispatch(() =>
        {
            var app = AvaloniaApplication.Current!;
            var previous = app.Resources;
            app.Resources = new ResourceDictionary();
            try { verify(app); }
            finally { app.Resources = previous; }
        }, CancellationToken.None);
    }
}
