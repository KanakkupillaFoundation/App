using CommunityToolkit.Mvvm.ComponentModel;

namespace Kanakkupilla.UI.ViewModels;

public abstract class ViewModelBase : ObservableObject
{
    public virtual string Title => GetType().Name.Replace("ViewModel", "");

    public virtual Task OnNavigatedToAsync() => Task.CompletedTask;

    public virtual Task OnNavigatedFromAsync() => Task.CompletedTask;
}
