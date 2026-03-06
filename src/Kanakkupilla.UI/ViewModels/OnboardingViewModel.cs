using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Splash / loading screen — shows a single dynamic financial tip while the app initializes.
/// Remains visible for at least <see cref="MinimumDisplaySeconds"/> so the user can read the tip,
/// then auto-navigates to the Dashboard.
/// </summary>
public partial class OnboardingViewModel : ViewModelBase
{
    /// <summary>Minimum time (seconds) the splash screen stays visible.</summary>
    internal const int MinimumDisplaySeconds = 10;

    private readonly INavigationService _navigationService;
    private readonly IDailyTipService _dailyTipService;
    private readonly ILogger<OnboardingViewModel> _logger;
    private CancellationTokenSource? _navigationCts;
    private DispatcherTimer? _countdownTimer;

    public override string Title => "Welcome";

    [ObservableProperty]
    private TipCardViewModel? _currentTip;

    public OnboardingViewModel(
        INavigationService navigationService,
        IDailyTipService dailyTipService,
        ILogger<OnboardingViewModel> logger)
    {
        _navigationService = navigationService;
        _dailyTipService = dailyTipService;
        _logger = logger;
    }

    public override async Task OnNavigatedToAsync()
    {
        _navigationCts?.Cancel();
        _navigationCts = new CancellationTokenSource();
        var ct = _navigationCts.Token;

        var loadStart = DateTime.UtcNow;

        try
        {
            var tips = await _dailyTipService.GetTodaysTipsAsync(ct);
            ct.ThrowIfCancellationRequested();

            // Pick the first tip from today's set (one per launch)
            if (tips.Count == 0)
                throw new InvalidOperationException("No tips available in database.");

            CurrentTip = new TipCardViewModel(tips[0]);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Tip loading failed — showing fallback tip");

            // Single fallback tip so the splash always has content
            var literacy = CategoryThemeConfig.Categories["financial_literacy"];
            var fallback = new DailyTipDto(0, "financial_literacy", literacy.DisplayName,
                Res("Onboarding.FallbackTitle1", "Track Your Spending"),
                Res("Onboarding.FallbackContent1",
                    "Track your daily expenses for better savings. Small leaks can sink a great ship!"),
                literacy.GradientStart, literacy.GradientEnd, literacy.IconKey);

            CurrentTip = new TipCardViewModel(fallback);
        }
        // Enforce minimum display time so the user can read the tip
        var elapsed = DateTime.UtcNow - loadStart;
        var remaining = TimeSpan.FromSeconds(MinimumDisplaySeconds) - elapsed;

        if (remaining <= TimeSpan.Zero)
        {
            NavigateToDashboard();
        }
        else
        {
            _countdownTimer = new DispatcherTimer { Interval = remaining };
            _countdownTimer.Tick += (_, _) =>
            {
                _countdownTimer.Stop();
                NavigateToDashboard();
            };
            _countdownTimer.Start();
        }
    }

    public override Task OnNavigatedFromAsync()
    {
        _navigationCts?.Cancel();
        _countdownTimer?.Stop();
        _countdownTimer = null;
        return Task.CompletedTask;
    }

    private void NavigateToDashboard()
    {
        _navigationService.NavigateAndClear<DashboardViewModel>();
    }

    /// <summary>
    /// Reads a localized string from the current AXAML resource dictionary.
    /// Returns <paramref name="fallback"/> if the key is not found.
    /// </summary>
    private static string Res(string key, string fallback)
    {
        if (Avalonia.Application.Current?.TryFindResource(key, out var value) == true
            && value is string s)
        {
            return s;
        }
        return fallback;
    }
}
