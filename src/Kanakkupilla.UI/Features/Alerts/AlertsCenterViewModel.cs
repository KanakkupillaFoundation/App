using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class AlertsCenterViewModel : ViewModelBase
{
    private readonly IPhaseOneAlertService _alertService;
    private readonly INavigationService _navigationService;
    private readonly ILocalNotificationCoordinator? _localNotificationCoordinator;
    private readonly PresentationVisit _visit = new();
    private long _loadVersion;

    public override string Title => "Alerts";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private string _statusText = "Local alerts are generated from your EMIs, subscriptions, and planning data.";

    public ObservableCollection<AlertItemViewModel> Alerts { get; } = new();

    public AlertsCenterViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IPhaseOneAlertService alertService,
        INavigationService navigationService,
        ILocalNotificationCoordinator? localNotificationCoordinator = null)
    {
        _alertService = alertService;
        _navigationService = navigationService;
        _localNotificationCoordinator = localNotificationCoordinator;
    }

    public override Task OnNavigatedToAsync()
    {
        _visit.Enter();
        return LoadAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _loadVersion++;
        Alerts.Clear();
        StatusText = string.Empty;
        IsEmpty = true;
        IsLoading = false;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void BackToDashboard()
        => _navigationService.GoBackOrNavigateAndClear<DashboardViewModel>();

    [RelayCommand]
    private async Task DismissAlertAsync(AlertItemViewModel? item)
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit) || item is null || !Alerts.Contains(item))
            return;

        try
        {
            await _alertService.DismissAlertAsync(item.Id);
            if (_localNotificationCoordinator is not null)
                await _localNotificationCoordinator.RefreshAsync();
            if (!_visit.IsCurrent(visit)) return;
            StatusText = $"{item.Title} dismissed.";
            await LoadAsync();
        }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(visit)) StatusText = ex.Message;
        }
    }

    private async Task LoadAsync()
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit)) return;
        var request = ++_loadVersion;
        IsLoading = true;
        try
        {
            var alerts = await _alertService.GetActiveAlertsAsync(visit.Token);
            if (!_visit.IsCurrent(visit) || request != _loadVersion) return;
            Alerts.Clear();
            foreach (var alert in alerts)
                Alerts.Add(Map(alert));

            IsEmpty = Alerts.Count == 0;
            if (IsEmpty)
                StatusText = "No active alerts right now. Your local reminders will appear here.";
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(visit) && request == _loadVersion) StatusText = ex.Message;
        }
        finally
        {
            if (_visit.IsCurrent(visit) && request == _loadVersion) IsLoading = false;
        }
    }

    private AlertItemViewModel Map(FinancialAlertDto alert)
    {
        var dueText = alert.DueDate is null
            ? "No due date"
            : $"Due {alert.DueDate:dd MMM yyyy}";

        return new AlertItemViewModel(
            alert.Id,
            alert.Title,
            alert.Message,
            alert.AlertType.ToString(),
            alert.Severity.ToString(),
            dueText,
            DismissAlertCommand);
    }
}

public sealed record AlertItemViewModel(
    Guid Id,
    string Title,
    string Message,
    string AlertType,
    string Severity,
    string DueText,
    IAsyncRelayCommand<AlertItemViewModel?> DismissCommand);
