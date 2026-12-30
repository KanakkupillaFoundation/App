using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class AppearancePreferenceServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 7, 19, 10, 30, 0, TimeSpan.Zero);
    private readonly Data.KanakkupillaDbContext _context = TestDbContextFactory.Create();
    private readonly TimeProvider _timeProvider = new FixedTimeProvider(Now);

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task FontScale_DefaultsThenPersistsNormalizedValue()
    {
        var repository = new UserRepository(_context, _timeProvider);
        var service = new FontScalePreferenceService(repository, _timeProvider);

        Assert.Equal(IFontScalePreferenceService.DefaultScale, await service.GetScaleAsync());

        await service.SetScaleAsync(1.26);

        var reloaded = new FontScalePreferenceService(repository, _timeProvider);
        Assert.Equal(1.3, await reloaded.GetScaleAsync());
        var user = Assert.Single(_context.Users);
        Assert.Equal(1.3, user.FontScale);
        Assert.Equal(Now.UtcDateTime, user.LastModifiedAtUtc);
    }

    [Fact]
    public async Task FontScale_RejectsValuesOutsideSupportedRange()
    {
        var service = new FontScalePreferenceService(
            new UserRepository(_context, _timeProvider),
            _timeProvider);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SetScaleAsync(double.NaN));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SetScaleAsync(double.PositiveInfinity));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SetScaleAsync(0.79));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SetScaleAsync(1.41));
        Assert.Empty(_context.Users);
    }

    [Fact]
    public async Task FontScale_CorruptPersistedValueFallsBackToDefault()
    {
        _context.Users.Add(new User
        {
            Id = Guid.NewGuid(),
            DisplayName = "Local user",
            FontScale = 4.0,
        });
        await _context.SaveChangesAsync();
        var service = new FontScalePreferenceService(
            new UserRepository(_context, _timeProvider),
            _timeProvider);

        Assert.Equal(IFontScalePreferenceService.DefaultScale, await service.GetScaleAsync());
    }

    [Fact]
    public async Task NavigationLayout_NormalizesPersistsAndReloads()
    {
        var repository = new UserRepository(_context, _timeProvider);
        var service = new NavigationPreferenceService(repository, _timeProvider);

        await service.SaveLayoutAsync([" REPORTS ", "reports", "unknown", "accounts"]);

        var reloaded = new NavigationPreferenceService(repository, _timeProvider);
        var layout = await reloaded.GetLayoutAsync();
        Assert.Equal(["reports", "accounts", "dashboard", "plan"], layout.SlotFeatureIds);
        Assert.Equal(
            "reports|accounts|dashboard|plan",
            (await repository.GetAsync())?.BottomNavigationLayout);
    }

    [Fact]
    public async Task PrivacyPresentation_DefaultsThenPersistsWithoutTouchingFinancialData()
    {
        var repository = new UserRepository(_context, _timeProvider);
        var service = new PrivacyPresentationPreferenceService(repository, _timeProvider);

        Assert.False(await service.GetAmountsHiddenAsync());

        await service.SetAmountsHiddenAsync(true);

        var reloaded = new PrivacyPresentationPreferenceService(repository, _timeProvider);
        Assert.True(await reloaded.GetAmountsHiddenAsync());
        var user = Assert.Single(_context.Users);
        Assert.True(user.AreAmountsHidden);
        Assert.Equal(Now.UtcDateTime, user.LastModifiedAtUtc);
        Assert.Empty(_context.Accounts);
        Assert.Empty(_context.Transactions);
    }

    [Fact]
    public async Task ResetPreferences_PreservesSecurityProfileAndFinancialSettings()
    {
        var repository = new UserRepository(_context, _timeProvider);
        var user = new User
        {
            Id = Guid.NewGuid(),
            DisplayName = "Private household",
            PreferredLanguage = "ta",
            ThemePreference = Kanakkupilla.Domain.Enums.ThemePreference.Dark,
            FontScale = 1.4,
            BottomNavigationLayout = "accounts|transactions|dashboard|reports",
            AreLocalNotificationsEnabled = true,
            AreAmountsHidden = true,
            HasCompletedSetup = true,
            IsPinEnabled = true,
            IsBiometricEnabled = true,
            PinHash = "argon2id-test-value",
        };
        await repository.AddAsync(user);
        var account = new Account
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = "Everyday account",
        };
        _context.Accounts.Add(account);
        _context.TransactionCaptureDefaults.Add(new TransactionCaptureDefault
        {
            UserId = user.Id,
            TransactionType = TransactionType.Expense,
            AccountId = account.Id,
            Category = "food",
            UpdatedAtUtc = Now.UtcDateTime,
        });
        _context.TransactionCaptureTemplates.Add(new TransactionCaptureTemplate
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = "Lunch",
            Amount = 250m,
            TransactionType = TransactionType.Expense,
            AccountId = account.Id,
            Category = "food",
            CreatedAtUtc = Now.UtcDateTime,
        });
        _context.CategoryPresentationPreferences.Add(new CategoryPresentationPreference
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TransactionType = TransactionType.Expense,
            CanonicalCategoryKey = "food",
            DisplayNameOverride = "Meals",
            GroupKey = "lifestyle",
            IconKey = "IconFood",
            ColorHex = "#D84315",
            IsVisible = true,
            SearchAliasesJson = "[]",
            CreatedAtUtc = Now.UtcDateTime,
            UpdatedAtUtc = Now.UtcDateTime,
        });
        await _context.SaveChangesAsync();
        var categoryPresentation = new CategoryPresentationService(
            _context,
            new CurrentUserProvider(repository),
            _timeProvider);
        var service = new UserPreferenceResetService(
            repository,
            new TransactionCaptureRepository(_context),
            _timeProvider,
            categoryPresentation);

        await service.ResetAsync();

        var reset = Assert.IsType<User>(await repository.GetAsync());
        Assert.Equal("en", reset.PreferredLanguage);
        Assert.Equal(Kanakkupilla.Domain.Enums.ThemePreference.System, reset.ThemePreference);
        Assert.Equal(1.0, reset.FontScale);
        Assert.Empty(reset.BottomNavigationLayout);
        Assert.False(reset.AreLocalNotificationsEnabled);
        Assert.False(reset.AreAmountsHidden);
        Assert.Equal("Private household", reset.DisplayName);
        Assert.True(reset.HasCompletedSetup);
        Assert.True(reset.IsPinEnabled);
        Assert.True(reset.IsBiometricEnabled);
        Assert.Equal("argon2id-test-value", reset.PinHash);
        Assert.Equal("Everyday account", Assert.Single(_context.Accounts).Name);
        Assert.Empty(_context.TransactionCaptureDefaults);
        Assert.Empty(_context.TransactionCaptureTemplates);
        Assert.Empty(_context.CategoryPresentationPreferences);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
