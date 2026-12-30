namespace Kanakkupilla.UI.Services;

public interface IAppLockState
{
    bool IsLockRequired { get; }
    bool IsUnlocked { get; }
    void Configure(bool isLockRequired);
    void Unlock();
    void Lock();
    void RecordUserActivity();
    bool LockIfInactive();
}

public sealed class AppLockState : IAppLockState
{
    private static readonly TimeSpan InactivityTimeout = TimeSpan.FromMinutes(5);

    private readonly object _sync = new();
    private readonly TimeProvider _timeProvider;
    private bool _isLockRequired;
    private bool _isUnlocked;
    private DateTimeOffset? _lastActivityAt;

    public AppLockState(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public bool IsLockRequired
    {
        get
        {
            lock (_sync)
                return _isLockRequired;
        }
    }

    public bool IsUnlocked
    {
        get
        {
            lock (_sync)
            {
                LockIfInactiveCore();
                return !_isLockRequired || _isUnlocked;
            }
        }
    }

    public void Configure(bool isLockRequired)
    {
        lock (_sync)
        {
            _isLockRequired = isLockRequired;
            if (!isLockRequired)
            {
                _isUnlocked = true;
                _lastActivityAt = null;
            }
            else if (!_isUnlocked)
            {
                _lastActivityAt = null;
            }
        }
    }

    public void Unlock()
    {
        lock (_sync)
        {
            _isUnlocked = true;
            _lastActivityAt = _timeProvider.GetUtcNow();
        }
    }

    public void Lock()
    {
        lock (_sync)
        {
            _isUnlocked = false;
            _lastActivityAt = null;
        }
    }

    public void RecordUserActivity()
    {
        lock (_sync)
        {
            if (_isLockRequired && _isUnlocked)
                _lastActivityAt = _timeProvider.GetUtcNow();
        }
    }

    public bool LockIfInactive()
    {
        lock (_sync)
            return LockIfInactiveCore();
    }

    private bool LockIfInactiveCore()
    {
        if (!_isLockRequired || !_isUnlocked || _lastActivityAt is null)
            return false;

        if (_timeProvider.GetUtcNow() - _lastActivityAt < InactivityTimeout)
            return false;

        _isUnlocked = false;
        _lastActivityAt = null;
        return true;
    }
}
