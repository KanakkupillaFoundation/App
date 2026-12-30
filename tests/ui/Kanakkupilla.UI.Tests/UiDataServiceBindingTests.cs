using System.Reflection;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

public sealed class UiDataServiceBindingTests
{
    // Every data-backed constructor parameter must select a facade so presentation objects
    // cannot retain a scoped DbContext. Native prompts and presentation state stay ordinary.
    private static readonly HashSet<Type> DataContracts =
    [
        typeof(IAccountService), typeof(IAccountWorkspaceService), typeof(IBackupService),
        typeof(IBalanceSheetService), typeof(IBudgetService), typeof(ICashFlowAutomationService),
        typeof(ICategoryPresentationService), typeof(ICurrentUserProvider), typeof(IDatabaseInitializationService),
        typeof(IFontScalePreferenceService), typeof(IGoalService), typeof(ILoanEmiServicingService),
        typeof(ILocalAssistantService), typeof(INavigationPreferenceService), typeof(IPersonalDataExportService),
        typeof(IPhaseOneAlertService), typeof(IPhaseOneDashboardService), typeof(IPhaseOnePlanService),
        typeof(IPhaseOneReportExportService), typeof(IPhaseOneSetupService), typeof(IPrivacyPresentationPreferenceService),
        typeof(IRecurringContributionService), typeof(IReportService), typeof(IStatementImportService),
        typeof(IStatementReviewService), typeof(ISubscriptionRenewalService), typeof(ITransactionCaptureService),
        typeof(ITransactionService), typeof(IUnifiedAgendaService), typeof(IUserPreferenceResetService),
        typeof(IWorkbookSetupService),
    ];

    [Fact]
    public void PresentationConstructors_SelectCoordinatedDataFacadesWithoutKeyingNativeServices()
    {
        var parameters = typeof(HomeViewModel).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(HomeViewModel).Namespace)
            .SelectMany(type => type.GetConstructors())
            .SelectMany(constructor => constructor.GetParameters())
            .ToArray();
        var dataParameters = parameters.Where(parameter => DataContracts.Contains(parameter.ParameterType)).ToArray();
        Assert.NotEmpty(dataParameters);
        foreach (var parameter in parameters)
        {
            var binding = parameter.GetCustomAttribute<FromKeyedServicesAttribute>();
            if (DataContracts.Contains(parameter.ParameterType))
            {
                Assert.NotNull(binding);
                Assert.Equal(LocalDataServiceKeys.Ui, binding.Key);
            }
            else if (parameter.ParameterType == typeof(Innvt.Framework.Core.Recovery.FormRecoveryRetentionScope))
            {
                Assert.NotNull(binding);
                Assert.IsType<FormRecoveryKind>(binding.Key);
            }
            else
            {
                Assert.Null(binding);
            }
        }
    }
}
