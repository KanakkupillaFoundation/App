using Microsoft.Extensions.DependencyInjection;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class AccountDetailViewModel : ViewModelBase
{
    private readonly INavigationService _navigation;

    public override string Title => "Account detail";

    public Guid AccountId { get; private set; }
    public AccountWorkspaceDetailViewModel Detail { get; }

    public AccountDetailViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IAccountWorkspaceService workspace,
        INavigationService navigation,
        ILiveExchangeRateSession? liveRates = null)
    {
        _navigation = navigation;
        Detail = new AccountWorkspaceDetailViewModel(workspace, navigation, liveRates);
    }

    public void Configure(Guid accountId) => AccountId = accountId;

    public override Task OnNavigatedToAsync()
        => AccountId != Guid.Empty ? Detail.ConfigureAndLoadAsync(AccountId) : Task.CompletedTask;

    public override Task OnNavigatedFromAsync() => Detail.ClearForDepartureAsync();

    [RelayCommand]
    private void Back() => _navigation.TryGoBack();
}
