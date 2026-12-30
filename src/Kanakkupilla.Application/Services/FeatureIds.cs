namespace Kanakkupilla.Application.Services;

public static class FeatureIds
{
    public const string Income = "income";
    public const string Subscriptions = "subscriptions";
    public const string Dashboard = "dashboard";
    public const string Emis = "emis";
    public const string More = "more";
    public const string Setup = "setup";
    public const string Customization = "customization";
    public const string Accounts = "accounts";
    public const string RecurringExpenses = "recurring-expenses";
    public const string RecurringInvestments = "recurring-investments";
    public const string RecurringSavings = "recurring-savings";
    public const string AccountFunding = "account-funding";
    public const string Reports = "reports";
    public const string Alerts = "alerts";
    public const string Settings = "settings";
    public const string Assistant = "assistant";
    public const string Plan = "plan";
    public const string Transactions = "transactions";
    public const string Budgets = "budgets";
    public const string Goals = "goals";
    public const string Assets = "assets";
    public const string Automation = "automation";
    public const string Categories = "categories";

    public static readonly IReadOnlySet<string> AllBottomAssignable = new HashSet<string>(StringComparer.Ordinal)
    {
        Income, Subscriptions, Dashboard, Emis, Accounts, RecurringExpenses, RecurringInvestments,
        RecurringSavings, AccountFunding, Reports, Alerts, Settings, Assistant, Plan, Setup, Customization,
        Transactions, Budgets, Goals, Assets, Automation, Categories,
    };

    public static string? MatchFeature(string text)
    {
        if (text.Contains("income", StringComparison.Ordinal) || text.Contains("salary", StringComparison.Ordinal)) return Income;
        if (text.Contains("subscription", StringComparison.Ordinal)) return Subscriptions;
        if (text.Contains("emi", StringComparison.Ordinal) || text.Contains("loan", StringComparison.Ordinal)) return Emis;
        if (text.Contains("dashboard", StringComparison.Ordinal) || text.Contains("home", StringComparison.Ordinal)) return Dashboard;
        if (text.Contains("account funding", StringComparison.Ordinal) || text.Contains("funding", StringComparison.Ordinal)) return AccountFunding;
        if (text.Contains("account", StringComparison.Ordinal)) return Accounts;
        if (text.Contains("investment", StringComparison.Ordinal)) return RecurringInvestments;
        if (text.Contains("saving", StringComparison.Ordinal)) return RecurringSavings;
        if (text.Contains("expense", StringComparison.Ordinal)) return RecurringExpenses;
        if (text.Contains("report", StringComparison.Ordinal) || text.Contains("export", StringComparison.Ordinal)) return Reports;
        if (text.Contains("transaction", StringComparison.Ordinal) || text.Contains("spending", StringComparison.Ordinal)) return Transactions;
        if (text.Contains("budget", StringComparison.Ordinal)) return Budgets;
        if (text.Contains("categor", StringComparison.Ordinal)) return Categories;
        if (text.Contains("goal", StringComparison.Ordinal)) return Goals;
        if (text.Contains("asset", StringComparison.Ordinal) ||
            text.Contains("net worth", StringComparison.Ordinal) ||
            text.Contains("balance sheet", StringComparison.Ordinal)) return Assets;
        if (text.Contains("automation", StringComparison.Ordinal) ||
            text.Contains("time reclaimed", StringComparison.Ordinal) ||
            text.Contains("cash flow rule", StringComparison.Ordinal)) return Automation;
        if (text.Contains("alert", StringComparison.Ordinal)) return Alerts;
        if (text.Contains("setting", StringComparison.Ordinal)) return Settings;
        if (text.Contains("setup", StringComparison.Ordinal)) return Setup;
        if (text.Contains("custom", StringComparison.Ordinal)) return Customization;
        if (text.Contains("assistant", StringComparison.Ordinal) ||
            text.Contains("helper", StringComparison.Ordinal) ||
            text.Contains("chat", StringComparison.Ordinal)) return Assistant;
        return null;
    }

    public static string ToDisplayName(string featureId) => featureId switch
    {
        Income => "Income",
        Subscriptions => "Subscriptions",
        Dashboard => "Dashboard",
        Emis => "EMIs",
        More => "More",
        Setup => "Setup",
        Customization => "Customization",
        Accounts => "Accounts",
        RecurringExpenses => "Recurring Expenses",
        RecurringInvestments => "Recurring Investments",
        RecurringSavings => "Recurring Savings",
        AccountFunding => "Account Funding",
        Reports => "Reports",
        Alerts => "Alerts",
        Settings => "Settings",
        Assistant => "Local Command Helper",
        Plan => "Plan",
        Transactions => "Transactions",
        Budgets => "Budgets",
        Goals => "Goals",
        Assets => "Assets & Net Worth",
        Automation => "Cash Flow Automation",
        Categories => "Categories",
        _ => featureId,
    };
}
