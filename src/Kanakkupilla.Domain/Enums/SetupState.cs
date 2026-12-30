namespace Kanakkupilla.Domain.Enums;

public enum SetupState
{
    NotStarted = 0,
    InProgress = 1,
    Completed = 2,
}

public enum SetupStep
{
    Profile = 0,
    Income = 1,
    Account = 2,
    RecurringExpense = 3,
    LoanEmi = 4,
    Subscription = 5,
    Goal = 6,
    HealthPreview = 7,
}

[Flags]
public enum SetupStepFlags
{
    None = 0,
    Profile = 1 << (int)SetupStep.Profile,
    Income = 1 << (int)SetupStep.Income,
    Account = 1 << (int)SetupStep.Account,
    RecurringExpense = 1 << (int)SetupStep.RecurringExpense,
    LoanEmi = 1 << (int)SetupStep.LoanEmi,
    Subscription = 1 << (int)SetupStep.Subscription,
    Goal = 1 << (int)SetupStep.Goal,
    HealthPreview = 1 << (int)SetupStep.HealthPreview,
    All = Profile | Income | Account | RecurringExpense | LoanEmi | Subscription | Goal | HealthPreview,
}
