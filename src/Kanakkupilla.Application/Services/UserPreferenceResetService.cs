using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

public sealed class UserPreferenceResetService : IUserPreferenceResetService
{
    private readonly IUserRepository _users;
    private readonly ITransactionCaptureRepository _transactionCapture;
    private readonly TimeProvider _timeProvider;
    private readonly ICategoryPresentationService? _categoryPresentation;

    public UserPreferenceResetService(
        IUserRepository users,
        ITransactionCaptureRepository transactionCapture,
        TimeProvider timeProvider,
        ICategoryPresentationService? categoryPresentation = null)
    {
        _users = users;
        _transactionCapture = transactionCapture;
        _timeProvider = timeProvider;
        _categoryPresentation = categoryPresentation;
    }

    public async Task ResetAsync(CancellationToken ct = default)
    {
        var user = await _users.GetAsync(ct);
        if (user is null)
            return;

        user.PreferredLanguage = "en";
        user.ThemePreference = ThemePreference.System;
        user.FontScale = IFontScalePreferenceService.DefaultScale;
        user.BottomNavigationLayout = string.Empty;
        user.AreLocalNotificationsEnabled = false;
        user.AreAmountsHidden = false;
        user.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        await _transactionCapture.ClearAsync(user.Id, ct);
        if (_categoryPresentation is not null)
            await _categoryPresentation.ResetAllAsync(ct);
        await _users.UpdateAsync(user, ct);
    }
}
