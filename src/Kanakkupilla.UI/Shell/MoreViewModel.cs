using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.UI.ViewModels;

public sealed partial class MoreViewModel : ViewModelBase
{
    private readonly Action<string> _openFeature;

    public override string Title => "More";

    public ObservableCollection<FeatureCategoryViewModel> Categories { get; } = new();

    public MoreViewModel(Action<string> openFeature)
    {
        _openFeature = openFeature;
        foreach (var group in UiFeatureCatalog.All
                     .Where(item => item.FeatureId != FeatureIds.More)
                     .GroupBy(item => item.Category)
                     .OrderBy(group => group.Key))
        {
            Categories.Add(new FeatureCategoryViewModel(
                group.Key,
                group.Select(item => new FeatureActionViewModel(
                    item.FeatureId,
                    item.Label,
                    item.Description,
                    OpenFeatureCommand)).ToList()));
        }
    }

    [RelayCommand]
    private void OpenFeature(FeatureActionViewModel? feature)
    {
        if (feature is null) return;
        _openFeature(feature.FeatureId);
    }
}

public sealed record FeatureCategoryViewModel(
    string Category,
    IReadOnlyList<FeatureActionViewModel> Features);

public sealed record FeatureActionViewModel(
    string FeatureId,
    string Label,
    string Description,
    IRelayCommand<FeatureActionViewModel?> OpenCommand);
