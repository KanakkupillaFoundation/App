// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Avalonia.Controls;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Projects Reports recorded/planned metrics, export menu states, and redacted export status copy
/// into Wave 21 Framework controls (<see cref="ResponsiveTable"/>, <see cref="MenuContentSurface"/>,
/// <see cref="CopyActionButton"/>) while respecting privacy masking without disturbing parent
/// <see cref="ReportsViewModel"/> publication cohorts.
/// </summary>
public sealed partial class ReportsParityViewModel : ObservableObject
{
    private readonly IHostTopLevelAccessor? _hostTopLevels;
    private string _rawIncome = string.Empty;
    private string _rawExpense = string.Empty;
    private string _rawNet = string.Empty;
    private string _rawPlannedIncome = string.Empty;
    private string _rawCommittedExpense = string.Empty;
    private string _periodLabel = string.Empty;
    private string _exportStatusText = string.Empty;
    private bool _hasError;
    private bool _isLoading;
    private bool _amountsHidden;

    public ReportsParityViewModel(
        Func<Task> refreshAction,
        Func<Task> exportPdfAction,
        Func<Task> exportExcelAction,
        Func<Task> exportCsvAction,
        IHostTopLevelAccessor? hostTopLevels = null)
    {
        _hostTopLevels = hostTopLevels;
        RefreshCommand = new AsyncRelayCommand(refreshAction);
        ExportPdfCommand = new AsyncRelayCommand(exportPdfAction);
        ExportExcelCommand = new AsyncRelayCommand(exportExcelAction);
        ExportCsvCommand = new AsyncRelayCommand(exportCsvAction);

        SummaryColumns =
        [
            new("metric", "Snapshot Metric"),
            new("scope", "Boundary"),
            new("value", "Amount", IsNumeric: true),
        ];
    }

    public IAsyncRelayCommand RefreshCommand { get; }
    public IAsyncRelayCommand ExportPdfCommand { get; }
    public IAsyncRelayCommand ExportExcelCommand { get; }
    public IAsyncRelayCommand ExportCsvCommand { get; }

    public IReadOnlyList<ResponsiveTableColumn> SummaryColumns { get; }

    [ObservableProperty]
    private IReadOnlyList<ResponsiveTableRow> _summaryRows = [];

    [ObservableProperty]
    private ResponsiveTableState _tableState = ResponsiveTableState.Empty;

    [ObservableProperty]
    private string? _tableStatusMessage;

    [ObservableProperty]
    private MenuContentState _exportMenuState = MenuContentState.Ready;

    [ObservableProperty]
    private CopyActionState _exportCopyState = CopyActionState.Idle;

    [ObservableProperty]
    private double _viewportWidth = double.NaN;

    public void UpdateSnapshot(
        string periodText,
        string incomeText,
        string expenseText,
        string netText,
        string plannedIncomeText,
        string committedExpenseText,
        string exportStatus,
        bool hasError,
        bool amountsHidden)
    {
        _periodLabel = periodText;
        _rawIncome = incomeText;
        _rawExpense = expenseText;
        _rawNet = netText;
        _rawPlannedIncome = plannedIncomeText;
        _rawCommittedExpense = committedExpenseText;
        _exportStatusText = exportStatus;
        _hasError = hasError;
        _amountsHidden = amountsHidden;
        _isLoading = false;

        RebuildRows();
    }

    public void SetAmountsHidden(bool hidden)
    {
        if (_amountsHidden == hidden)
            return;

        _amountsHidden = hidden;
        RebuildRows();
    }

    public void Reset()
    {
        _hasError = false;
        _isLoading = false;
        SummaryRows = [];
        TableState = ResponsiveTableState.Empty;
        TableStatusMessage = "No report loaded";
        ExportMenuState = MenuContentState.Ready;
        ExportCopyState = CopyActionState.Idle;
    }

    private void RebuildRows()
    {
        string FormatAmount(string value)
            => _amountsHidden ? "Amount hidden" : value;

        if (_isLoading)
        {
            TableState = ResponsiveTableState.Loading;
            TableStatusMessage = "Loading monthly report…";
            ExportMenuState = MenuContentState.Loading;
            return;
        }

        if (_hasError)
        {
            TableState = ResponsiveTableState.Error;
            TableStatusMessage = "Reports could not be loaded. Try Refresh.";
            ExportMenuState = MenuContentState.Error;
            return;
        }

        if (string.IsNullOrWhiteSpace(_rawIncome)
            && string.IsNullOrWhiteSpace(_rawExpense)
            && string.IsNullOrWhiteSpace(_rawNet))
        {
            SummaryRows = [];
            TableState = ResponsiveTableState.Empty;
            TableStatusMessage = "No monthly summary loaded yet";
            ExportMenuState = MenuContentState.Ready;
            return;
        }

        SummaryRows =
        [
            new("income", ["Recorded income", "Ledger actuals", FormatAmount(_rawIncome)]),
            new("expense", ["Recorded expense", "Ledger actuals", FormatAmount(_rawExpense)]),
            new("net", ["Recorded net result", "Ledger actuals", FormatAmount(_rawNet)], IsSelected: true),
            new("planned-income", ["Planned income", "Recurring estimate", FormatAmount(_rawPlannedIncome)]),
            new("committed-expense", ["Committed expenses", "Recurring estimate", FormatAmount(_rawCommittedExpense)]),
        ];
        TableState = ResponsiveTableState.Ready;
        TableStatusMessage = null;
        ExportMenuState = MenuContentState.Ready;
    }

    [RelayCommand]
    private async Task CopyExportStatusAsync()
    {
        ExportCopyState = CopyActionState.Copying;
        var safePeriod = string.IsNullOrWhiteSpace(_periodLabel) ? "Current report" : _periodLabel;
        var safeStatus = string.IsNullOrWhiteSpace(_exportStatusText)
            ? "PDF, Excel workbook, and CSV separate recorded actuals from planned recurring amounts."
            : _exportStatusText;
        var payload = $"{safePeriod} — {safeStatus}";
        ExportCopyState = await HostClipboardCopyHelper.TryCopyNonSecretTextAsync(_hostTopLevels, payload);
    }
}
