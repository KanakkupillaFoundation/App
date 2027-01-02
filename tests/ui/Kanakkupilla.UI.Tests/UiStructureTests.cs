namespace Kanakkupilla.UI.Tests;

using Kanakkupilla.UI.Services;
using System.Text.RegularExpressions;
using System.Xml.Linq;

public sealed class UiStructureTests
{
    [Fact]
    public void PlanGoalRevisions_KeepCreationFieldsReadOnlyAndTargetFieldsEditable()
    {
        var path = Path.Combine(FindRepositoryRoot(), "src", "Kanakkupilla.UI", "Features", "Plans", "PlanView.axaml");
        var document = XDocument.Load(path);
        var inputs = document.Descendants().Where(element => element.Name.LocalName == "TextBox").ToArray();
        foreach (var field in new[] { "GoalName", "GoalManualSavedAmountText" })
        {
            var input = Assert.Single(inputs, element => element.Attribute("Text")?.Value == $"{{Binding {field}}}");
            Assert.Equal("{Binding !IsGoalEditing}", input.Attribute("IsEnabled")?.Value);
        }
        var target = Assert.Single(inputs, element => element.Attribute("Text")?.Value == "{Binding GoalTargetAmountText}");
        Assert.Null(target.Attribute("IsEnabled"));
        Assert.Contains(document.Descendants(), element => element.Attribute("Text")?.Value == "{DynamicResource Goal.Immutable.Help}");
    }

    [Fact]
    public void Shared_ui_contains_expected_resource_groups()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");

        Assert.True(Directory.Exists(Path.Combine(uiRoot, "Views")));
        Assert.True(Directory.Exists(Path.Combine(uiRoot, "Features")));
        Assert.True(Directory.Exists(Path.Combine(uiRoot, "Shell")));
        Assert.True(Directory.Exists(Path.Combine(uiRoot, "Presentation")));
        Assert.True(Directory.Exists(Path.Combine(uiRoot, "Localization")));
        Assert.True(File.Exists(Path.Combine(uiRoot, "Views", "MainView.axaml")));
        var legacyModels = Path.Combine(uiRoot, "ViewModels");
        if (Directory.Exists(legacyModels))
            Assert.Empty(Directory.EnumerateFiles(legacyModels, "*.cs", SearchOption.AllDirectories));
        Assert.True(Directory.Exists(Path.Combine(uiRoot, "Styles")));
        Assert.True(File.Exists(Path.Combine(uiRoot, "App.axaml")));

        foreach (var listViewName in new[] { "BudgetListView.axaml", "GoalListView.axaml" })
        {
            var listView = File.ReadAllText(ViewSourcePath(uiRoot, listViewName));
            Assert.Contains("<ItemsControl.ItemTemplate>", listView);
            Assert.Contains("<ProgressBar", listView);
            Assert.DoesNotContain("templates will be added", listView, StringComparison.OrdinalIgnoreCase);
        }

        var budgetListView = File.ReadAllText(
            Path.Combine(uiRoot, "Features", "Budgets", "BudgetListView.axaml"));
        Assert.Contains("ElapsedProgressValue", budgetListView);
        Assert.Contains("FormattedPreviousSpent", budgetListView);
        Assert.Contains("PreviousComparisonLabel", budgetListView);
        Assert.Contains("CurrentEvidenceCommand", budgetListView);
        Assert.Contains("PreviousEvidenceCommand", budgetListView);
        Assert.DoesNotContain("ItemHeight=\"54\"", budgetListView);
        Assert.Contains("Text=\"{DynamicResource Budget.Limit}\"", budgetListView);

        var categoryListView = File.ReadAllText(
            Path.Combine(uiRoot, "Features", "Categories", "CategoryPresentationView.axaml"));
        Assert.Contains("x:Name=\"HeaderGrid\"", categoryListView);
        Assert.Contains("x:Name=\"RefreshButton\"", categoryListView);

        var categoryListCode = File.ReadAllText(
            Path.Combine(uiRoot, "Features", "Categories", "CategoryPresentationView.axaml.cs"));
        Assert.Contains("CompactHeaderWidth", categoryListCode);
        Assert.Contains("Grid.SetRow(RefreshButton", categoryListCode);

        var goalEditorView = File.ReadAllText(
            Path.Combine(uiRoot, "Features", "Goals", "AddEditGoalView.axaml"));
        Assert.Contains("ItemsSource=\"{Binding Templates}\"", goalEditorView);
        Assert.Contains("SelectedItem=\"{Binding SelectedTemplate}\"", goalEditorView);
        Assert.Contains("IconKey=\"{Binding DisplayIconKey}\"", goalEditorView);

        var goalListView = File.ReadAllText(
            Path.Combine(uiRoot, "Features", "Goals", "GoalListView.axaml"));
        Assert.Contains("RequiredDailyLabel", goalListView);
        Assert.Contains("RequiredMonthlyLabel", goalListView);
        Assert.Contains("SourceIncludedLabel", goalListView);
        Assert.Contains("SourceExcludedLabel", goalListView);
        Assert.Contains("MethodLabel", goalListView);

        var categoryEditorView = File.ReadAllText(
            Path.Combine(uiRoot, "Features", "Categories", "CategoryPresentationEditorView.axaml"));
        Assert.Contains("ShowButtonSpinner=\"False\"", categoryEditorView);
        Assert.Contains(
            "AutomationProperties.Name=\"{DynamicResource Category.Editor.Order}\"",
            categoryEditorView);
        Assert.Contains("x:Name=\"EditorScrollViewer\"", categoryEditorView);

        var categoryEditorCode = File.ReadAllText(
            Path.Combine(uiRoot, "Features", "Categories", "CategoryPresentationEditorView.axaml.cs"));
        Assert.Contains("EditorScrollViewer.ScrollToHome", categoryEditorCode);
        Assert.Contains("DataContextChanged +=", categoryEditorCode);

        var commandHelperView = File.ReadAllText(Path.Combine(uiRoot, "Features", "LocalAssistant", "LocalAssistantView.axaml"));
        Assert.Contains("<chat:ChatView", commandHelperView);
        Assert.Contains("Presentation=\"{Binding}\"", commandHelperView);
        var commandHelperCode = File.ReadAllText(Path.Combine(uiRoot, "Features", "LocalAssistant", "LocalAssistantView.axaml.cs"));
        Assert.Contains("Localize(owner, \"Helper.Title\", \"Local Command Helper\")", commandHelperCode);
        Assert.DoesNotContain("StartVoiceCommand", commandHelperView);
        Assert.DoesNotContain("speech-to-text", commandHelperView, StringComparison.OrdinalIgnoreCase);

        var automationView = File.ReadAllText(
            Path.Combine(uiRoot, "Features", "Automation", "CashFlowAutomationView.axaml"));
        Assert.Contains("Confirmation-only local suggestions", automationView);
        Assert.Contains("never moves money", automationView);
        Assert.Contains("TimeFormulaText", automationView);
        Assert.Contains("Eight minutes is a visible product estimate", automationView);
        Assert.Contains("AutomationProperties.Name=\"Confirm cash flow suggestion\"", automationView);
        Assert.Contains("AutomationProperties.Name=\"Undo latest confirmed cash flow occurrence\"", automationView);
    }

    [Fact]
    public void Responsive_layout_contract_covers_phone_tablet_and_desktop_shells()
    {
        var root = FindRepositoryRoot();

        var responsiveRules = File.ReadAllText(Path.Combine(root, "docs", "design", "responsive-ui.md"));
        Assert.Contains("Phone: single-column", responsiveRules);
        Assert.Contains("Tablet/iPad: split views", responsiveRules);
        Assert.Contains("Desktop: resizable windows", responsiveRules);
        Assert.Contains("Do not fork feature workflows per platform", responsiveRules);

        var platformMatrix = File.ReadAllText(Path.Combine(root, "docs", "platforms", "support-matrix.md"));
        Assert.Contains("Android 12 / API 31", platformMatrix);
        Assert.Contains("iOS 18", platformMatrix);
        Assert.Contains("iPadOS 18", platformMatrix);
        Assert.Contains("Windows 10 22H2", platformMatrix);
        Assert.Contains("macOS 14 Sonoma", platformMatrix);

        var appSource = File.ReadAllText(Path.Combine(root, "src", "Kanakkupilla.UI", "App.axaml.cs"));
        Assert.Contains("ISingleViewApplicationLifetime", appSource);
        Assert.Contains("IClassicDesktopStyleApplicationLifetime", appSource);
        Assert.Contains("ApplyDesktopWindowDefaults", appSource);
        Assert.Contains("minWidth: 390", appSource);
        Assert.Contains("DefaultTilingSafeMinHeight", appSource);
        Assert.Contains("defaultWidth: 1200", appSource);
        Assert.Contains("defaultHeight: 820", appSource);
        Assert.DoesNotContain("MinHeight = 720", appSource, StringComparison.Ordinal);

        var mainView = File.ReadAllText(Path.Combine(root, "src", "Kanakkupilla.UI", "Views", "MainView.axaml"));
        Assert.Contains("d:DesignWidth=\"375\"", mainView);
        Assert.Contains("Content=\"{Binding CurrentPage}\"", mainView);
        Assert.Contains("Classes.back-navigation=\"{Binding CanGoBack}\"", mainView);
        Assert.Contains("IsVisible=\"{Binding CanGoBack}\"", mainView);
        Assert.Contains("Command=\"{Binding GoBackCommand}\"", mainView);
        Assert.Contains("AutomationProperties.Name=\"{DynamicResource Action.Back}\"", mainView);

        var dashboardView = File.ReadAllText(Path.Combine(root, "src", "Kanakkupilla.UI", "Shell", "DashboardView.axaml"));
        Assert.Contains("x:Name=\"SpatialShell\"", dashboardView);
        Assert.Contains("AppName=\"Kanakkupilla\"", dashboardView);
        Assert.Contains("PrimaryNavHeader=\"WORKSPACE\"", dashboardView);
        Assert.Contains("CollectionsTitle=\"ACCOUNTS\"", dashboardView);

        var dashboardDocument = XDocument.Parse(dashboardView);
        var spatialShell = Assert.Single(dashboardDocument.Descendants(),
            element => element.Name.LocalName == "InnvtSpatialShell");
        Assert.Equal("{Binding ActiveSpatialNavId, Mode=OneWay}", spatialShell.Attribute("ActiveNavId")?.Value);
        Assert.Equal("{Binding SpatialPrimaryNavItems}", spatialShell.Attribute("PrimaryNavItems")?.Value);
        Assert.Equal("{Binding SpatialCollectionItems}", spatialShell.Attribute("CollectionItems")?.Value);
        var activeContent = Assert.Single(dashboardDocument.Descendants(),
            element => element.Name.LocalName == "ContentControl");
        Assert.Equal("{Binding ActiveTab}", activeContent.Attribute("Content")?.Value);
        Assert.Equal("{StaticResource DashboardPrimaryTemplate}", activeContent.Attribute("ContentTemplate")?.Value);

        var appStyles = File.ReadAllText(Path.Combine(root, "src", "Kanakkupilla.UI", "Styles", "AppStyles.axaml"));
        Assert.Contains("Button.PrimaryButton", appStyles);
        Assert.Contains("<Setter Property=\"CornerRadius\" Value=\"8\" />", appStyles);
    }

    [Fact]
    public void Account_workspace_hides_unbound_detail_controls_in_expanded_empty_state()
    {
        var root = FindRepositoryRoot();
        var view = File.ReadAllText(Path.Combine(
            root,
            "src",
            "Kanakkupilla.UI",
            "Features", "Accounts",
            "AccountListView.axaml"));

        Assert.Contains("Text=\"No account selected.\"", view);
        Assert.Contains("IsVisible=\"{Binding !HasSelectedAccount}\"", view);
        Assert.Contains("IsVisible=\"{Binding HasSelectedAccount}\"", view);
        Assert.Contains("Command=\"{Binding AddAccountCommand}\"", view);
    }

    [Fact]
    public void Adaptive_layout_policy_has_stable_boundary_behavior()
    {
        Assert.Equal(AppNavigationLayout.BottomBar, AdaptiveLayoutPolicy.GetNavigationLayout(double.NaN));
        Assert.Equal(
            AppNavigationLayout.BottomBar,
            AdaptiveLayoutPolicy.GetNavigationLayout(AdaptiveLayoutPolicy.NavigationRailMinimumWidth - 0.01));
        Assert.Equal(
            AppNavigationLayout.NavigationRail,
            AdaptiveLayoutPolicy.GetNavigationLayout(AdaptiveLayoutPolicy.NavigationRailMinimumWidth));
        Assert.Equal(AppNavigationLayout.NavigationRail, AdaptiveLayoutPolicy.GetNavigationLayout(1024));

        Assert.False(AdaptiveLayoutPolicy.UseMultiColumnContent(599.99));
        Assert.True(AdaptiveLayoutPolicy.UseMultiColumnContent(600));
        Assert.False(AdaptiveLayoutPolicy.UseMasterDetail(719.99));
        Assert.True(AdaptiveLayoutPolicy.UseMasterDetail(720));

        Assert.Equal(AppContentLayout.Compact, AdaptiveLayoutPolicy.GetContentLayout(double.NaN));
        Assert.Equal(AppContentLayout.Compact, AdaptiveLayoutPolicy.GetContentLayout(599.99));
        Assert.Equal(AppContentLayout.Medium, AdaptiveLayoutPolicy.GetContentLayout(600));
        Assert.Equal(AppContentLayout.Medium, AdaptiveLayoutPolicy.GetContentLayout(839.99));
        Assert.Equal(AppContentLayout.Expanded, AdaptiveLayoutPolicy.GetContentLayout(840));
    }

    [Fact]
    public void Pin_entry_fields_use_the_shared_sensitive_numeric_input_contract()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");

        foreach (var viewName in new[]
                 {
                     "SetupWizardView.axaml",
                     "SettingsView.axaml",
                     "LockView.axaml",
                 })
        {
            var view = File.ReadAllText(ViewSourcePath(uiRoot, viewName));
            Assert.Contains("TextInputOptions.ContentType=\"Digits\"", view);
            Assert.Contains("TextInputOptions.IsSensitive=\"True\"", view);
            Assert.Contains("TextInputOptions.ShowSuggestions=\"False\"", view);
        }
    }

    [Fact]
    public void Shared_privacy_presentation_masks_read_only_financial_surfaces()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");
        var mainView = File.ReadAllText(ViewSourcePath(uiRoot, "MainView.axaml"));
        var settingsView = File.ReadAllText(ViewSourcePath(uiRoot, "SettingsView.axaml"));

        Assert.Contains(
            "PrivacyPresentation.AreAmountsHidden=\"{Binding PrivacyPresentation.AreAmountsHidden}\"",
            mainView);
        Assert.Contains("Command=\"{Binding ToggleAmountVisibilityCommand}\"", settingsView);
        Assert.Contains("AutomationProperties.Name=\"{DynamicResource Phase1.Settings.HideAmounts}\"", settingsView);

        var requiredBindings = new Dictionary<string, string[]>
        {
            ["HomeView.axaml"] =
            [
                "NetWorthWholeText",
                "NetWorthProgressBadgeText",
                "NetWorthBreakdownText",
                "MonthlyCashFlowDisplayText",
                "MonthlyCashflowSubtitle",
                "UpcomingBillsDisplayText",
                "HeroGoalPercentHeadline",
            ],
            ["AccountListView.axaml"] = ["TotalBalanceFormatted", "Card.FormattedBalance"],
            ["AccountWorkspaceDetailView.axaml"] = ["CurrentBalanceText", "AmountText"],
            ["TransactionListView.axaml"] = ["FormattedAmount"],
            ["BudgetListView.axaml"] =
            [
                "FormattedLimit",
                "FormattedSpent",
                "FormattedRemaining",
                "FormattedPreviousSpent",
                "PreviousComparisonLabel",
            ],
            ["GoalListView.axaml"] =
            [
                "FormattedTarget",
                "FormattedSaved",
                "FormattedManual",
                "FormattedRecorded",
                "FormattedRemaining",
                "RequiredDailyLabel",
                "RequiredMonthlyLabel",
            ],
            ["BalanceSheetView.axaml"] = ["NetWorthFormatted", "CashFormatted", "LiabilitiesFormatted"],
            ["ReportsView.axaml"] = ["IncomeText", "ExpenseText", "NetText"],
            ["StatementImportView.axaml"] = ["LedgerOpeningText", "StatementMovementText", "AmountText"],
            ["LocalAssistantView.axaml"] = ["Owner.Status", "Source.Text"],
            ["StatementReviewItemView.axaml"] = ["AmountText"],
            ["PlanItemView.axaml"] = ["Amount"],
            ["FinanceFeatureView.axaml"] = ["Amount", "LoanPaymentPrompt"],
            ["CashFlowAutomationView.axaml"] = ["Amount", "Audit.Summary"],
            ["AssetEditorView.axaml"] = ["DisplayValue"],
            ["AssetDecisionView.axaml"] = ["Value"],
            ["AlertsCenterView.axaml"] = ["Message"],
            ["ExchangeRateEditorView.axaml"] = ["RateDisplay"],
        };

        foreach (var (viewName, bindings) in requiredBindings)
        {
            var view = File.ReadAllText(ViewSourcePath(uiRoot, viewName));
            Assert.Contains("xmlns:controls=\"using:Kanakkupilla.UI.Controls\"", view);
            foreach (var binding in bindings)
            {
                Assert.Contains(
                    $"SensitiveText=\"{{Binding {binding}}}\"",
                    view,
                    StringComparison.Ordinal);
            }
        }

        var helperView = File.ReadAllText(ViewSourcePath(uiRoot, "LocalAssistantView.axaml"));
        Assert.Contains("MaskWhenHidden=\"{Binding Owner.IsStatusSensitive}\"", helperView);
        Assert.Contains("MaskWhenHidden=\"{Binding Source.IsSensitive}\"", helperView);

        var control = File.ReadAllText(Path.Combine(uiRoot, "Controls", "SensitiveTextBlock.cs"));
        Assert.Contains("AutomationProperties.NameProperty", control);
        Assert.Contains("PrivacyPresentation.GetAreAmountsHidden", control);
    }

    [Fact]
    public void Shared_page_measure_classes_prevent_mobile_workflows_from_stretching_on_desktop()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");
        var stylesPath = Path.Combine(uiRoot, "Styles", "AppStyles.axaml");
        var styles = File.ReadAllText(stylesPath);
        var stylesDocument = XDocument.Load(stylesPath);

        Assert.Contains("StackPanel.FormPageContent", styles);
        Assert.Contains("InnvtFormMaxWidth", styles);
        Assert.Contains("StackPanel.WidePageContent", styles);
        Assert.Contains("InnvtContentMaxWidth", styles);

        foreach (var selector in new[] { "StackPanel.FormPageContent", "StackPanel.WidePageContent" })
        {
            var style = Assert.Single(
                stylesDocument.Descendants(),
                element =>
                    element.Name.LocalName == "Style" &&
                    element.Attribute("Selector")?.Value == selector);
            Assert.Contains(
                style.Elements(),
                setter =>
                    setter.Name.LocalName == "Setter" &&
                    setter.Attribute("Property")?.Value == "HorizontalAlignment" &&
                    setter.Attribute("Value")?.Value == "Stretch");
        }

        foreach (var viewName in new[]
                 {
                     "AddEditAccountView.axaml",
                     "AddEditBudgetView.axaml",
                     "AddEditGoalView.axaml",
                     "FinanceFeatureView.axaml",
                     "NavCustomizationView.axaml",
                     "SettingsView.axaml",
                     "SetupWizardView.axaml",
                 })
        {
            var view = File.ReadAllText(ViewSourcePath(uiRoot, viewName));
            Assert.Contains("Classes=\"FormPageContent\"", view);
        }

        foreach (var viewName in new[]
                 {
                     "AccountDetailView.axaml",
                     "AlertsCenterView.axaml",
                     "HomeView.axaml",
                     "MoreView.axaml",
                     "ReportsView.axaml",
                     "BalanceSheetView.axaml",
                     "CashFlowAutomationView.axaml",
                     "AddEditTransactionView.axaml",
                     "PlanView.axaml",
                     "StatementReviewView.axaml",
                 })
        {
            var view = File.ReadAllText(ViewSourcePath(uiRoot, viewName));
            Assert.Contains("Classes=\"WidePageContent\"", view);
        }
    }

    [Fact]
    public void Balance_sheet_workspace_exposes_adaptive_master_detail_and_accessible_inputs()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");
        var view = File.ReadAllText(Path.Combine(uiRoot, "Features", "Assets", "BalanceSheetView.axaml"));
        var rateEditor = File.ReadAllText(Path.Combine(uiRoot, "Features", "ExchangeRates", "ExchangeRateEditorView.axaml"));
        var assetEditor = File.ReadAllText(Path.Combine(uiRoot, "Features", "Assets", "AssetEditorView.axaml"));
        var decisionWorksheet = File.ReadAllText(Path.Combine(uiRoot, "Features", "Assets", "AssetDecisionView.axaml"));
        var codeBehind = File.ReadAllText(Path.Combine(uiRoot, "Features", "Assets", "BalanceSheetView.axaml.cs"));
        var locator = File.ReadAllText(Path.Combine(uiRoot, "Shell", "ViewLocator.cs"));

        Assert.Contains("x:Name=\"AssetWorkspaceGrid\"", view);
        Assert.Contains("x:Name=\"LiabilityWorkspaceGrid\"", view);
        Assert.Contains("AdaptiveLayoutPolicy.UseMasterDetail", codeBehind);
        Assert.Contains("new ColumnDefinitions(\"300,*\")", codeBehind);
        Assert.Contains("new RowDefinitions(\"Auto,Auto\")", codeBehind);
        Assert.Contains("ExchangeRateEditorView", view);
        Assert.Contains("AutomationProperties.Name=\"Exchange rate currency\"", rateEditor);
        Assert.Contains("AutomationProperties.Name=\"Exchange rate source or provenance\"", rateEditor);
        Assert.Contains("AssetDecisionView", assetEditor);
        Assert.Contains("Arithmetic comparison only", decisionWorksheet);
        Assert.Contains("AutomationProperties.Name=\"Compare asset options\"", decisionWorksheet);
        Assert.Contains("typeof(BalanceSheetViewModel)", locator);
    }

    [Fact]
    public void Unified_agenda_exposes_adaptive_filters_private_amounts_and_explicit_confirmation()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");
        var view = File.ReadAllText(Path.Combine(uiRoot, "Features", "Agenda", "UnifiedAgendaView.axaml"));
        var codeBehind = File.ReadAllText(Path.Combine(uiRoot, "Features", "Agenda", "UnifiedAgendaView.axaml.cs"));
        var plan = File.ReadAllText(Path.Combine(uiRoot, "Features", "Plans", "PlanView.axaml"));
        var home = File.ReadAllText(Path.Combine(uiRoot, "Features", "Home", "HomeView.axaml"));

        Assert.Contains("Agenda.Day", view);
        Assert.Contains("Agenda.Week", view);
        Assert.Contains("Agenda.Month", view);
        var agendaSource = view + Environment.NewLine + codeBehind;
        Assert.Contains("SensitiveTextBlock", agendaSource);
        Assert.Contains("RequestConfirmationCommand", agendaSource);
        Assert.Contains("ConfirmCommand", agendaSource);
        Assert.Contains("Confirm local agenda record", agendaSource);
        Assert.Contains("SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);", codeBehind);
        Assert.Contains("AdaptiveLayoutPolicy.UseMultiColumnContent(width,", codeBehind);
        Assert.Contains("UnifiedAgendaView", plan);
        Assert.Contains("<calendar:CalendarView x:Name=\"SharedAgenda\"", view);
        Assert.Contains("x:Name=\"HomeAgendaSection\"", home);
        Assert.Contains("AutomationProperties.Name=\"Review spending rhythm and budgets\"", home);
    }

    [Fact]
    public void Fast_capture_exposes_calculator_templates_progressive_details_and_two_stage_confirmation()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");
        var view = File.ReadAllText(Path.Combine(uiRoot, "Features", "Transactions", "AddEditTransactionView.axaml"));
        var codeBehind = File.ReadAllText(Path.Combine(uiRoot, "Features", "Transactions", "AddEditTransactionView.axaml.cs"));
        var viewModel = File.ReadAllText(Path.Combine(uiRoot, "Features", "Transactions", "AddEditTransactionViewModel.cs"));

        Assert.Contains("TransactionType.Expense", view);
        Assert.Contains("TransactionType.Income", view);
        Assert.Contains("TransactionType.Transfer", view);
        Assert.Contains("CalculatorInputCommand", view);
        Assert.Contains("CommandParameter=\"=\"", view);
        Assert.Contains("ItemsSource=\"{Binding Templates}\"", view);
        Assert.Contains("<Expander Header=\"Advanced details\"", view);
        Assert.Contains("SensitiveText=\"{Binding ConfirmationAmountText}\"", view);
        Assert.Contains("Command=\"{Binding SaveCommand}\"", view);
        Assert.Contains("Command=\"{Binding ConfirmSaveCommand}\"", view);
        Assert.Contains("Command=\"{Binding KeepEditingCommand}\"", view);
        Assert.Contains("AdaptiveLayoutPolicy.GetContentLayout", codeBehind);
        Assert.Contains("new ColumnDefinitions(\"*,*\")", codeBehind);
        Assert.Contains("new RowDefinitions(\"Auto,Auto\")", codeBehind);
        Assert.Contains("_transactionService.AddAsync", viewModel);
        Assert.Contains("IsSaving || IsRecordSaved || HasEnteredFinancialMutation", viewModel);
        Assert.Contains("CanSaveRecord", viewModel);
        Assert.Contains("RememberDefaultWithoutBlockingSavedTransactionAsync", viewModel);
    }

    [Fact]
    public void Statement_review_exposes_local_reasons_bulk_confirmation_undo_and_adaptive_editor()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");
        var view = File.ReadAllText(Path.Combine(uiRoot, "Features", "Statements", "StatementReviewView.axaml"));
        var codeBehind = File.ReadAllText(Path.Combine(uiRoot, "Features", "Statements", "StatementReviewView.axaml.cs"));
        var itemView = File.ReadAllText(Path.Combine(uiRoot, "Features", "Statements", "StatementReviewItemView.axaml"));
        var itemCodeBehind = File.ReadAllText(Path.Combine(uiRoot, "Features", "Statements", "StatementReviewItemView.axaml.cs"));
        var viewModel = File.ReadAllText(Path.Combine(uiRoot, "Features", "Statements", "StatementReviewViewModel.cs"));
        var locator = File.ReadAllText(Path.Combine(uiRoot, "Shell", "ViewLocator.cs"));

        Assert.Contains("Deterministic aliases run only on this device", view);
        Assert.Contains("Apply selected deterministic suggestions", view);
        Assert.Contains("Command=\"{Binding UndoLatestCommand}\"", view);
        Assert.Contains("Local merchant aliases", view);
        Assert.Contains("x:Name=\"SearchGrid\"", view);
        Assert.Contains("x:Name=\"QueueActionGrid\"", view);
        Assert.Contains("width < CompactWidth", codeBehind);
        Assert.Contains("new RowDefinitions(\"Auto,Auto\")", codeBehind);
        Assert.Contains("SensitiveText=\"{Binding AmountText}\"", itemView);
        Assert.Contains("AutomationProperties.Name=\"Reviewed category\"", itemView);
        Assert.Contains("AutomationProperties.Name=\"Reviewed labels\"", itemView);
        Assert.Contains("SizeChanged", itemCodeBehind);
        Assert.Contains("width < CompactWidth", itemCodeBehind);
        Assert.Contains("Confirm selected suggestions", viewModel);
        Assert.Contains("_reviewService.ApplySuggestedBulkAsync", viewModel);
        Assert.Contains("typeof(StatementReviewViewModel)", locator);
        Assert.DoesNotContain("machine learning", view, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("artificial intelligence", view, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dashboard_hero_reflows_compact_metrics_and_constrains_large_amounts()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");
        var view = File.ReadAllText(Path.Combine(uiRoot, "Features", "Home", "HomeView.axaml"));
        var codeBehind = File.ReadAllText(Path.Combine(uiRoot, "Features", "Home", "HomeView.axaml.cs"));
        var styles = File.ReadAllText(Path.Combine(uiRoot, "Styles", "AppStyles.axaml"));

        Assert.Contains("x:Name=\"HeroPrimaryGrid\"", view);
        Assert.Contains("x:Name=\"HeroSparklineStack\"", view);
        Assert.Contains("x:Name=\"BentoGrid\"", view);
        Assert.Contains("x:Name=\"CashflowBentoCard\"", view);
        Assert.Contains("x:Name=\"BillsBentoCard\"", view);
        Assert.Contains("x:Name=\"GoalBentoCard\"", view);
        Assert.Contains("Classes=\"HeroAmountLabel\"", view);
        Assert.Contains("BalanceTrendChart", view);
        Assert.Contains("DashboardPeriodText", view);
        Assert.Contains("AdaptiveLayoutPolicy.GetContentLayout", codeBehind);
        Assert.Contains("Position(CashflowBentoCard, 0, 0)", codeBehind);
        Assert.Contains("Position(BillsBentoCard, 0, 1)", codeBehind);
        Assert.Contains("Position(GoalBentoCard, 0, 2)", codeBehind);
        Assert.Contains("Viewbox.HeroAmountLabel", styles);
        Assert.Contains("<Setter Property=\"StretchDirection\" Value=\"DownOnly\" />", styles);
    }

    [Fact]
    public void Home_exposes_stable_private_adaptive_information_hierarchy()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");
        var viewPath = Path.Combine(uiRoot, "Features", "Home", "HomeView.axaml");
        var view = File.ReadAllText(viewPath);
        var document = XDocument.Load(viewPath);
        var codeBehind = File.ReadAllText(Path.Combine(uiRoot, "Features", "Home", "HomeView.axaml.cs"));
        var styles = File.ReadAllText(Path.Combine(uiRoot, "Styles", "AppStyles.axaml"));

        Assert.Contains("x:Name=\"HeroPrimaryGrid\"", view);
        Assert.Contains("x:Name=\"BentoGrid\"", view);
        Assert.Contains("x:Name=\"InsightBannerCard\"", view);
        Assert.Contains("BalanceTrendChart", view);
        Assert.Contains("MonthlyCashFlowDisplayText", view);
        Assert.Contains("IsMonthlyCashFlowPositive", view);
        Assert.Contains("IsMonthlyCashFlowNegative", view);
        Assert.Contains("UpcomingBillsDisplayText", view);
        Assert.Contains("HeroGoalTitle", view);
        Assert.Contains("DoesNetWorthBreakdownContainAmount", view);
        Assert.Contains("DoesGoalProgressContainAmount", view);
        Assert.Contains("AdaptiveLayoutPolicy.GetContentLayout", codeBehind);
        Assert.Contains("AppContentLayout.Compact", codeBehind);
        Assert.Contains("Button.HomeOverviewTile", styles);

        var bentoButtons = document
            .Descendants()
            .Where(element =>
                element.Name.LocalName == "Button" &&
                element.Attribute("Classes")?.Value == "HomeOverviewTile")
            .ToArray();
        Assert.Equal(3, bentoButtons.Length);
        Assert.All(bentoButtons, button =>
            Assert.False(string.IsNullOrWhiteSpace(button.Attribute("AutomationProperties.Name")?.Value)));

        foreach (var prohibited in new[] { "promotion", "advertisement", "marketplace", "cashback", "reward" })
            Assert.DoesNotContain(prohibited, view, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Goal_card_header_preserves_readable_width_for_scaled_text()
    {
        var root = FindRepositoryRoot();
        var view = File.ReadAllText(Path.Combine(
            root,
            "src",
            "Kanakkupilla.UI",
            "Features", "Goals",
            "GoalListView.axaml"));

        Assert.Contains("ColumnDefinitions=\"Auto,*\"", view);
        Assert.Contains("RowDefinitions=\"Auto,Auto\"", view);
        Assert.Contains("Grid.RowSpan=\"2\"", view);
        Assert.Contains("<WrapPanel ItemWidth=\"240\">", view);
        Assert.Equal(4, Regex.Matches(view, "<StackPanel Width=\\\"232\\\">").Count);
        Assert.DoesNotContain("ColumnDefinitions=\"Auto,*,Auto\"", view);
        Assert.DoesNotContain("ItemWidth=\"150\"", view);
        Assert.DoesNotContain("ItemHeight=\"54\"", view);
    }

    [Fact]
    public void Primary_dashboard_interactions_have_explicit_accessible_names()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");
        var dashboard = XDocument.Load(ViewSourcePath(uiRoot, "DashboardView.axaml"));
        var home = XDocument.Load(ViewSourcePath(uiRoot, "HomeView.axaml"));

        AssertAllButtonsHaveAccessibleNames(dashboard);
        AssertAllButtonsHaveAccessibleNames(home);

        var scrollViewer = Assert.Single(
            home.Descendants(),
            element => element.Name.LocalName == "ScrollViewer");
        Assert.Equal(
            "{DynamicResource Phase1.Dashboard.Title}",
            scrollViewer.Attribute("AutomationProperties.Name")?.Value);

        var shell = Assert.Single(dashboard.Descendants(),
            element => element.Name.LocalName == "InnvtSpatialShell");
        Assert.Equal("Kanakkupilla", shell.Attribute("AppName")?.Value);
        Assert.Equal("WORKSPACE", shell.Attribute("PrimaryNavHeader")?.Value);
        Assert.Equal("ACCOUNTS", shell.Attribute("CollectionsTitle")?.Value);
    }

    [Fact]
    public void Buttons_with_custom_content_have_explicit_accessible_names()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");

        foreach (var viewPath in EnumerateViewPaths(uiRoot))
        {
            var document = XDocument.Load(viewPath);
            var customContentButtons = document
                .Descendants()
                .Where(element => element.Name.LocalName == "Button")
                .Where(element => string.IsNullOrWhiteSpace(element.Attribute("Content")?.Value));

            Assert.All(customContentButtons, button =>
                Assert.False(
                    string.IsNullOrWhiteSpace(button.Attribute("AutomationProperties.Name")?.Value),
                    $"Custom-content button in {Path.GetFileName(viewPath)} must define AutomationProperties.Name."));
        }
    }

    [Fact]
    public void All_workflow_inputs_have_explicit_accessible_names()
    {
        var root = FindRepositoryRoot();
        var uiRoot = Path.Combine(root, "src", "Kanakkupilla.UI");

        foreach (var viewPath in EnumerateViewPaths(uiRoot))
        {
            var document = XDocument.Load(viewPath);
            var inputs = document
                .Descendants()
                .Where(element => element.Name.LocalName is
                    "TextBox" or "ComboBox" or "CategoryPicker" or "DatePicker");

            Assert.All(inputs, input =>
                Assert.False(
                    string.IsNullOrWhiteSpace(input.Attribute("AutomationProperties.Name")?.Value),
                    $"{input.Name.LocalName} in {Path.GetFileName(viewPath)} must define AutomationProperties.Name."));
        }
    }

    [Fact]
    public void Common_input_styles_enforce_practical_touch_targets()
    {
        var root = FindRepositoryRoot();
        var styles = XDocument.Load(
            Path.Combine(root, "src", "Kanakkupilla.UI", "Styles", "AppStyles.axaml"));

        var frameworkRoot = TryFindFrameworkRoot(root);
        if (frameworkRoot is null)
            return;

        var designRoot = Path.Combine(frameworkRoot, "src", "Innvt.Framework.Design", "Themes");
        var sharedStyles = XDocument.Load(Path.Combine(designRoot, "InnvtTheme.axaml"));
        var tokens = XDocument.Load(Path.Combine(designRoot, "DesignTokens.axaml"));
        var minTouch = Assert.Single(tokens.Descendants(),
            element => element.Name.LocalName == "Double" &&
                       element.Attributes().Any(attribute => attribute.Name.LocalName == "Key" &&
                                                             attribute.Value == "InnvtMinTouchSize"));
        Assert.True(double.Parse(minTouch.Value, System.Globalization.CultureInfo.InvariantCulture) >= 48d);

        foreach (var selector in new[]
                 {
                     "TextBox", "ComboBox", "AutoCompleteBox", "CheckBox",
                 })
        {
            // The host retains AutoCompleteBox; the adopted shared theme owns the
            // other base control roles, including its combined TextBox/ComboBox style.
            var minHeight = Assert.Single(styles.Descendants().Concat(sharedStyles.Descendants())
                .Where(element => element.Name.LocalName == "Style" &&
                                  (element.Attribute("Selector")?.Value.Split(',') ?? [])
                                  .Any(role => role.Trim() == selector))
                .SelectMany(style => style.Elements()),
                setter => setter.Name.LocalName == "Setter" &&
                          setter.Attribute("Property")?.Value == "MinHeight");
            Assert.Equal("{DynamicResource InnvtMinTouchSize}", minHeight.Attribute("Value")?.Value);
        }

        // Constitution v3 base Button is 32px architectural squircle; Button.touch-target provides 44px touch targets.
        var buttonMinHeight = Assert.Single(styles.Descendants().Concat(sharedStyles.Descendants())
            .Where(element => element.Name.LocalName == "Style" &&
                              (element.Attribute("Selector")?.Value.Split(',') ?? [])
                              .Any(role => role.Trim() == "Button"))
            .SelectMany(style => style.Elements()),
            setter => setter.Name.LocalName == "Setter" &&
                      setter.Attribute("Property")?.Value == "MinHeight");
        Assert.Equal("32", buttonMinHeight.Attribute("Value")?.Value);
        var touchButtonMinHeight = Assert.Single(sharedStyles.Descendants()
            .Where(element => element.Name.LocalName == "Style" &&
                              element.Attribute("Selector")?.Value == "Button.touch-target")
            .SelectMany(style => style.Elements()),
            setter => setter.Name.LocalName == "Setter" &&
                      setter.Attribute("Property")?.Value == "MinHeight");
        Assert.Equal("44", touchButtonMinHeight.Attribute("Value")?.Value);
    }

    [Fact]
    public void App_startup_attaches_loading_shell_without_synchronous_waits()
    {
        var root = FindRepositoryRoot();
        var appSource = File.ReadAllText(
            Path.Combine(root, "src", "Kanakkupilla.UI", "App.axaml.cs"));

        Assert.Contains("NavigateTo<OnboardingViewModel>()", appSource);
        Assert.Contains("IAppStartupCoordinator", appSource);
        var appSourceWithoutDesktopReturn = appSource.Replace(
            "_originalDesktopChildren.GetAwaiter().GetResult()",
            string.Empty,
            StringComparison.Ordinal);
        Assert.DoesNotContain("GetAwaiter().GetResult()", appSourceWithoutDesktopReturn);
        var appSourceWithoutRegistrationOffload = appSource.Replace(
            "Task.Run(InvokeOriginalRegistrationAsync)",
            string.Empty,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Task.Run", appSourceWithoutRegistrationOffload);
    }

    // Source-only physical discovery: feature/shell owners plus the retained native root.
    // Unique filenames are required so a move cannot silently drop or duplicate a workflow.
    private static IEnumerable<string> EnumerateViewPaths(string uiRoot)
        => new[] { "Features", "Shell", "Views" }.SelectMany(owner =>
            Directory.EnumerateFiles(Path.Combine(uiRoot, owner), "*.axaml", SearchOption.AllDirectories));

    private static string ViewSourcePath(string uiRoot, string fileName)
        => Assert.Single(new[] { "Features", "Shell", "Views" }.SelectMany(owner =>
            Directory.EnumerateFiles(Path.Combine(uiRoot, owner), fileName, SearchOption.AllDirectories)));

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Kanakkupilla.slnx")))
                return directory.FullName;

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Kanakkupilla.slnx.");
    }

    private static string? TryFindFrameworkRoot(string root)
    {
        var configured = Environment.GetEnvironmentVariable("InnvtFrameworkRoot");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var resolved = Path.GetFullPath(configured);
            if (Directory.Exists(resolved))
                return resolved;
        }
        var organization = Path.GetFullPath(Path.Combine(root, "..", "..", "..", "Framework"));
        return File.Exists(Path.Combine(organization, "eng", "Innvt.ConsumerMode.props")) ? organization : null;
    }

    private static void AssertAllButtonsHaveAccessibleNames(XDocument document)
    {
        var buttons = document.Descendants().Where(element => element.Name.LocalName == "Button").ToArray();

        Assert.NotEmpty(buttons);
        Assert.All(buttons, button =>
            Assert.False(
                string.IsNullOrWhiteSpace(button.Attribute("AutomationProperties.Name")?.Value),
                $"Button using {button.Attribute("Command")?.Value ?? "an unknown command"} must define AutomationProperties.Name."));
    }
}
