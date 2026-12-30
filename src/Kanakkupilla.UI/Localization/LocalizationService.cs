using AvaloniaApplication = Avalonia.Application;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Innvt.Framework.Core.Localization;
using Microsoft.Extensions.Logging;
using System.Globalization;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Owns the app's compiled string dictionaries and projects the same instances into
/// shared immutable catalogues. Persistence, culture, fonts and domain formatting stay host-owned.
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    private const string ApplicationNamespaceId = "kanakkupilla";
    // Host compatibility keys only. The common owner remains the sole wording authority.
    private static readonly IReadOnlyDictionary<string, string> CommonAliasKeys = new Dictionary<string, string>
    {
        ["Action.Back"] = "back",
        ["Common.Retry"] = "retry",
    };
    private const string ReferenceRevision = "kanakkupilla-embedded-strings-v1";
    private static readonly Uri GatewayUri = new("avares://Kanakkupilla.UI/Strings/Strings.gateway.en.axaml");
    private static readonly IReadOnlyDictionary<AppLanguage, string> LanguageCodes = new Dictionary<AppLanguage, string>
    {
        [AppLanguage.English] = "en",
        [AppLanguage.Malayalam] = "ml",
        [AppLanguage.Tamil] = "ta",
        [AppLanguage.Hindi] = "hi",
        [AppLanguage.Bengali] = "bn",
        [AppLanguage.Telugu] = "te",
        [AppLanguage.Marathi] = "mr",
        [AppLanguage.Kannada] = "kn",
        [AppLanguage.Gujarati] = "gu",
        [AppLanguage.Odia] = "or",
        [AppLanguage.Punjabi] = "pa",
        [AppLanguage.Assamese] = "as",
    };
    private readonly ILogger<LocalizationService> _logger;
    private readonly Func<AppLanguage, IResourceDictionary> _acquire;
    private readonly Func<IResourceDictionary, IResourceDictionary> _gateway;
    private AppLanguage _currentLanguage = AppLanguage.English;
    private IResourceDictionary? _publishedRoot;
    private IResourceDictionary? _english;
    private IResourceDictionary? _override;
    private IResourceDictionary? _aliases;
    private LocalizationComposition? _composition;
    private bool _busy;
    private bool _publishingResources;
    private (AppLanguage Language, AvaloniaApplication App, IResourceDictionary Root)? _pendingLanguage;

    public LocalizationService(ILogger<LocalizationService> logger)
        : this(logger, AcquireCompiledDictionary, FindGatewayDictionary) { }

    // A host acquisition seam for failure-source cases. The public production constructor
    // always uses the strict packaged URI registry and the gateway already owned by App.
    internal LocalizationService(ILogger<LocalizationService> logger,
        Func<AppLanguage, IResourceDictionary> acquire,
        Func<IResourceDictionary, IResourceDictionary> gateway)
    {
        _logger = logger;
        _acquire = acquire;
        _gateway = gateway;
    }

    public AppLanguage CurrentLanguage => _currentLanguage;
    public event Action<AppLanguage>? LanguageChanged;

    public string GetString(string key, string englishFallback)
    {
        // The tree retains existing host resource precedence. The committed composition
        // supplies namespace/provenance only for the same published string.
        var app = AvaloniaApplication.Current;
        if (app is not null && app.TryFindResource(key, out var value)
            && value is string text && !string.IsNullOrWhiteSpace(text))
        {
            if (!_publishingResources && ReferenceEquals(app.Resources, _publishedRoot)
                && _composition is { } composition)
            {
                var isCommon = CommonAliasKeys.TryGetValue(key, out var commonKey);
                var namespaceId = isCommon ? CommonLocalization.NamespaceId : ApplicationNamespaceId;
                var messageKey = isCommon ? commonKey! : key;
                if (composition.GetOriginal(namespaceId).Messages.ContainsKey(messageKey))
                {
                    var resolved = composition.Resolve(namespaceId, messageKey).Value;
                    if (resolved.IsAvailable && resolved.Text == text) return resolved.Text;
                }
            }
            return text;
        }
        return englishFallback;
    }

    public void SetLanguage(AppLanguage language)
    {
        if (!LanguageCodes.ContainsKey(language) || AvaloniaApplication.Current is not { } app) return;
        _pendingLanguage = (language, app, app.Resources);
        if (_busy) return; // Nested void calls request the latest valid choice; they do not claim application.
        _busy = true;
        try
        {
            while (_pendingLanguage is { } next)
            {
                _pendingLanguage = null;
                try { ApplyLanguage(next.Language, next.App, next.Root); }
                catch (Exception ex)
                {
                    _pendingLanguage = null; // A failed publication retires requests admitted during that attempt.
                    _logger.LogWarning(ex, "Failed to apply language {Language}", next.Language);
                }
            }
        }
        finally
        {
            _publishingResources = false;
            _busy = false;
            _pendingLanguage = null;
        }
    }

    private void ApplyLanguage(AppLanguage requested, AvaloniaApplication app, IResourceDictionary root)
    {
        bool IsCurrentRoot() => ReferenceEquals(AvaloniaApplication.Current, app) && ReferenceEquals(app.Resources, root);
        if (!IsCurrentRoot()) return;
        var sameRoot = ReferenceEquals(root, _publishedRoot);
        var previousEnglish = sameRoot ? _english : null;
        var previousOverride = sameRoot ? _override : null;
        var previousAliases = sameRoot ? _aliases : null;
        if (sameRoot && requested == _currentLanguage && _composition?.RequestedLanguageTag == LanguageCodes[requested]
            && previousEnglish is not null && previousAliases is not null
            && root.MergedDictionaries.Contains(previousEnglish)
            && root.MergedDictionaries.Contains(previousAliases)
            && (requested == AppLanguage.English || previousOverride is not null
                && root.MergedDictionaries.Contains(previousOverride))) return;

        // Acquire and validate all resources before altering the borrowed root.
        var english = previousEnglish ?? _acquire(AppLanguage.English);
        if (!IsCurrentRoot()) return;
        var original = BuildCatalog(AppLanguage.English, LocalizationOrigin.Original,
            ReadMessages(english).Concat(ReadMessages(_gateway(root))));
        if (!IsCurrentRoot()) return;
        IResourceDictionary? selected = null;
        LocalizationCatalog? translation = null;
        var applied = requested;
        if (requested != AppLanguage.English)
        {
            try
            {
                selected = _acquire(requested);
                if (!IsCurrentRoot()) return;
                translation = BuildCatalog(requested, LocalizationOrigin.HostSupplied, ReadMessages(selected));
                translation.ValidateTranslationKeys(original);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load language {Language}; using English resources", requested);
                selected = null;
                translation = null;
                applied = AppLanguage.English;
            }
        }
        if (!IsCurrentRoot()) return;
        var composition = new LocalizationComposition(ApplicationNamespaceId, original, LanguageCodes[requested],
            LocaleFormattingContext.FromCulture(LanguageCodes[requested], CultureInfo.CurrentCulture),
            applicationResources: translation is null ? [] : [translation]);
        var aliases = new ResourceDictionary();
        foreach (var alias in CommonAliasKeys)
        {
            var resolved = composition.Resolve(CommonLocalization.NamespaceId, alias.Value).Value;
            if (!resolved.IsAvailable) throw new InvalidOperationException("The common original alias is unavailable.");
            aliases.Add(alias.Key, resolved.Text);
        }
        var merged = root.MergedDictionaries;
        var englishWasPresent = merged.Contains(english);
        var overrideIndex = previousOverride is null ? -1 : merged.IndexOf(previousOverride);
        var aliasesIndex = previousAliases is null ? -1 : merged.IndexOf(previousAliases);
        _publishingResources = true;
        try
        {
            if (!englishWasPresent) merged.Add(english);
            if (!IsCurrentRoot()) return;
            // Keep the alias fallback immediately below its English app dictionary.
            // Existing later host dictionaries and direct resources retain precedence.
            var englishIndex = merged.IndexOf(english);
            if (englishIndex < 0) throw new InvalidOperationException("The English dictionary lost ownership.");
            merged.Insert(englishIndex, aliases);
            if (!IsCurrentRoot()) return;
            if (selected is not null) merged.Add(selected);
            if (!IsCurrentRoot()) return;
            if (previousOverride is not null) merged.Remove(previousOverride);
            if (!IsCurrentRoot()) return;
            if (previousAliases is not null) merged.Remove(previousAliases);
            if (!IsCurrentRoot()) return;
            if (!merged.Contains(english) || !merged.Contains(aliases)
                || selected is not null && !merged.Contains(selected))
                throw new InvalidOperationException("Language dictionaries lost ownership during publication.");
            _publishedRoot = root;
            _english = english;
            _override = selected;
            _aliases = aliases;
            _composition = composition;
            _currentLanguage = applied;
        }
        catch
        {
            // Recover only our own references, and never mutate a replacement root.
            if (IsCurrentRoot())
            {
                try
                {
                    if (selected is not null && !ReferenceEquals(selected, previousOverride)) merged.Remove(selected);
                    if (IsCurrentRoot()) merged.Remove(aliases);
                    if (IsCurrentRoot() && !englishWasPresent) merged.Remove(english);
                    // Restore the earlier alias position before the later app override.
                    if (IsCurrentRoot() && previousAliases is not null && aliasesIndex >= 0 && !merged.Contains(previousAliases))
                        merged.Insert(Math.Min(aliasesIndex, merged.Count), previousAliases);
                    if (IsCurrentRoot() && previousOverride is not null && overrideIndex >= 0 && !merged.Contains(previousOverride))
                        merged.Insert(Math.Min(overrideIndex, merged.Count), previousOverride);
                }
                catch (Exception ex)
                {
                    _publishedRoot = null;
                    _composition = null;
                    _logger.LogWarning(ex, "Language resource publication recovery failed");
                }
            }
            throw;
        }
        finally { _publishingResources = false; }
        if (!IsCurrentRoot()) return;
        // One observer's exception cannot strand a queued selection or prevent other observers.
        foreach (var observer in LanguageChanged?.GetInvocationList() ?? [])
        {
            if (!IsCurrentRoot()) break;
            try { ((Action<AppLanguage>)observer)(applied); }
            catch (Exception ex) { _logger.LogWarning(ex, "Language change observer failed"); }
        }
    }

    private static LocalizationCatalog BuildCatalog(AppLanguage language, LocalizationOrigin origin,
        IEnumerable<KeyValuePair<string, string>> messages)
        => new(new LocaleResourceMetadata(LanguageCodes[language], ReferenceRevision,
            $"kanakkupilla-embedded-{LanguageCodes[language]}", origin,
            LocalizationQuality.CommunityReviewPending, LocaleTextDirection.Unspecified), messages);

    private static IEnumerable<KeyValuePair<string, string>> ReadMessages(IResourceDictionary dictionary)
    {
        foreach (var pair in dictionary)
            if (pair.Key is string key && pair.Value is string value && !string.IsNullOrWhiteSpace(value))
                yield return new(key, value);
    }

    private static IResourceDictionary AcquireCompiledDictionary(AppLanguage language)
    {
        var code = LanguageCodes[language];
        return new ResourceInclude((Uri?)null)
        {
            Source = new Uri($"avares://Kanakkupilla.UI/Strings/Strings.{code}.axaml"),
        }.Loaded;
    }

    private static IResourceDictionary FindGatewayDictionary(IResourceDictionary root)
    {
        // Compiled XAML replaces ResourceInclude with its actual dictionary; runtime
        // includes retain Source. Both paths borrow the existing App instance.
        var candidates = root.MergedDictionaries.Select(provider => provider switch
        {
            IResourceDictionary dictionary => dictionary,
            ResourceInclude include when include.Source == GatewayUri => include.Loaded,
            _ => null,
        }).Where(dictionary => dictionary is not null && dictionary.ContainsKey("Gateway.Title")
            && dictionary.ContainsKey("Gateway.Loaded")
            && dictionary.Keys.All(key => key is string text && text.StartsWith("Gateway.", StringComparison.Ordinal)))
            .ToArray();
        return candidates.Length == 1 ? candidates[0]!
            : throw new InvalidOperationException("The single packaged gateway dictionary must already belong to App.");
    }
}
