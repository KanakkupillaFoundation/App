namespace Kanakkupilla.Domain.Enums;

public enum QuickStartStep
{
    BaseCurrency = 0,
    StartMethod = 1,
    AppLock = 2,
    Home = 3,
}

[Flags]
public enum QuickStartStepFlags
{
    None = 0,
    BaseCurrency = 1 << (int)QuickStartStep.BaseCurrency,
    StartMethod = 1 << (int)QuickStartStep.StartMethod,
    AppLock = 1 << (int)QuickStartStep.AppLock,
    Home = 1 << (int)QuickStartStep.Home,
    All = BaseCurrency | StartMethod | AppLock | Home,
}

public enum QuickStartMethod
{
    NotSelected = 0,
    Empty = 1,
    Import = 2,
    Restore = 3,
    ExistingLocalData = 4,
}
