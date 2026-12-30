using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Services;

public sealed class FontScalePreferenceService : IFontScalePreferenceService
{
    private readonly IUserRepository _users;
    private readonly TimeProvider _timeProvider;

    public FontScalePreferenceService(IUserRepository users, TimeProvider timeProvider)
    {
        _users = users;
        _timeProvider = timeProvider;
    }

    public async Task<double> GetScaleAsync(CancellationToken ct = default)
    {
        var scale = (await _users.GetAsync(ct))?.FontScale
            ?? IFontScalePreferenceService.DefaultScale;
        return IsValid(scale) ? Normalize(scale) : IFontScalePreferenceService.DefaultScale;
    }

    public async Task SetScaleAsync(double scale, CancellationToken ct = default)
    {
        if (!IsValid(scale))
        {
            throw new ArgumentOutOfRangeException(
                nameof(scale),
                scale,
                $"Text size must be between {IFontScalePreferenceService.MinimumScale:0.0} and "
                + $"{IFontScalePreferenceService.MaximumScale:0.0}.");
        }

        var normalized = Normalize(scale);
        var user = await _users.GetAsync(ct);
        if (user is null)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            user = new User
            {
                Id = Guid.NewGuid(),
                DisplayName = "Local user",
                FontScale = normalized,
                CreatedAtUtc = now,
                LastModifiedAtUtc = now,
            };
            await _users.AddAsync(user, ct);
            return;
        }

        if (Math.Abs(user.FontScale - normalized) < 0.001)
            return;

        user.FontScale = normalized;
        user.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        await _users.UpdateAsync(user, ct);
    }

    private static bool IsValid(double scale)
        => double.IsFinite(scale)
           && scale >= IFontScalePreferenceService.MinimumScale
           && scale <= IFontScalePreferenceService.MaximumScale;

    private static double Normalize(double scale)
        => Math.Round(scale, 1, MidpointRounding.AwayFromZero);
}
