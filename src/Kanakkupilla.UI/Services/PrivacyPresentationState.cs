using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Kanakkupilla.UI.Services;

public interface IPrivacyPresentationState : INotifyPropertyChanged
{
    bool AreAmountsHidden { get; }
    void SetAmountsHidden(bool hidden);
}

public sealed class PrivacyPresentationState : IPrivacyPresentationState
{
    private bool _areAmountsHidden;

    public bool AreAmountsHidden
    {
        get => _areAmountsHidden;
        private set
        {
            if (_areAmountsHidden == value)
                return;

            _areAmountsHidden = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void SetAmountsHidden(bool hidden) => AreAmountsHidden = hidden;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
