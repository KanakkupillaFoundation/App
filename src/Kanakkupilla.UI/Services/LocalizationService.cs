using Avalonia.Markup.Xaml.Styling;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Swaps string ResourceInclude dictionaries at runtime for language switching.
/// Uses DynamicResource in AXAML so text updates immediately without app restart.
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    private readonly ILogger<LocalizationService> _logger;
    private AppLanguage _currentLanguage = AppLanguage.English;
    private ResourceInclude? _currentDictionary;
    private bool _isFallingBack;

    public LocalizationService(ILogger<LocalizationService> logger)
    {
        _logger = logger;
    }

    private static readonly Dictionary<AppLanguage, Uri> LanguageUris = new()
    {
        [AppLanguage.English] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.en.axaml"),
        [AppLanguage.Malayalam] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.ml.axaml"),
        [AppLanguage.Tamil] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.ta.axaml"),
        [AppLanguage.Hindi] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.hi.axaml"),
        [AppLanguage.Bengali] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.bn.axaml"),
        [AppLanguage.Telugu] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.te.axaml"),
        [AppLanguage.Marathi] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.mr.axaml"),
        [AppLanguage.Kannada] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.kn.axaml"),
        [AppLanguage.Gujarati] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.gu.axaml"),
        [AppLanguage.Odia] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.or.axaml"),
        [AppLanguage.Punjabi] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.pa.axaml"),
        [AppLanguage.Assamese] = new Uri("avares://Kanakkupilla.UI/Strings/Strings.as.axaml"),
    };

    public AppLanguage CurrentLanguage => _currentLanguage;

    public event Action<AppLanguage>? LanguageChanged;

    public void SetLanguage(AppLanguage language)
    {
        // Guard: no-op if already set to this language
        if (language == _currentLanguage && _currentDictionary != null)
            return;

        if (Avalonia.Application.Current is not { } app)
            return;

        var mergedDictionaries = app.Resources.MergedDictionaries;

        // Remove the current string dictionary
        if (_currentDictionary != null)
        {
            mergedDictionaries.Remove(_currentDictionary);
            _currentDictionary = null;
        }

        // Load and add the new language dictionary
        if (LanguageUris.TryGetValue(language, out var uri))
        {
            try
            {
                _currentDictionary = new ResourceInclude((Uri?)null) { Source = uri };
                mergedDictionaries.Add(_currentDictionary);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load language {Language}", language);

                // Fall back to English if non-English language failed to load.
                // _isFallingBack prevents infinite recursion if English itself fails.
                if (language != AppLanguage.English && !_isFallingBack)
                {
                    _isFallingBack = true;
                    SetLanguage(AppLanguage.English);
                    _isFallingBack = false;
                    return;
                }
            }
        }

        _currentLanguage = language;

        // Only notify listeners if the dictionary was successfully loaded.
        // If English itself fails to load, _currentDictionary stays null and
        // listeners should not be told the language "changed" successfully.
        if (_currentDictionary != null)
            LanguageChanged?.Invoke(language);
    }
}
