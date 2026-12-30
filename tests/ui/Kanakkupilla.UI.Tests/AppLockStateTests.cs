using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Tests;

public sealed class AppLockStateTests
{
    private readonly MutableTimeProvider _timeProvider = new(new DateTimeOffset(2026, 7, 17, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Configure_RequiresExplicitUnlockWhenPinLockIsEnabled()
    {
        var state = new AppLockState(_timeProvider);

        state.Configure(true);

        Assert.True(state.IsLockRequired);
        Assert.False(state.IsUnlocked);
    }

    [Fact]
    public void Unlock_ExpiresAfterFiveMinutesWithoutActivity()
    {
        var state = new AppLockState(_timeProvider);
        state.Configure(true);
        state.Unlock();

        _timeProvider.Advance(TimeSpan.FromMinutes(5));

        Assert.True(state.LockIfInactive());
        Assert.False(state.IsUnlocked);
    }

    [Fact]
    public void RecordUserActivity_RestartsInactivityWindow()
    {
        var state = new AppLockState(_timeProvider);
        state.Configure(true);
        state.Unlock();
        _timeProvider.Advance(TimeSpan.FromMinutes(4));

        state.RecordUserActivity();
        _timeProvider.Advance(TimeSpan.FromMinutes(4));

        Assert.False(state.LockIfInactive());
        Assert.True(state.IsUnlocked);
    }

    [Fact]
    public void ConfigureWithoutPin_DisablesLockRequirement()
    {
        var state = new AppLockState(_timeProvider);
        state.Configure(true);
        state.Lock();

        state.Configure(false);

        Assert.False(state.IsLockRequired);
        Assert.True(state.IsUnlocked);
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public MutableTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow += duration;
    }
}
