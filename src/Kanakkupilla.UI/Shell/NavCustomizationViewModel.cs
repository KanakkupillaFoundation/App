using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public sealed partial class NavCustomizationViewModel : ViewModelBase
{
    private readonly DashboardViewModel _shell;
    private readonly PresentationVisit _visit = new();
    private long _draftVersion;
    private long _saveVersion;

    public override string Title => "Customization";

    [ObservableProperty]
    private FeatureCatalogItem? _slot1;

    [ObservableProperty]
    private FeatureCatalogItem? _slot2;

    [ObservableProperty]
    private FeatureCatalogItem? _slot3;

    [ObservableProperty]
    private FeatureCatalogItem? _slot4;

    [ObservableProperty]
    private string _status = "More stays locked. Choose the four quick buttons.";

    [ObservableProperty]
    private bool _isSaving;

    public ObservableCollection<FeatureCatalogItem> AssignableFeatures { get; } = new(
        UiFeatureCatalog.All.Where(item => item.FeatureId != FeatureIds.More));

    public NavCustomizationViewModel(DashboardViewModel shell)
    {
        _shell = shell;
        LoadCurrentSlots();
    }

    private void LoadCurrentSlots()
    {
        var current = _shell.GetCurrentSlotFeatureIds();
        Slot1 = UiFeatureCatalog.Get(current.ElementAtOrDefault(0) ?? FeatureIds.Dashboard);
        Slot2 = UiFeatureCatalog.Get(current.ElementAtOrDefault(1) ?? FeatureIds.Accounts);
        Slot3 = UiFeatureCatalog.Get(current.ElementAtOrDefault(2) ?? FeatureIds.Plan);
        Slot4 = UiFeatureCatalog.Get(current.ElementAtOrDefault(3) ?? FeatureIds.Goals);
    }

    public override Task OnNavigatedToAsync()
    {
        _visit.Enter();
        _saveVersion++;
        LoadCurrentSlots();
        IsSaving = false;
        Status = "More stays locked. Choose the four quick buttons.";
        return Task.CompletedTask;
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _saveVersion++;
        Slot1 = Slot2 = Slot3 = Slot4 = null;
        IsSaving = false;
        Status = string.Empty;
        return Task.CompletedTask;
    }

    partial void OnSlot1Changed(FeatureCatalogItem? value) => InvalidateDraft();
    partial void OnSlot2Changed(FeatureCatalogItem? value) => InvalidateDraft();
    partial void OnSlot3Changed(FeatureCatalogItem? value) => InvalidateDraft();
    partial void OnSlot4Changed(FeatureCatalogItem? value) => InvalidateDraft();

    private void InvalidateDraft()
    {
        _draftVersion++;
        IsSaving = false;
    }

    private bool IsCurrentSave(PresentationVisitSnapshot owner, long draft, long save)
        => _visit.IsCurrent(owner) && draft == _draftVersion && save == _saveVersion;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task SaveAsync()
    {
        var owner = _visit.Capture();
        if (!_visit.IsCurrent(owner) || IsSaving) return;
        var slots = new[] { Slot1, Slot2, Slot3, Slot4 }
            .Where(item => item is not null)
            .Select(item => item!.FeatureId)
            .ToList();

        if (slots.Distinct(StringComparer.Ordinal).Count() != 4)
        {
            Status = "Choose four different quick buttons.";
            return;
        }

        var draft = _draftVersion;
        var save = ++_saveVersion;
        try
        {
            IsSaving = true;
            if (!IsCurrentSave(owner, draft, save)) return;
            var saved = await _shell.SaveSlotsAsync(slots, owner.Token);
            if (IsCurrentSave(owner, draft, save))
                Status = saved
                    ? "Bottom navigation updated locally."
                    : "Unable to save or refresh bottom navigation. Reopen customization and try again.";
        }
        catch (Exception)
        {
            if (IsCurrentSave(owner, draft, save))
                Status = "Unable to save bottom navigation. Reopen customization and try again.";
        }
        finally
        {
            if (IsCurrentSave(owner, draft, save)) IsSaving = false;
        }
    }

    [RelayCommand]
    private void ResetDefaults()
    {
        if (!_visit.IsCurrent(_visit.Capture())) return;
        InvalidateDraft();
        Slot1 = UiFeatureCatalog.Get(FeatureIds.Dashboard);
        Slot2 = UiFeatureCatalog.Get(FeatureIds.Accounts);
        Slot3 = UiFeatureCatalog.Get(FeatureIds.Plan);
        Slot4 = UiFeatureCatalog.Get(FeatureIds.Goals);
        Status = "Default layout restored. Save to apply.";
    }
}
