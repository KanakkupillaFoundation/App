namespace Kanakkupilla.UI.Services;

public enum AppLanguage
{
    English,
    Malayalam,
    Tamil,
    Hindi,
    Bengali,
    Telugu,
    Marathi,
    Kannada,
    Gujarati,
    Odia,
    Punjabi,
    Assamese
}

/// <summary>
/// Manages runtime language switching by swapping ResourceInclude dictionaries.
/// Mirrors the DynamicResource pattern used for theme switching.
/// </summary>
public interface ILocalizationService
{
    AppLanguage CurrentLanguage { get; }
    void SetLanguage(AppLanguage language);
    event Action<AppLanguage>? LanguageChanged;
}
