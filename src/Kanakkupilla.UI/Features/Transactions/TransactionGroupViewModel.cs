using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Groups transactions by date for sectioned display.
/// </summary>
public partial class TransactionGroupViewModel : ObservableObject
{
    public DateOnly Date { get; }
    public string DateLabel { get; }
    public ObservableCollection<TransactionItemViewModel> Transactions { get; } = new();

    public TransactionGroupViewModel(DateOnly date, DateOnly today)
    {
        Date = date;
        DateLabel = date == today ? "Today"
            : date == today.AddDays(-1) ? "Yesterday"
            : date.ToString("dd MMM yyyy");
    }
}
